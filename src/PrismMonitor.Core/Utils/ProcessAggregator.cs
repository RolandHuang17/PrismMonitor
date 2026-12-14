using PrismMonitor.Core.Models;

namespace PrismMonitor.Core.Utils;

public static class ProcessAggregator
{
    public static List<ProcessTelemetry> AggregateByApp(IEnumerable<ProcessTelemetry> processes)
    {
        var groups = new Dictionary<string, List<ProcessTelemetry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in processes)
        {
            string key = BuildAppKey(p.ExecutablePath, p.Name);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<ProcessTelemetry>(4);
                groups[key] = list;
            }
            list.Add(p);
        }

        var result = new List<ProcessTelemetry>(groups.Count);
        foreach (var list in groups.Values)
        {
            if (list.Count == 1)
            {
                result.Add(list[0]);
                continue;
            }

            ProcessTelemetry primary = list[0];
            double sumCpu = 0;
            long sumWs = 0;
            long sumPriv = 0;
            double sumGpu = 0;
            long sumDedVram = 0;
            long sumShdVram = 0;
            double sumDirectUp = 0, sumDirectDown = 0, sumProxyUp = 0, sumProxyDown = 0;
            double sumDiskRead = 0, sumDiskWrite = 0;
            long sumSessDirect = 0, sumSessProxy = 0;
            int sumConns = 0;
            bool isCore = false;
            string topNode = string.Empty;
            string topEngine = string.Empty;
            double bestEngGpu = -1;
            string bestPath = string.Empty;

            foreach (var p in list)
            {
                if (p.WorkingSetBytes > primary.WorkingSetBytes) primary = p;
                if (string.IsNullOrEmpty(bestPath) && !string.IsNullOrEmpty(p.ExecutablePath))
                    bestPath = p.ExecutablePath;

                sumCpu += p.CpuPercent;
                sumWs += p.WorkingSetBytes;
                sumPriv += p.PrivateBytes;
                sumGpu += p.GpuPercent;
                sumDedVram += p.GpuDedicatedBytes;
                sumShdVram += p.GpuSharedBytes;
                sumDirectUp += p.DirectUpBps;
                sumDirectDown += p.DirectDownBps;
                sumProxyUp += p.ProxyUpBps;
                sumProxyDown += p.ProxyDownBps;
                sumDiskRead += p.DiskReadBps;
                sumDiskWrite += p.DiskWriteBps;
                sumSessDirect += p.SessionDirectBytes;
                sumSessProxy += p.SessionProxyBytes;
                sumConns += p.ActiveProxyConnCount;
                isCore |= p.IsProxyCore;

                if (string.IsNullOrEmpty(topNode) && !string.IsNullOrEmpty(p.TopProxyNode))
                    topNode = p.TopProxyNode;
                if (!string.IsNullOrEmpty(p.GpuEngineSummary) && p.GpuPercent > bestEngGpu)
                {
                    bestEngGpu = p.GpuPercent;
                    topEngine = p.GpuEngineSummary;
                }
            }

            result.Add(new ProcessTelemetry
            {
                Pid = primary.Pid,
                InstanceCount = list.Count,
                Name = primary.Name,
                ExecutablePath = bestPath,
                CpuPercent = Math.Round(Math.Clamp(sumCpu, 0, 100.0), 1),
                WorkingSetBytes = sumWs,
                PrivateBytes = sumPriv,
                GpuPercent = Math.Round(Math.Clamp(sumGpu, 0, 100.0), 1),
                GpuDedicatedBytes = sumDedVram,
                GpuSharedBytes = sumShdVram,
                GpuEngineSummary = topEngine,
                DiskReadBps = sumDiskRead,
                DiskWriteBps = sumDiskWrite,
                DirectUpBps = sumDirectUp,
                DirectDownBps = sumDirectDown,
                ProxyUpBps = sumProxyUp,
                ProxyDownBps = sumProxyDown,
                SessionDirectBytes = sumSessDirect,
                SessionProxyBytes = sumSessProxy,
                TopProxyNode = topNode,
                ActiveProxyConnCount = sumConns,
                IsProxyCore = isCore
            });
        }

        return result;
    }

    private static string BuildAppKey(string? exePath, string? name)
    {
        if (!string.IsNullOrWhiteSpace(exePath))
            return exePath.Trim().ToLowerInvariant();
        var clean = (name ?? string.Empty).Trim();
        if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            clean = clean[..^4];
        return clean.ToLowerInvariant();
    }
}
