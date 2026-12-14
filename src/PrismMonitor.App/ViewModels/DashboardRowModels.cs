using System.Windows.Media;
using PrismMonitor.App.Controls;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.ViewModels;

public sealed class NetworkProcessRow
{
    public int Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? Icon => ProcessIconCache.GetIcon(ExecutablePath);

    public double DirectDownBps { get; init; }
    public double DirectUpBps { get; init; }
    public double ProxyDownBps { get; init; }
    public double ProxyUpBps { get; init; }
    public long SessionDirectBytes { get; init; }
    public long SessionProxyBytes { get; init; }
    public string TopProxyNode { get; init; } = string.Empty;
    public int ActiveProxyConnCount { get; init; }
    public bool IsProxyCore { get; init; }

    public string DisplayName => IsProxyCore ? $"{Name} (代理内核)" : Name;
    public string DirectSpeedText => $"↓{Formatters.FormatSpeedCompact(DirectDownBps)} ↑{Formatters.FormatSpeedCompact(DirectUpBps)}";
    public string ProxySpeedText => $"↓{Formatters.FormatSpeedCompact(ProxyDownBps)} ↑{Formatters.FormatSpeedCompact(ProxyUpBps)}";
    public string SessionTotalText => $"{Formatters.FormatBytes(SessionDirectBytes)} / {Formatters.FormatBytes(SessionProxyBytes)}";
    public string NodeText => string.IsNullOrEmpty(TopProxyNode) ? (SessionDirectBytes > 0 || DirectDownBps > 0 ? "DIRECT" : "--") : TopProxyNode;

    public static NetworkProcessRow From(ProcessTelemetry p) => new()
    {
        Pid = p.Pid,
        Name = p.Name,
        ExecutablePath = p.ExecutablePath,
        DirectDownBps = p.DirectDownBps,
        DirectUpBps = p.DirectUpBps,
        ProxyDownBps = p.ProxyDownBps,
        ProxyUpBps = p.ProxyUpBps,
        SessionDirectBytes = p.SessionDirectBytes,
        SessionProxyBytes = p.SessionProxyBytes,
        TopProxyNode = p.TopProxyNode,
        ActiveProxyConnCount = p.ActiveProxyConnCount,
        IsProxyCore = p.IsProxyCore
    };

    public static NetworkProcessRow FromLedger(AppLedgerSummaryItem item) => new()
    {
        Pid = 0,
        Name = item.AppName,
        ExecutablePath = item.ExecutablePath,
        DirectDownBps = 0,
        DirectUpBps = 0,
        ProxyDownBps = 0,
        ProxyUpBps = 0,
        SessionDirectBytes = item.TotalDirectBytes,
        SessionProxyBytes = item.TotalProxyBytes,
        TopProxyNode = item.LastProxyNode
    };
}

public sealed class ComputeProcessRow
{
    public int Pid { get; init; }
    public int InstanceCount { get; init; } = 1;
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? Icon => ProcessIconCache.GetIcon(ExecutablePath);

    public double CpuPercent { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public double GpuPercent { get; init; }
    public long GpuDedicatedBytes { get; init; }
    public string GpuEngineSummary { get; init; } = string.Empty;
    public double DiskReadBps { get; init; }
    public double DiskWriteBps { get; init; }

    public string DisplayName => InstanceCount > 1 ? $"{Name} ({InstanceCount})" : Name;
    public string PidText => InstanceCount > 1 ? $"{InstanceCount} 个" : Pid.ToString();
    public string CpuText => $"{CpuPercent:0.0}%";
    public string WorkingSetText => Formatters.FormatBytes(WorkingSetBytes);
    public string PrivateText => Formatters.FormatBytes(PrivateBytes);
    public string GpuText => GpuPercent > 0.05 ? $"{GpuPercent:0.0}%" : "0%";
    public string VramText => GpuDedicatedBytes > 0 ? Formatters.FormatBytes(GpuDedicatedBytes) : "--";
    public string DiskIoText => (DiskReadBps + DiskWriteBps) >= 1024
        ? $"读{Formatters.FormatSpeedCompact(DiskReadBps)} 写{Formatters.FormatSpeedCompact(DiskWriteBps)}"
        : "--";

    public static ComputeProcessRow From(ProcessTelemetry p) => new()
    {
        Pid = p.Pid,
        InstanceCount = p.InstanceCount,
        Name = p.Name,
        ExecutablePath = p.ExecutablePath,
        CpuPercent = p.CpuPercent,
        WorkingSetBytes = p.WorkingSetBytes,
        PrivateBytes = p.PrivateBytes,
        GpuPercent = p.GpuPercent,
        GpuDedicatedBytes = p.GpuDedicatedBytes,
        GpuEngineSummary = string.IsNullOrEmpty(p.GpuEngineSummary) ? "--" : p.GpuEngineSummary,
        DiskReadBps = p.DiskReadBps,
        DiskWriteBps = p.DiskWriteBps
    };
}

public sealed class ConnectionRow
{
    public string Id { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string ProcessPath { get; init; } = string.Empty;
    public string RawHost { get; init; } = string.Empty;
    public string Destination { get; init; } = string.Empty;
    public string Rule { get; init; } = string.Empty;
    public string Node { get; init; } = string.Empty;
    public TrafficRouteKind RouteKind { get; init; }
    public double DownBps { get; init; }
    public double UpBps { get; init; }
    public long TotalBytes { get; init; }

    public string RouteTag => RouteKind switch
    {
        TrafficRouteKind.Proxy => "梯子",
        TrafficRouteKind.Reject => "拦截",
        _ => "直连"
    };
    public string DownText => Formatters.FormatSpeed(DownBps);
    public string UpText => Formatters.FormatSpeed(UpBps);
    public string TotalText => Formatters.FormatBytes(TotalBytes);

    public static ConnectionRow From(ProxyConnectionRecord r) => new()
    {
        Id = r.Id,
        ProcessName = r.ProcessName,
        ProcessPath = r.ProcessPath,
        RawHost = !string.IsNullOrEmpty(r.Host) ? r.Host : r.DestinationIp,
        Destination = r.DisplayDestination,
        Rule = r.DisplayRule,
        Node = r.EffectiveNode,
        RouteKind = r.RouteKind,
        DownBps = r.DownBps,
        UpBps = r.UpBps,
        TotalBytes = r.TotalUploadBytes + r.TotalDownloadBytes
    };
}
