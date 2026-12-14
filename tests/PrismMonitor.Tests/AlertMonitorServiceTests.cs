using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using Xunit;

namespace PrismMonitor.Tests;

public class AlertMonitorServiceTests
{
    private static TelemetrySnapshot MakeSnapshot(
        double? cpuTemp = 55,
        double? gpuTemp = 50,
        long ramUsed = 4_000_000_000,
        long ramTotal = 10_000_000_000,
        long todayProxyBytes = 0,
        DateTime? timestamp = null)
    {
        return new TelemetrySnapshot
        {
            Timestamp = timestamp ?? new DateTime(2026, 12, 15, 4, 15, 0),
            Hardware = new HardwareSummary
            {
                CpuTempC = cpuTemp,
                RamUsedBytes = ramUsed,
                RamTotalBytes = ramTotal,
                Gpus = new[]
                {
                    new GpuSummary { Name = "RTX 3060", IsDedicated = true, TempC = gpuTemp }
                }
            },
            Network = new NetworkSummary
            {
                TodayProxyBytes = todayProxyBytes
            }
        };
    }

    [Fact]
    public void Evaluate_TriggersOnThreshold_SuppressesInCooldown_AndRearmsAfterHysteresis()
    {
        var svc = new AlertMonitorService();
        var cfg = new AppSettings
        {
            EnableAlerts = true,
            CpuTempAlertC = 88,
            GpuTempAlertC = 85,
            RamAlertPercent = 90,
            DailyProxyQuotaMB = 0
        };

        var t0 = new DateTime(2026, 12, 15, 4, 0, 0, DateTimeKind.Utc);

        // Normal values -> no alerts
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 70, gpuTemp: 65, ramUsed: 5_000_000_000), cfg, t0));

        // Exceed CPU temp (89 >= 88) & RAM (92% >= 90%)
        var a1 = svc.Evaluate(MakeSnapshot(cpuTemp: 89, gpuTemp: 85, ramUsed: 9_200_000_000), cfg, t0.AddSeconds(5));
        Assert.Equal(3, a1.Count);
        Assert.Contains(a1, a => a.RuleKey == "cpu_temp" && a.Severity == AlertSeverity.Critical);
        Assert.Contains(a1, a => a.RuleKey == "gpu_temp" && a.Severity == AlertSeverity.Critical);
        Assert.Contains(a1, a => a.RuleKey == "ram_pct" && a.Severity == AlertSeverity.Warning);

        // Immediate repeat stays suppressed even after dropping 1C (within hysteresis)
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 89, gpuTemp: 86, ramUsed: 9_300_000_000), cfg, t0.AddMinutes(1)));
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 87, gpuTemp: 84, ramUsed: 8_900_000_000), cfg, t0.AddMinutes(6)));

        // Drop >= 3 units below threshold -> re-armed, but still needs cooldown elapsed
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 84, gpuTemp: 80, ramUsed: 8_500_000_000), cfg, t0.AddMinutes(2)));
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 90, gpuTemp: 86, ramUsed: 9_100_000_000), cfg, t0.AddMinutes(3)));

        // After 5-minute cooldown AND re-arm hysteresis -> fires again!
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 84, gpuTemp: 80, ramUsed: 8_500_000_000), cfg, t0.AddMinutes(6)));
        var a2 = svc.Evaluate(MakeSnapshot(cpuTemp: 91, gpuTemp: 87, ramUsed: 9_500_000_000), cfg, t0.AddMinutes(6).AddSeconds(5));
        Assert.Equal(3, a2.Count);
        Assert.Equal(6, svc.RecentAlerts.Count);
    }

    [Fact]
    public void Evaluate_DailyProxyQuota_FiresOncePerDay_AndDisabledModeEmitsNothing()
    {
        var svc = new AlertMonitorService();
        var cfg = new AppSettings
        {
            EnableAlerts = true,
            DailyProxyQuotaMB = 100
        };

        var day1 = new DateTime(2026, 12, 15, 10, 0, 0);
        var t0 = new DateTime(2026, 12, 15, 2, 0, 0, DateTimeKind.Utc);

        // Below quota
        Assert.Empty(svc.Evaluate(MakeSnapshot(todayProxyBytes: 50L * 1024 * 1024, timestamp: day1), cfg, t0));

        // Cross quota -> fires once
        var first = svc.Evaluate(MakeSnapshot(todayProxyBytes: 105L * 1024 * 1024, timestamp: day1), cfg, t0.AddSeconds(10));
        Assert.Single(first);
        Assert.Equal("proxy_quota", first[0].RuleKey);

        // Same day stays suppressed
        Assert.Empty(svc.Evaluate(MakeSnapshot(todayProxyBytes: 200L * 1024 * 1024, timestamp: day1.AddHours(2)), cfg, t0.AddHours(2)));

        // Next day triggers once again
        var nextDay = svc.Evaluate(MakeSnapshot(todayProxyBytes: 120L * 1024 * 1024, timestamp: day1.AddDays(1)), cfg, t0.AddDays(1));
        Assert.Single(nextDay);

        // Disabled -> emits nothing
        cfg.EnableAlerts = false;
        Assert.Empty(svc.Evaluate(MakeSnapshot(cpuTemp: 99, gpuTemp: 99, ramUsed: 9_900_000_000), cfg, t0.AddDays(2)));
    }
}
