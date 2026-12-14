namespace PrismMonitor.Core.Models;

public sealed class AppTrafficEntry
{
    public string AppName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public long DirectUpBytes { get; set; }
    public long DirectDownBytes { get; set; }
    public long ProxyUpBytes { get; set; }
    public long ProxyDownBytes { get; set; }
    public string LastProxyNode { get; set; } = string.Empty;
}

public sealed class DailyTrafficRecord
{
    public string DateKey { get; set; } = string.Empty;
    public long TotalDirectUpBytes { get; set; }
    public long TotalDirectDownBytes { get; set; }
    public long TotalProxyUpBytes { get; set; }
    public long TotalProxyDownBytes { get; set; }
    public Dictionary<string, AppTrafficEntry> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> NodeBytes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public readonly record struct DailyTrafficPoint(string DateKey, long DirectBytes, long ProxyBytes);

public readonly record struct NodeTrafficBreakdownItem(string NodeName, long Bytes, double SharePercent, bool IsDirect);

public sealed class TrafficLedgerDocument
{
    public Dictionary<string, DailyTrafficRecord> Days { get; set; } = new(StringComparer.Ordinal);
}

public sealed class AppLedgerSummaryItem
{
    public string AppName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public long DirectUpBytes { get; init; }
    public long DirectDownBytes { get; init; }
    public long ProxyUpBytes { get; init; }
    public long ProxyDownBytes { get; init; }
    public string LastProxyNode { get; init; } = string.Empty;

    public long TotalDirectBytes => DirectUpBytes + DirectDownBytes;
    public long TotalProxyBytes => ProxyUpBytes + ProxyDownBytes;
    public long TotalBytes => TotalDirectBytes + TotalProxyBytes;
}

public sealed class TrafficLedgerSummary
{
    public long TotalDirectUpBytes { get; init; }
    public long TotalDirectDownBytes { get; init; }
    public long TotalProxyUpBytes { get; init; }
    public long TotalProxyDownBytes { get; init; }
    public IReadOnlyList<AppLedgerSummaryItem> Apps { get; init; } = Array.Empty<AppLedgerSummaryItem>();

    public long TotalDirectBytes => TotalDirectUpBytes + TotalDirectDownBytes;
    public long TotalProxyBytes => TotalProxyUpBytes + TotalProxyDownBytes;
}
