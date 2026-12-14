using PrismMonitor.Telemetry.Hardware;
using PrismMonitor.Telemetry.Processes;
using Xunit;

namespace PrismMonitor.Tests;

public class PerCoreAndBatteryTests
{
    [Fact]
    public void ComputeCorePercentages_ComputesExactBusyPercentWithIdleIncludedInKernel()
    {
        var prev = new (long Idle, long Kernel, long User)[]
        {
            (1000, 1500, 500),  // total = 2000
            (2000, 2000, 0),
            (1000, 1000, 0)
        };
        var curr = new (long Idle, long Kernel, long User)[]
        {
            (1500, 2500, 1000), // dIdle=500, dKernel=1000, dUser=500 => total=1500, busy=1000 => 66.7%
            (3000, 3000, 0),    // dIdle=1000, dKernel=1000, dUser=0 => total=1000, busy=0 => 0%
            (1000, 1800, 200)   // dIdle=0, dKernel=800, dUser=200 => total=1000, busy=1000 => 100%
        };

        var result = PerCoreCpuCollector.ComputeCorePercentages(prev, curr);

        Assert.Equal(3, result.Length);
        Assert.Equal(66.7, result[0]);
        Assert.Equal(0.0, result[1]);
        Assert.Equal(100.0, result[2]);
    }

    [Fact]
    public void BatteryMerge_ComputesHealthAndSignedPowerRate()
    {
        var charging = BatteryCollector.Merge(
            hasBattery: true,
            chargePercent: 72,
            isPluggedIn: true,
            isCharging: true,
            remainingSeconds: null,
            sensorData: new BatterySensorData(24.56, null, 90.0, 76.5, 16.42));

        Assert.True(charging.HasBattery);
        Assert.Equal(72, charging.ChargePercent);
        Assert.Equal(24.6, charging.PowerRateW);
        Assert.Equal(85.0, charging.HealthPercent);
        Assert.Equal(16.42, charging.VoltageV);

        var discharging = BatteryCollector.Merge(
            hasBattery: true,
            chargePercent: 60,
            isPluggedIn: false,
            isCharging: false,
            remainingSeconds: 7200,
            sensorData: new BatterySensorData(null, 18.34, 90.0, 76.5, 15.1));

        Assert.Equal(-18.3, discharging.PowerRateW);
        Assert.Equal(7200, discharging.RemainingSeconds);
    }

    [Fact]
    public void BatteryMerge_NoBatteryReturnsEmpty()
    {
        var summary = BatteryCollector.Merge(false, 255, true, false, null, null);
        Assert.False(summary.HasBattery);
    }
}
