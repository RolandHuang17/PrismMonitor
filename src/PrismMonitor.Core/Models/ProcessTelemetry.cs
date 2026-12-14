namespace PrismMonitor.Core.Models;

public sealed class ProcessTelemetry
{
    public int Pid { get; init; }
    public int InstanceCount { get; init; } = 1;
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;

    public double CpuPercent { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }

    public double GpuPercent { get; init; }
    public long GpuDedicatedBytes { get; init; }
    public long GpuSharedBytes { get; init; }
    public string GpuEngineSummary { get; init; } = string.Empty;

    public double DiskReadBps { get; init; }
    public double DiskWriteBps { get; init; }
    public double TotalDiskIoBps => DiskReadBps + DiskWriteBps;

    public double DirectUpBps { get; init; }
    public double DirectDownBps { get; init; }
    public double ProxyUpBps { get; init; }
    public double ProxyDownBps { get; init; }

    public long SessionDirectBytes { get; init; }
    public long SessionProxyBytes { get; init; }

    public string TopProxyNode { get; init; } = string.Empty;
    public int ActiveProxyConnCount { get; init; }
    public bool IsProxyCore { get; init; }

    public double TotalUpBps => DirectUpBps + ProxyUpBps;
    public double TotalDownBps => DirectDownBps + ProxyDownBps;
    public double TotalNetBps => TotalUpBps + TotalDownBps;
    public bool HasProxyTraffic => ProxyUpBps > 0.5 || ProxyDownBps > 0.5 || SessionProxyBytes > 0;
    public bool HasDirectTraffic => DirectUpBps > 0.5 || DirectDownBps > 0.5 || SessionDirectBytes > 0;
}
