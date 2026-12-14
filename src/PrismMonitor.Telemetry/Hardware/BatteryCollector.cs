using System.Runtime.InteropServices;
using PrismMonitor.Core.Models;
using PrismMonitor.Telemetry.Processes;

namespace PrismMonitor.Telemetry.Hardware;

public readonly record struct BatterySensorData(
    double? ChargeRateW,
    double? DischargeRateW,
    double? DesignedCapacityWh,
    double? FullChargedCapacityWh,
    double? VoltageV);

public sealed class BatteryCollector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

    public BatterySummary Collect(BatterySensorData? sensorData)
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return new BatterySummary { HasBattery = false };
        }

        bool hasBattery = status.BatteryFlag != 128 && status.BatteryFlag != 255;
        if (!hasBattery)
        {
            return new BatterySummary { HasBattery = false };
        }

        bool pluggedIn = status.ACLineStatus == 1;
        bool isCharging = (status.BatteryFlag & 8) != 0;
        int chargePct = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : 0;
        int? remainingSec = status.BatteryLifeTime >= 0 ? status.BatteryLifeTime : null;

        return Merge(hasBattery, chargePct, pluggedIn, isCharging, remainingSec, sensorData);
    }

    public static BatterySummary Merge(
        bool hasBattery,
        int chargePercent,
        bool isPluggedIn,
        bool isCharging,
        int? remainingSeconds,
        BatterySensorData? sensorData)
    {
        if (!hasBattery)
            return new BatterySummary { HasBattery = false };

        double? powerRateW = null;
        double? designedWh = null;
        double? fullWh = null;
        double? healthPct = null;
        double? voltageV = null;

        if (sensorData.HasValue)
        {
            var s = sensorData.Value;
            if (s.ChargeRateW.HasValue && s.ChargeRateW.Value > 0.05)
                powerRateW = Math.Round(s.ChargeRateW.Value, 1);
            else if (s.DischargeRateW.HasValue && s.DischargeRateW.Value > 0.05)
                powerRateW = -Math.Round(s.DischargeRateW.Value, 1);

            designedWh = s.DesignedCapacityWh;
            fullWh = s.FullChargedCapacityWh;
            if (designedWh.HasValue && designedWh.Value > 1 && fullWh.HasValue && fullWh.Value > 0)
            {
                healthPct = Math.Round(Math.Clamp(fullWh.Value * 100.0 / designedWh.Value, 0, 100.0), 1);
            }
            voltageV = s.VoltageV;
        }

        return new BatterySummary
        {
            HasBattery = true,
            ChargePercent = Math.Clamp(chargePercent, 0, 100),
            IsPluggedIn = isPluggedIn,
            IsCharging = isCharging,
            RemainingSeconds = remainingSeconds,
            PowerRateW = powerRateW,
            DesignedCapacityWh = designedWh.HasValue ? Math.Round(designedWh.Value, 1) : null,
            FullChargedCapacityWh = fullWh.HasValue ? Math.Round(fullWh.Value, 1) : null,
            HealthPercent = healthPct,
            VoltageV = voltageV.HasValue ? Math.Round(voltageV.Value, 2) : null
        };
    }
}
