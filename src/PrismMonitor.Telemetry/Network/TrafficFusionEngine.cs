using PrismMonitor.Core.Models;

namespace PrismMonitor.Telemetry.Network;

public sealed class TrafficFusionInput
{
    public double ElapsedSeconds { get; init; } = 1.0;
    public bool EtwAvailable { get; init; }
    public IReadOnlyDictionary<int, (long UpBytes, long DownBytes)> EtwPidDeltas { get; init; }
        = new Dictionary<int, (long, long)>();
    public MihomoPollResult Mihomo { get; init; } = new();
    public long NicTotalUpDeltaBytes { get; init; }
    public long NicTotalDownDeltaBytes { get; init; }
    public string ActiveAdapterName { get; init; } = string.Empty;
    public Func<int, (string Name, string Path)>? PidResolver { get; init; }
}

public sealed class TrafficFusionResult
{
    public NetworkSummary Summary { get; init; } = new();
    public long DeltaDirectUpBytes { get; init; }
    public long DeltaDirectDownBytes { get; init; }
    public long DeltaProxyUpBytes { get; init; }
    public long DeltaProxyDownBytes { get; init; }
    public IReadOnlyDictionary<string, ProcessTrafficBreakdown> ProcessTraffics { get; init; }
        = new Dictionary<string, ProcessTrafficBreakdown>(StringComparer.OrdinalIgnoreCase);
}

public sealed class ProcessTrafficBreakdown
{
    public string ProcessKey { get; init; } = string.Empty;
    public int? Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public double DirectUpBps { get; init; }
    public double DirectDownBps { get; init; }
    public double ProxyUpBps { get; init; }
    public double ProxyDownBps { get; init; }
    public long DeltaDirectUpBytes { get; init; }
    public long DeltaDirectDownBytes { get; init; }
    public long DeltaProxyUpBytes { get; init; }
    public long DeltaProxyDownBytes { get; init; }
    public long SessionDirectBytes { get; init; }
    public long SessionProxyBytes { get; init; }
    public string TopProxyNode { get; init; } = string.Empty;
    public int ActiveProxyConnCount { get; init; }
    public bool IsProxyCore { get; init; }
}

