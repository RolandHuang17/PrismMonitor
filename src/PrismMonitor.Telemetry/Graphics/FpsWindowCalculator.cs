namespace PrismMonitor.Telemetry.Graphics;

public readonly record struct FpsMetrics(
    double CurrentFps,
    double OnePercentLowFps,
    double ZeroPointOnePercentLowFps,
    double FrameTimeMs,
    bool IsActive);

public sealed class FpsWindowCalculator
{
    private static readonly HashSet<string> IgnoredDesktopShellApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm",
        "explorer",
        "logioptionsmgr",
        "logioptions",
        "textinputhost",
        "searchhost",
        "shellexperiencehost",
        "startmenuexperiencehost",
        "widgetboard",
        "widgets",
        "prismmonitor.app"
    };

    private readonly double _windowSeconds;
    private readonly Dictionary<int, Queue<double>> _timestampsByPid = new();
    private readonly Dictionary<int, double> _lastTimestampByPid = new();
    private readonly object _lock = new();

    public FpsWindowCalculator(double windowSeconds = 2.0)
    {
        _windowSeconds = Math.Max(0.5, windowSeconds);
    }

    public static bool IsIgnoredApp(string? appName)
    {
        var norm = NormalizeAppName(appName);
        return !string.IsNullOrEmpty(norm) && IgnoredDesktopShellApps.Contains(norm);
    }

    public static string NormalizeAppName(string? name)
    {
        var s = (name ?? string.Empty).Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        return s.ToLowerInvariant();
    }

    public void RecordFrame(int pid, double timestampSeconds)
    {
        if (pid <= 0) return;
        lock (_lock)
        {
            // Filter sub-0.5ms duplicate DXGI Present bursts from multi-swapchain compositors
            if (_lastTimestampByPid.TryGetValue(pid, out double prevTs) && (timestampSeconds - prevTs) < 0.0005)
                return;

            _lastTimestampByPid[pid] = timestampSeconds;
            if (!_timestampsByPid.TryGetValue(pid, out var queue))
            {
                queue = new Queue<double>(256);
                _timestampsByPid[pid] = queue;
            }
            queue.Enqueue(timestampSeconds);
            PruneOld(queue, timestampSeconds);
        }
    }

    public FpsMetrics Compute(int targetPid, double nowSeconds)
    {
        lock (_lock)
        {
            PruneAll(nowSeconds);
            if (targetPid <= 0 || !_timestampsByPid.TryGetValue(targetPid, out var queue))
                return new FpsMetrics(0, 0, 0, 0, false);

            return ComputeFromQueue(queue, nowSeconds);
        }
    }

    public (int Pid, FpsMetrics Metrics) ComputeForForegroundApp(
        int foregroundPid,
        string foregroundAppName,
        Func<int, string> pidNameResolver,
        double nowSeconds)
    {
        string fgNorm = NormalizeAppName(foregroundAppName);
        if (IsIgnoredApp(fgNorm))
            return (foregroundPid, new FpsMetrics(0, 0, 0, 0, false));

        lock (_lock)
        {
            PruneAll(nowSeconds);

            if (foregroundPid > 0 && _timestampsByPid.TryGetValue(foregroundPid, out var fgQueue))
            {
                var fgMetrics = ComputeFromQueue(fgQueue, nowSeconds);
                if (fgMetrics.IsActive)
                    return (foregroundPid, fgMetrics);
            }

            // Check sibling PIDs of the SAME foreground application (e.g. Chrome/Edge GPU child process)
            if (!string.IsNullOrEmpty(fgNorm))
            {
                int bestSiblingPid = 0;
                int bestCount = 0;
                foreach (var kv in _timestampsByPid)
                {
                    if (kv.Key == foregroundPid || kv.Value.Count < 4) continue;
                    string procNorm = NormalizeAppName(pidNameResolver(kv.Key));
                    if (procNorm == fgNorm && kv.Value.Count > bestCount)
                    {
                        bestCount = kv.Value.Count;
                        bestSiblingPid = kv.Key;
                    }
                }

                if (bestSiblingPid > 0 && _timestampsByPid.TryGetValue(bestSiblingPid, out var sibQueue))
                {
                    var sibMetrics = ComputeFromQueue(sibQueue, nowSeconds);
                    if (sibMetrics.IsActive)
                        return (bestSiblingPid, sibMetrics);
                }
            }
        }

        return (foregroundPid, new FpsMetrics(0, 0, 0, 0, false));
    }

    private static FpsMetrics ComputeFromQueue(Queue<double> queue, double nowSeconds)
    {
        if (queue.Count < 2)
            return new FpsMetrics(0, 0, 0, 0, false);

        var arr = queue.ToArray();
        double span = arr[^1] - arr[0];
        if (span <= 0.05)
            return new FpsMetrics(0, 0, 0, 0, false);

        if (nowSeconds - arr[^1] > 0.8)
            return new FpsMetrics(0, 0, 0, 0, false);

        int frameIntervals = arr.Length - 1;
        double fps = frameIntervals / span;
        double avgFrameMs = (span * 1000.0) / frameIntervals;

        var deltas = new double[frameIntervals];
        for (int i = 0; i < frameIntervals; i++)
        {
            deltas[i] = Math.Max(0.0005, arr[i + 1] - arr[i]);
        }
        Array.Sort(deltas);

        int p99Index = Math.Min(deltas.Length - 1, (int)Math.Floor(deltas.Length * 0.99));
        double p99FrameSec = deltas[p99Index];
        double onePercentLow = p99FrameSec > 0 ? 1.0 / p99FrameSec : fps;

        // 0.1% Low FPS: average of the worst max(1, ceil(n * 0.001)) frame times
        int worstCount = Math.Max(1, (int)Math.Ceiling(deltas.Length * 0.001));
        double worstSum = 0;
        for (int i = deltas.Length - worstCount; i < deltas.Length; i++)
        {
            worstSum += deltas[i];
        }
        double worstAvgSec = worstSum / worstCount;
        double zeroPointOneLow = worstAvgSec > 0 ? 1.0 / worstAvgSec : onePercentLow;

        return new FpsMetrics(
            Math.Round(fps, 1),
            Math.Round(Math.Min(fps, onePercentLow), 1),
            Math.Round(Math.Min(onePercentLow, zeroPointOneLow), 1),
            Math.Round(avgFrameMs, 2),
            true);
    }

    private void PruneAll(double nowSeconds)
    {
        foreach (var key in _timestampsByPid.Keys.ToArray())
        {
            var q = _timestampsByPid[key];
            PruneOld(q, nowSeconds);
            if (q.Count == 0)
            {
                _timestampsByPid.Remove(key);
                _lastTimestampByPid.Remove(key);
            }
        }
    }

    private void PruneOld(Queue<double> queue, double nowSeconds)
    {
        double cutoff = nowSeconds - _windowSeconds;
        while (queue.Count > 0 && queue.Peek() < cutoff)
        {
            queue.Dequeue();
        }
    }
}
