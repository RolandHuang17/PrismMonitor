using System.Buffers.Binary;
using System.Net;
using PrismMonitor.Telemetry.Network;
using Xunit;

namespace PrismMonitor.Tests;

public class NativeEtwParserTests
{
    private static readonly Guid TcpIpGuid = new("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");
    private static readonly Guid UdpIpGuid = new("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void TryParseKernelNetEvent_ParsesIPv4TcpAndUdpPayloads(byte opcode, bool expectedSend)
    {
        Span<byte> payload = stackalloc byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(payload.Slice(0, 4), 4321); // PID
        BinaryPrimitives.WriteInt32LittleEndian(payload.Slice(4, 4), 1460); // size
        // daddr = 1.1.1.1, saddr = 192.168.1.50
        payload[8] = 1; payload[9] = 1; payload[10] = 1; payload[11] = 1;
        payload[12] = 192; payload[13] = 168; payload[14] = 1; payload[15] = 50;

        bool ok = EtwNetworkCollector.TryParseKernelNetEvent(
            opcode == 10 ? TcpIpGuid : UdpIpGuid,
            opcode,
            payload,
            out bool isSend,
            out int pid,
            out int size,
            out var remoteIp);

        Assert.True(ok);
        Assert.Equal(expectedSend, isSend);
        Assert.Equal(4321, pid);
        Assert.Equal(1460, size);
        Assert.Equal(4, remoteIp.Length);
        Assert.Equal(expectedSend ? new byte[] { 1, 1, 1, 1 } : new byte[] { 192, 168, 1, 50 }, remoteIp.ToArray());
    }

    [Theory]
    [InlineData(26, true)]
    [InlineData(27, false)]
    public void TryParseKernelNetEvent_ParsesIPv6Payloads(byte opcode, bool expectedSend)
    {
        Span<byte> payload = stackalloc byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(payload.Slice(0, 4), 9876);
        BinaryPrimitives.WriteInt32LittleEndian(payload.Slice(4, 4), 2048);

        var daddr = IPAddress.Parse("2606:4700:4700::1111").GetAddressBytes();
        var saddr = IPAddress.Parse("240e:123::5").GetAddressBytes();
        daddr.CopyTo(payload.Slice(8, 16));
        saddr.CopyTo(payload.Slice(24, 16));

        bool ok = EtwNetworkCollector.TryParseKernelNetEvent(
            TcpIpGuid,
            opcode,
            payload,
            out bool isSend,
            out int pid,
            out int size,
            out var remoteIp);

        Assert.True(ok);
        Assert.Equal(expectedSend, isSend);
        Assert.Equal(9876, pid);
        Assert.Equal(2048, size);
        Assert.Equal(expectedSend ? daddr : saddr, remoteIp.ToArray());
    }

    [Fact]
    public void TryParseKernelNetEvent_RejectsTruncatedOrUnknownEvents()
    {
        Span<byte> tiny = stackalloc byte[8];
        Assert.False(EtwNetworkCollector.TryParseKernelNetEvent(TcpIpGuid, 10, tiny, out _, out _, out _, out _));
        Assert.False(EtwNetworkCollector.TryParseKernelNetEvent(TcpIpGuid, 26, new byte[24], out _, out _, out _, out _));
        Assert.False(EtwNetworkCollector.TryParseKernelNetEvent(Guid.NewGuid(), 10, new byte[24], out _, out _, out _, out _));
        Assert.False(EtwNetworkCollector.TryParseKernelNetEvent(TcpIpGuid, 12, new byte[24], out _, out _, out _, out _));
    }

    [Theory]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("169.254.12.34", false, true)]
    [InlineData("0.0.0.0", false, true)]
    [InlineData("::1", false, true)]
    [InlineData("fe80::1", false, true)]
    [InlineData("198.18.0.5", false, false)]
    [InlineData("198.18.0.5", true, true)]
    [InlineData("::ffff:198.18.0.5", true, true)]
    [InlineData("1.1.1.1", true, false)]
    [InlineData("2606:4700:4700::1111", true, false)]
    public void IsExcludedIpBytes_MatchesExpectedTunAndLocalRules(string ipStr, bool tunActive, bool expectedExcluded)
    {
        var ip = IPAddress.Parse(ipStr);
        var bytes = ip.GetAddressBytes();
        Assert.Equal(expectedExcluded, EtwNetworkCollector.IsExcludedIpBytes(bytes, tunActive));
        Assert.Equal(expectedExcluded, EtwNetworkCollector.IsExcludedIp(ip, tunActive));
    }
}
