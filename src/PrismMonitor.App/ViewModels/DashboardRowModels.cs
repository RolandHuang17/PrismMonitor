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
}

public sealed class ComputeProcessRow
{
    public int Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? Icon => ProcessIconCache.GetIcon(ExecutablePath);

    public double CpuPercent { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public double GpuPercent { get; init; }
    public long GpuDedicatedBytes { get; init; }
    public string GpuEngineSummary { get; init; } = string.Empty;

    public string CpuText => $"{CpuPercent:0.0}%";
    public string WorkingSetText => Formatters.FormatBytes(WorkingSetBytes);
    public string PrivateText => Formatters.FormatBytes(PrivateBytes);
    public string GpuText => GpuPercent > 0.05 ? $"{GpuPercent:0.0}%" : "0%";
    public string VramText => GpuDedicatedBytes > 0 ? Formatters.FormatBytes(GpuDedicatedBytes) : "--";

    public static ComputeProcessRow From(ProcessTelemetry p) => new()
    {
        Pid = p.Pid,
        Name = p.Name,
        ExecutablePath = p.ExecutablePath,
        CpuPercent = p.CpuPercent,
        WorkingSetBytes = p.WorkingSetBytes,
        PrivateBytes = p.PrivateBytes,
        GpuPercent = p.GpuPercent,
        GpuDedicatedBytes = p.GpuDedicatedBytes,
        GpuEngineSummary = string.IsNullOrEmpty(p.GpuEngineSummary) ? "--" : p.GpuEngineSummary
    };
}

public sealed class ConnectionRow
{
    public string ProcessName { get; init; } = string.Empty;
    public string ProcessPath { get; init; } = string.Empty;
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
        ProcessName = r.ProcessName,
        ProcessPath = r.ProcessPath,
        Destination = r.DisplayDestination,
        Rule = r.DisplayRule,
        Node = r.EffectiveNode,
        RouteKind = r.RouteKind,
        DownBps = r.DownBps,
        UpBps = r.UpBps,
        TotalBytes = r.TotalUploadBytes + r.TotalDownloadBytes
    };
}