public sealed class TrafficFusionEngine
{
    private static readonly HashSet<string> ProxyCoreNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "verge-mihomo",
        "verge-mihomo.exe",
        "clash-verge",
        "clash-verge.exe",
        "clash-core-service",
        "clash-core-service.exe",
        "mihomo",
        "mihomo.exe",
        "clash",
        "clash.exe"
    };

    private readonly Dictionary<string, (long DirectBytes, long ProxyBytes)> _sessionTotals = new(StringComparer.OrdinalIgnoreCase);
    private long _sessionDirectUp;
    private long _sessionDirectDown;
    private long _sessionProxyUp;
    private long _sessionProxyDown;

    public static bool IsProxyCoreProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        return ProxyCoreNames.Contains(processName.Trim());
    }

    public TrafficFusionResult Fuse(TrafficFusionInput input)
    {
        double dt = input.ElapsedSeconds > 0.05 ? input.ElapsedSeconds : 1.0;

        var accum = new Dictionary<string, (
            int? Pid,
            string Name,
            string Path,
            long DirectUp,
            long DirectDown,
            long ProxyUp,
            long ProxyDown,
            string TopNode,
            int ConnCount,
            bool IsProxyCore)>(StringComparer.OrdinalIgnoreCase);

        long totalDirectUpBytes = 0;
        long totalDirectDownBytes = 0;
        long totalProxyUpBytes = 0;
        long totalProxyDownBytes = 0;

        // 1. Add ETW per-PID network bytes (non-loopback, non-FakeIP), excluding proxy core itself to avoid double counting
        if (input.EtwAvailable)
        {
            foreach (var kv in input.EtwPidDeltas)
            {
                var (name, path) = input.PidResolver?.Invoke(kv.Key) ?? ($"PID {kv.Key}", string.Empty);
                if (string.IsNullOrWhiteSpace(name)) name = $"PID {kv.Key}";

                bool isCore = IsProxyCoreProcess(name);
                if (isCore)
                {
                    // Proxy core's external traffic is attributed back to source apps via Mihomo /connections
                    continue;
                }

                var key = NormalizeKey(path, name);
                if (!accum.TryGetValue(key, out var cur))
                    cur = (kv.Key, name, path, 0, 0, 0, 0, string.Empty, 0, false);

                cur.DirectUp += kv.Value.UpBytes;
                cur.DirectDown += kv.Value.DownBytes;
                accum[key] = cur;

                totalDirectUpBytes += kv.Value.UpBytes;
                totalDirectDownBytes += kv.Value.DownBytes;
            }
        }

        // 2. Merge Mihomo /connections (handles both System Proxy and TUN attribution, plus DIRECT vs PROXY split)
        if (input.Mihomo.Connected)
        {
            foreach (var kv in input.Mihomo.ProcessDeltas)
            {
                var d = kv.Value;
                var displayName = !string.IsNullOrEmpty(d.ProcessPath)
                    ? Path.GetFileNameWithoutExtension(d.ProcessPath)
                    : Path.GetFileNameWithoutExtension(kv.Key);
                if (string.IsNullOrEmpty(displayName)) displayName = kv.Key;

                var key = NormalizeKey(d.ProcessPath, displayName);
                if (!accum.TryGetValue(key, out var cur))
                    cur = (d.Pid, displayName, d.ProcessPath, 0, 0, 0, 0, string.Empty, 0, IsProxyCoreProcess(displayName));

                // When TUN is active, ETW already captured raw non-FakeIP traffic; only add Mihomo DIRECT if ETW is unavailable or non-TUN
                if (!input.EtwAvailable || !input.Mihomo.IsTunEnabled)
                {
                    cur.DirectUp += d.DirectUp;
                    cur.DirectDown += d.DirectDown;
                    totalDirectUpBytes += d.DirectUp;
                    totalDirectDownBytes += d.DirectDown;
                }

                cur.ProxyUp += d.ProxyUp;
                cur.ProxyDown += d.ProxyDown;
                if (string.IsNullOrEmpty(cur.TopNode) && !string.IsNullOrEmpty(d.TopNode))
                    cur.TopNode = d.TopNode;
                cur.ConnCount += d.ConnCount;
                if (!cur.Pid.HasValue && d.Pid.HasValue) cur.Pid = d.Pid;
                if (string.IsNullOrEmpty(cur.Path) && !string.IsNullOrEmpty(d.ProcessPath)) cur.Path = d.ProcessPath;

                accum[key] = cur;

                totalProxyUpBytes += d.ProxyUp;
                totalProxyDownBytes += d.ProxyDown;
            }
        }

        // 3. Non-admin fallback: use physical NIC delta as ground truth for Direct remainder
        if (!input.EtwAvailable)
        {
            long mihomoTotalUp = input.Mihomo.Connected ? input.Mihomo.DeltaDirectUpBytes + input.Mihomo.DeltaProxyUpBytes : 0;
            long mihomoTotalDown = input.Mihomo.Connected ? input.Mihomo.DeltaDirectDownBytes + input.Mihomo.DeltaProxyDownBytes : 0;

            long nonMihomoDirectUp = Math.Max(0, input.NicTotalUpDeltaBytes - mihomoTotalUp);
            long nonMihomoDirectDown = Math.Max(0, input.NicTotalDownDeltaBytes - mihomoTotalDown);

            totalDirectUpBytes = nonMihomoDirectUp + (input.Mihomo.Connected ? input.Mihomo.DeltaDirectUpBytes : 0);
            totalDirectDownBytes = nonMihomoDirectDown + (input.Mihomo.Connected ? input.Mihomo.DeltaDirectDownBytes : 0);
        }

        _sessionDirectUp += totalDirectUpBytes;
        _sessionDirectDown += totalDirectDownBytes;
        _sessionProxyUp += totalProxyUpBytes;
        _sessionProxyDown += totalProxyDownBytes;

        var breakdowns = new Dictionary<string, ProcessTrafficBreakdown>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in accum)
        {
            var v = kv.Value;
            long dBytes = v.DirectUp + v.DirectDown;
            long pBytes = v.ProxyUp + v.ProxyDown;

            _sessionTotals.TryGetValue(kv.Key, out var prevTot);
            var newTot = (prevTot.DirectBytes + dBytes, prevTot.ProxyBytes + pBytes);
            _sessionTotals[kv.Key] = newTot;

            breakdowns[kv.Key] = new ProcessTrafficBreakdown
            {
                ProcessKey = kv.Key,
                Pid = v.Pid,
                Name = v.Name,
                ExecutablePath = v.Path,
                DirectUpBps = v.DirectUp / dt,
                DirectDownBps = v.DirectDown / dt,
                ProxyUpBps = v.ProxyUp / dt,
                ProxyDownBps = v.ProxyDown / dt,
                DeltaDirectUpBytes = v.DirectUp,
                DeltaDirectDownBytes = v.DirectDown,
                DeltaProxyUpBytes = v.ProxyUp,
                DeltaProxyDownBytes = v.ProxyDown,
                SessionDirectBytes = newTot.Item1,
                SessionProxyBytes = newTot.Item2,
                TopProxyNode = v.TopNode,
                ActiveProxyConnCount = v.ConnCount,
                IsProxyCore = v.IsProxyCore
            };
        }

        double directUpBps = totalDirectUpBytes / dt;
        double directDownBps = totalDirectDownBytes / dt;
        double proxyUpBps = totalProxyUpBytes / dt;
        double proxyDownBps = totalProxyDownBytes / dt;

        var summary = new NetworkSummary
        {
            TotalUpBps = directUpBps + proxyUpBps,
            TotalDownBps = directDownBps + proxyDownBps,
            DirectUpBps = directUpBps,
            DirectDownBps = directDownBps,
            ProxyUpBps = proxyUpBps,
            ProxyDownBps = proxyDownBps,
            SessionDirectUpBytes = _sessionDirectUp,
            SessionDirectDownBytes = _sessionDirectDown,
            SessionProxyUpBytes = _sessionProxyUp,
            SessionProxyDownBytes = _sessionProxyDown,
            MihomoConnected = input.Mihomo.Connected,
            MihomoVersion = input.Mihomo.Version,
            IsTunModeActive = input.Mihomo.IsTunEnabled,
            EtwNetworkAvailable = input.EtwAvailable,
            ActiveAdapterName = input.ActiveAdapterName
        };

        return new TrafficFusionResult
        {
            Summary = summary,
            DeltaDirectUpBytes = totalDirectUpBytes,
            DeltaDirectDownBytes = totalDirectDownBytes,
            DeltaProxyUpBytes = totalProxyUpBytes,
            DeltaProxyDownBytes = totalProxyDownBytes,
            ProcessTraffics = breakdowns
        };
    }

    public static string NormalizeKey(string? executablePath, string? processName)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
            return executablePath.Trim().ToLowerInvariant();
        var name = (processName ?? string.Empty).Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.ToLowerInvariant();
    }
}
