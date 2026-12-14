using System.Diagnostics;
using System.Net.Sockets;

namespace PrismMonitor.Telemetry.Network;

public sealed class LatencyProbeCollector
{
    private readonly MihomoPipeClient _mihomo;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private DateTime _lastDirectProbeUtc = DateTime.MinValue;
    private DateTime _lastProxyProbeUtc = DateTime.MinValue;

    public bool Enabled { get; set; } = true;
    public int? DirectPingMs { get; private set; }
    public int? ProxyPingMs { get; private set; }
    public string ProxyPingNode { get; private set; } = string.Empty;

    public LatencyProbeCollector(MihomoPipeClient mihomo)
    {
        _mihomo = mihomo;
    }

    public void ScheduleIfDue(bool highFrequencyMode, string? activeProxyNode, bool mihomoConnected)
    {
        if (!Enabled)
        {
            DirectPingMs = null;
            ProxyPingMs = null;
            ProxyPingNode = string.Empty;
            return;
        }

        var now = DateTime.UtcNow;
        var directInterval = highFrequencyMode ? TimeSpan.FromSeconds(12) : TimeSpan.FromSeconds(60);
        bool directDue = now - _lastDirectProbeUtc >= directInterval;
        bool proxyDue = highFrequencyMode &&
                        mihomoConnected &&
                        !string.IsNullOrWhiteSpace(activeProxyNode) &&
                        !activeProxyNode.Equals("DIRECT", StringComparison.OrdinalIgnoreCase) &&
                        !activeProxyNode.Equals("REJECT", StringComparison.OrdinalIgnoreCase) &&
                        (now - _lastProxyProbeUtc >= TimeSpan.FromSeconds(30) || !string.Equals(ProxyPingNode, activeProxyNode, StringComparison.Ordinal));

        if (!directDue && !proxyDue) return;

        _ = Task.Run(async () =>
        {
            if (!await _gate.WaitAsync(0).ConfigureAwait(false)) return;
            try
            {
                if (directDue)
                {
                    _lastDirectProbeUtc = DateTime.UtcNow;
                    DirectPingMs = await ProbeDirectTcpRttAsync().ConfigureAwait(false);
                }
                if (proxyDue && !string.IsNullOrWhiteSpace(activeProxyNode))
                {
                    _lastProxyProbeUtc = DateTime.UtcNow;
                    var delay = await _mihomo.MeasureProxyDelayAsync(activeProxyNode, 2500).ConfigureAwait(false);
                    if (delay.HasValue)
                    {
                        ProxyPingMs = delay;
                        ProxyPingNode = activeProxyNode;
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        });
    }

    public async Task<(int? DirectMs, int? ProxyMs, string ProxyNode)> ProbeNowAsync(string? activeProxyNode, bool mihomoConnected, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastDirectProbeUtc = DateTime.UtcNow;
            DirectPingMs = await ProbeDirectTcpRttAsync(ct).ConfigureAwait(false);

            if (mihomoConnected &&
                !string.IsNullOrWhiteSpace(activeProxyNode) &&
                !activeProxyNode.Equals("DIRECT", StringComparison.OrdinalIgnoreCase) &&
                !activeProxyNode.Equals("REJECT", StringComparison.OrdinalIgnoreCase))
            {
                _lastProxyProbeUtc = DateTime.UtcNow;
                ProxyPingMs = await _mihomo.MeasureProxyDelayAsync(activeProxyNode, 2500, ct).ConfigureAwait(false);
                ProxyPingNode = activeProxyNode;
            }
            else
            {
                ProxyPingMs = null;
                ProxyPingNode = string.Empty;
            }

            return (DirectPingMs, ProxyPingMs, ProxyPingNode);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<int?> ProbeDirectTcpRttAsync(CancellationToken ct = default)
    {
        foreach (var host in new[] { "223.5.5.5", "119.29.29.29" })
        {
            try
            {
                using var tcp = new TcpClient();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(1500);
                var sw = Stopwatch.StartNew();
                await tcp.ConnectAsync(host, 443, timeoutCts.Token).ConfigureAwait(false);
                sw.Stop();
                return Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
            }
            catch
            {
                // Try fallback
            }
        }
        return null;
    }
}
