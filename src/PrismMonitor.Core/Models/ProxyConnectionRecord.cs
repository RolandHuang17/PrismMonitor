namespace PrismMonitor.Core.Models;

public enum TrafficRouteKind
{
    Direct,
    Proxy,
    Reject
}

public sealed class ProxyConnectionRecord
{
    public string Id { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string ProcessPath { get; init; } = string.Empty;
    public int? Pid { get; init; }
    public string Host { get; init; } = string.Empty;
    public string DestinationIp { get; init; } = string.Empty;
    public string DestinationPort { get; init; } = string.Empty;
    public string Network { get; init; } = "tcp";
    public string Rule { get; init; } = string.Empty;
    public string RulePayload { get; init; } = string.Empty;
    public string[] Chains { get; init; } = Array.Empty<string>();
    public TrafficRouteKind RouteKind { get; init; }
    public string EffectiveNode { get; init; } = string.Empty;
    public double UpBps { get; init; }
    public double DownBps { get; init; }
    public long TotalUploadBytes { get; init; }
    public long TotalDownloadBytes { get; init; }

    public string DisplayDestination => !string.IsNullOrWhiteSpace(Host)
        ? $"{Host}:{DestinationPort}"
        : $"{DestinationIp}:{DestinationPort}";

    public string DisplayRule => string.IsNullOrWhiteSpace(RulePayload)
        ? Rule
        : $"{Rule} ({RulePayload})";
}
