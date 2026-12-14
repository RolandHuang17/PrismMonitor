using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using PrismMonitor.Telemetry.Native;

namespace PrismMonitor.Telemetry.Network;

public sealed class EtwNetworkCollector : IDisposable
{
    private static readonly Guid TcpIpGuid = new("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");
    private static readonly Guid UdpIpGuid = new("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");

    private readonly string _sessionName;
    private readonly ConcurrentDictionary<int, long> _sentBytes = new();
    private readonly ConcurrentDictionary<int, long> _recvBytes = new();
    private NativeEtwSession? _session;
    private volatile bool _disposed;

    public EtwNetworkCollector(string sessionNameSuffix = "")
    {
        _sessionName = "PrismMonitor-Net-ETW" + sessionNameSuffix;
    }

    public bool IsAvailable { get; private set; }
    public volatile bool TunModeActive;

    public void Start()
    {
        if (_session != null) return;

        try
        {
            _session = NativeEtwSession.StartKernelNetworkSession(
                _sessionName,
                OnEtwEvent,
                "PrismMonitor.EtwNet");
            IsAvailable = true;
        }
        catch (UnauthorizedAccessException)
        {
            IsAvailable = false;
            CleanupSession();
        }
        catch
        {
            IsAvailable = false;
            CleanupSession();
        }
    }

    private void OnEtwEvent(in NativeEtwEvent ev)
    {
        if (_disposed) return;
        if (!TryParseKernelNetEvent(ev.ProviderId, ev.Opcode, ev.Payload, out bool isSend, out int pid, out int size, out var remoteIp))
            return;

        if (pid <= 0 || size <= 0 || IsExcludedIpBytes(remoteIp, TunModeActive)) return;

        if (isSend)
            _sentBytes.AddOrUpdate(pid, size, (_, prev) => prev + size);
        else
            _recvBytes.AddOrUpdate(pid, size, (_, prev) => prev + size);
    }

    public static bool TryParseKernelNetEvent(
        Guid providerId,
        byte opcode,
        ReadOnlySpan<byte> payload,
        out bool isSend,
        out int pid,
        out int size,
        out ReadOnlySpan<byte> remoteIpBytes)
    {
        isSend = false;
        pid = 0;
        size = 0;
        remoteIpBytes = ReadOnlySpan<byte>.Empty;

        if (providerId != TcpIpGuid && providerId != UdpIpGuid)
            return false;

        // TcpIp/UdpIp TypeGroup1 IPv4: Opcode 10 = Send, Opcode 11 = Recv
        // Payload layout: [0..4] PID, [4..8] size, [8..12] daddr, [12..16] saddr
        if (opcode == 10 || opcode == 11)
        {
            if (payload.Length < 16) return false;
            isSend = opcode == 10;
            pid = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4));
            size = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4, 4));
            remoteIpBytes = isSend ? payload.Slice(8, 4) : payload.Slice(12, 4);
            return true;
        }

        // TcpIp/UdpIp IPv6 Send/Recv: Opcode 26 = SendV6, Opcode 27 = RecvV6
        // Payload layout: [0..4] PID, [4..8] size, [8..24] daddr, [24..40] saddr
        if (opcode == 26 || opcode == 27)
        {
            if (payload.Length < 40) return false;
            isSend = opcode == 26;
            pid = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4));
            size = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4, 4));
            remoteIpBytes = isSend ? payload.Slice(8, 16) : payload.Slice(24, 16);
            return true;
        }

        return false;
    }

    public static bool IsExcludedIpBytes(ReadOnlySpan<byte> ipBytes, bool tunActive)
    {
        if (ipBytes.Length == 4)
        {
            // 127.0.0.0/8 loopback, 169.254.0.0/16 link-local, 0.0.0.0
            if (ipBytes[0] == 127 || ipBytes[0] == 0) return true;
            if (ipBytes[0] == 169 && ipBytes[1] == 254) return true;
            // 198.18.0.0/15 Fake-IP range used by Mihomo TUN
            if (tunActive && ipBytes[0] == 198 && (ipBytes[1] == 18 || ipBytes[1] == 19)) return true;
            return false;
        }

        if (ipBytes.Length == 16)
        {
            // Unwrap IPv4-mapped IPv6 ::ffff:a.b.c.d
            bool isV4Mapped = true;
            for (int i = 0; i < 10; i++)
            {
                if (ipBytes[i] != 0) { isV4Mapped = false; break; }
            }
            if (isV4Mapped && ipBytes[10] == 0xFF && ipBytes[11] == 0xFF)
                return IsExcludedIpBytes(ipBytes.Slice(12, 4), tunActive);

            // Loopback ::1 or unspecified ::
            bool allZeroPrefix = true;
            for (int i = 0; i < 15; i++)
            {
                if (ipBytes[i] != 0) { allZeroPrefix = false; break; }
            }
            if (allZeroPrefix && (ipBytes[15] == 0 || ipBytes[15] == 1)) return true;

            // Link-local fe80::/10
            if (ipBytes[0] == 0xFE && (ipBytes[1] & 0xC0) == 0x80) return true;

            // Unspecified/none ffff:... (IPv6None)
            bool allOnes = true;
            for (int i = 0; i < 16; i++)
            {
                if (ipBytes[i] != 0xFF) { allOnes = false; break; }
            }
            if (allOnes) return true;
        }

        return false;
    }

    public static bool IsExcludedIp(IPAddress ip, bool tunActive)
    {
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        Span<byte> buf = stackalloc byte[16];
        if (ip.TryWriteBytes(buf, out int written))
            return IsExcludedIpBytes(buf.Slice(0, written), tunActive);

        if (ip.AddressFamily == AddressFamily.InterNetworkV6 &&
            (ip.IsIPv6LinkLocal || ip.Equals(IPAddress.IPv6None)))
        {
            return true;
        }

        return false;
    }

    public Dictionary<int, (long UpBytes, long DownBytes)> DrainDeltas()
    {
        var result = new Dictionary<int, (long UpBytes, long DownBytes)>();

        foreach (var pid in _sentBytes.Keys.ToArray())
        {
            if (_sentBytes.TryRemove(pid, out var sent) && sent > 0)
            {
                result[pid] = (sent, 0);
            }
        }

        foreach (var pid in _recvBytes.Keys.ToArray())
        {
            if (_recvBytes.TryRemove(pid, out var recv) && recv > 0)
            {
                if (result.TryGetValue(pid, out var existing))
                    result[pid] = (existing.UpBytes, existing.DownBytes + recv);
                else
                    result[pid] = (0, recv);
            }
        }

        return result;
    }

    private void CleanupSession()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    public void Dispose()
    {
        _disposed = true;
        CleanupSession();
    }
}
