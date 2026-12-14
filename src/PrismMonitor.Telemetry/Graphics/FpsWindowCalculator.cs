namespace PrismMonitor.Telemetry.Graphics;

public readonly record struct FpsMetrics(
    double CurrentFps,
    double OnePercentLowFps,
    double FrameTimeMs,
    bool IsActive);

public sealed class FpsWindowCalculator
{
    private readonly double _windowSeconds;
    private readonly Dictionary<int, Queue<double>> _timestampsByPid = new();
    private readonly object _lock = new();

    public FpsWindowCalculator(double windowSeconds = 2.0)
    {
        _windowSeconds = Math.Max(0.5, windowSeconds);
    }

    public void RecordFrame(int pid, double timestampSeconds)
    {
        if (pid <= 0) return;
        lock (_lock)
        {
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
            // Prune stale queues
            foreach (var key in _timestampsByPid.Keys.ToArray())
            {
                var q = _timestampsByPid[key];
                PruneOld(q, nowSeconds);
                if (q.Count == 0) _timestampsByPid.Remove(key);
            }

            if (targetPid <= 0 || !_timestampsByPid.TryGetValue(targetPid, out var queue) || queue.Count < 2)
            {
                return new FpsMetrics(0, 0, 0, false);
            }

            var arr = queue.ToArray();
            double span = arr[^1] - arr[0];
            if (span <= 0.05)
                return new FpsMetrics(0, 0, 0, false);

            // If no frame arrived in the last 0.8s, rendering stopped
            if (nowSeconds - arr[^1] > 0.8)
                return new FpsMetrics(0, 0, 0, false);

            int frameIntervals = arr.Length - 1;
            double fps = frameIntervals / span;
            double avgFrameMs = (span * 1000.0) / frameIntervals;

            var deltas = new double[frameIntervals];
            for (int i = 0; i < frameIntervals; i++)
            {
                deltas[i] = Math.Max(0.0001, arr[i + 1] - arr[i]);
            }
            Array.Sort(deltas);

            int p99Index = Math.Min(deltas.Length - 1, (int)Math.Floor(deltas.Length * 0.99));
            double p99FrameSec = deltas[p99Index];
            double onePercentLow = p99FrameSec > 0 ? 1.0 / p99FrameSec : fps;

            return new FpsMetrics(
                Math.Round(fps, 1),
                Math.Round(Math.Min(fps, onePercentLow), 1),
                Math.Round(avgFrameMs, 2),
                true);
        }
    }

    public (int Pid, FpsMetrics Metrics) ComputeForForegroundOrMostActive(int foregroundPid, double nowSeconds)
    {
        var fg = Compute(foregroundPid, nowSeconds);
        if (fg.IsActive) return (foregroundPid, fg);

        lock (_lock)
        {
            int bestPid = 0;
            int bestCount = 0;
            foreach (var kv in _timestampsByPid)
            {
                PruneOld(kv.Value, nowSeconds);
                if (kv.Value.Count > bestCount && kv.Value.Count >= 4)
                {
                    bestCount = kv.Value.Count;
                    bestPid = kv.Key;
                }
            }
            if (bestPid > 0)
            {
                // Unlock before calling Compute (or compute inline)
                var arr = _timestampsByPid[bestPid].ToArray();
                if (arr.Length >= 2 && (nowSeconds - arr[^1]) <= 0.8)
                {
                    double span = arr[^1] - arr[0];
                    if (span > 0.05)
                    {
                        double fps = (arr.Length - 1) / span;
                        double avgMs = (span * 1000.0) / (arr.Length - 1);
                        var deltas = new double[arr.Length - 1];
                        for (int i = 0; i < deltas.Length; i++)
                            deltas[i] = Math.Max(0.0001, arr[i + 1] - arr[i]);
                        Array.Sort(deltas);
                        double p99 = deltas[Math.Min(deltas.Length - 1, (int)Math.Floor(deltas.Length * 0.99))];
                        double low = p99 > 0 ? Math.Min(fps, 1.0 / p99) : fps;
                        return (bestPid, new FpsMetrics(Math.Round(fps, 1), Math.Round(low, 1), Math.Round(avgMs, 2), true));
                    }
                }
            }
        }

        return (foregroundPid, new FpsMetrics(0, 0, 0, false));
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
