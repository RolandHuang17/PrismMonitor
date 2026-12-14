using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace PrismMonitor.Telemetry.Network;

public sealed class EtwNetworkCollector : IDisposable
{
    private readonly string _sessionName;
    private readonly ConcurrentDictionary<int, long> _sentBytes = new();
    private readonly ConcurrentDictionary<int, long> _recvBytes = new();
    private TraceEventSession? _session;
    private Thread? _thread;
    private volatile bool _disposed;

    public EtwNetworkCollector(string sessionNameSuffix = "")
    {
        _sessionName = "PrismMonitor-Net-ETW" + sessionNameSuffix;
    }

    public bool IsAvailable { get; private set; }
    public volatile bool TunModeActive;

    public void Start()
    {
        if (_thread != null) return;

        try
        {
            // Clean up stale session if left over from crash
            try
            {
                using var existing = TraceEventSession.GetActiveSession(_sessionName);
                existing?.Stop(true);
            }
            catch
            {
                // Ignore
            }

            _session = new TraceEventSession(_sessionName);
            _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);

            var kernel = _session.Source.Kernel;
            kernel.TcpIpSend += data => RecordSend(data.ProcessID, data.daddr, data.size);
            kernel.TcpIpRecv += data => RecordRecv(data.ProcessID, data.saddr, data.size);
            kernel.TcpIpSendIPV6 += data => RecordSend(data.ProcessID, data.daddr, data.size);
            kernel.TcpIpRecvIPV6 += data => RecordRecv(data.ProcessID, data.saddr, data.size);
            kernel.UdpIpSend += data => RecordSend(data.ProcessID, data.daddr, data.size);
            kernel.UdpIpRecv += data => RecordRecv(data.ProcessID, data.saddr, data.size);
            kernel.UdpIpSendIPV6 += data => RecordSend(data.ProcessID, data.daddr, data.size);
            kernel.UdpIpRecvIPV6 += data => RecordRecv(data.ProcessID, data.saddr, data.size);

            IsAvailable = true;
            _thread = new Thread(() =>
            {
                try
                {
                    _session.Source.Process();
                }
                catch
                {
                    if (!_disposed) IsAvailable = false;
                }
            })
            {
                IsBackground = true,
                Name = "PrismMonitor.EtwNet"
            };
            _thread.Start();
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

    private void RecordSend(int pid, IPAddress remoteAddr, int size)
    {
        if (pid <= 0 || size <= 0 || IsExcludedIp(remoteAddr, TunModeActive)) return;
        _sentBytes.AddOrUpdate(pid, size, (_, prev) => prev + size);
    }

    private void RecordRecv(int pid, IPAddress remoteAddr, int size)
    {
        if (pid <= 0 || size <= 0 || IsExcludedIp(remoteAddr, TunModeActive)) return;
        _recvBytes.AddOrUpdate(pid, size, (_, prev) => prev + size);
    }

    public static bool IsExcludedIp(IPAddress ip, bool tunActive)
    {
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (ip.TryWriteBytes(b, out _))
            {
                // 127.0.0.0/8 loopback, 169.254.0.0/16 link-local, 0.0.0.0
                if (b[0] == 127 || b[0] == 0) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                // 198.18.0.0/15 Fake-IP range used by Mihomo TUN
                if (tunActive && b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;
            }
        }
        else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.Equals(IPAddress.IPv6None)) return true;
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
        try { _session?.Stop(true); } catch { }
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    public void Dispose()
    {
        _disposed = true;
        CleanupSession();
    }
}
