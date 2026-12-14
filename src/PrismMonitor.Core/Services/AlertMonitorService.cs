using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.Core.Services;

public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

public sealed record AlertRecord(
    DateTime Timestamp,
    AlertSeverity Severity,
    string RuleKey,
    string Title,
    string Message);

public sealed class AlertMonitorService
{
    private const int MaxHistoryCount = 25;
    private const double HysteresisDelta = 3.0;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    private sealed class RuleState
    {
        public bool Armed = true;
        public DateTime LastTriggeredUtc = DateTime.MinValue;
    }

    private readonly Dictionary<string, RuleState> _ruleStates = new(StringComparer.Ordinal);
    private readonly List<AlertRecord> _history = new();
    private readonly object _lock = new();
    private string _lastProxyQuotaDate = string.Empty;

    public IReadOnlyList<AlertRecord> RecentAlerts
    {
        get
        {
            lock (_lock)
            {
                return _history.ToArray();
            }
        }
    }

    public IReadOnlyList<AlertRecord> Evaluate(TelemetrySnapshot snap, AppSettings settings, DateTime utcNow)
    {
        if (!settings.EnableAlerts)
            return Array.Empty<AlertRecord>();

        var emitted = new List<AlertRecord>();
        lock (_lock)
        {
            // 1. CPU Temperature
            if (snap.Hardware.CpuTempC.HasValue)
            {
                double temp = snap.Hardware.CpuTempC.Value;
                CheckThreshold(
                    "cpu_temp",
                    temp,
                    settings.CpuTempAlertC,
                    utcNow,
                    snap.Timestamp,
                    AlertSeverity.Critical,
                    "CPU 温度告警",
                    $"CPU 温度达到 {temp:0.0}°C（阈值 {settings.CpuTempAlertC:0}°C）",
                    emitted);
            }

            // 2. GPU Temperature (dedicated preferred)
            var gpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
            if (gpu?.TempC is double gpuTemp)
            {
                CheckThreshold(
                    "gpu_temp",
                    gpuTemp,
                    settings.GpuTempAlertC,
                    utcNow,
                    snap.Timestamp,
                    AlertSeverity.Critical,
                    "GPU 温度告警",
                    $"{gpu.Name} 温度达到 {gpuTemp:0.0}°C（阈值 {settings.GpuTempAlertC:0}°C）",
                    emitted);
            }

            // 3. RAM Usage %
            double ramPct = snap.Hardware.RamUsagePercent;
            if (ramPct > 0)
            {
                CheckThreshold(
                    "ram_pct",
                    ramPct,
                    settings.RamAlertPercent,
                    utcNow,
                    snap.Timestamp,
                    AlertSeverity.Warning,
                    "内存占用告警",
                    $"系统内存占用已达 {ramPct:0.0}%（{Formatters.FormatBytes(snap.Hardware.RamUsedBytes)} / {Formatters.FormatBytes(snap.Hardware.RamTotalBytes)}）",
                    emitted);
            }

            // 4. Daily Proxy Quota (MB) - once per local date
            if (settings.DailyProxyQuotaMB > 0)
            {
                long quotaBytes = settings.DailyProxyQuotaMB * 1024L * 1024L;
                string dateKey = snap.Timestamp.ToString("yyyy-MM-dd");
                if (snap.Network.TodayProxyBytes >= quotaBytes && _lastProxyQuotaDate != dateKey)
                {
                    _lastProxyQuotaDate = dateKey;
                    var rec = new AlertRecord(
                        snap.Timestamp,
                        AlertSeverity.Warning,
                        "proxy_quota",
                        "今日梯子流量额度提醒",
                        $"今日代理累计已使用 {Formatters.FormatBytes(snap.Network.TodayProxyBytes)}，已达到设定阈值 {settings.DailyProxyQuotaMB} MB");
                    RecordAlert(rec, emitted);
                }
            }
        }

        return emitted;
    }

    private void CheckThreshold(
        string key,
        double value,
        double threshold,
        DateTime utcNow,
        DateTime localTimestamp,
        AlertSeverity severity,
        string title,
        string message,
        List<AlertRecord> emitted)
    {
        if (!_ruleStates.TryGetValue(key, out var state))
        {
            state = new RuleState();
            _ruleStates[key] = state;
        }

        if (value <= threshold - HysteresisDelta)
        {
            state.Armed = true;
            return;
        }

        if (value >= threshold && state.Armed && (utcNow - state.LastTriggeredUtc) >= Cooldown)
        {
            state.Armed = false;
            state.LastTriggeredUtc = utcNow;
            RecordAlert(new AlertRecord(localTimestamp, severity, key, title, message), emitted);
        }
    }

    private void RecordAlert(AlertRecord record, List<AlertRecord> emitted)
    {
        emitted.Add(record);
        _history.Insert(0, record);
        if (_history.Count > MaxHistoryCount)
        {
            _history.RemoveRange(MaxHistoryCount, _history.Count - MaxHistoryCount);
        }
    }
}
