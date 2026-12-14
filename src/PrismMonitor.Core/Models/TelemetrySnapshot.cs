namespace PrismMonitor.Core.Models;

public sealed class NetworkSummary
{
    public double TotalUpBps { get; init; }
    public double TotalDownBps { get; init; }
    public double DirectUpBps { get; init; }
    public double DirectDownBps { get; init; }
    public double ProxyUpBps { get; init; }
    public double ProxyDownBps { get; init; }

    public long SessionDirectUpBytes { get; init; }
    public long SessionDirectDownBytes { get; init; }
    public long SessionProxyUpBytes { get; init; }
    public long SessionProxyDownBytes { get; init; }

    public long TodayDirectBytes { get; init; }
    public long TodayProxyBytes { get; init; }

    public bool MihomoConnected { get; init; }
    public string MihomoVersion { get; init; } = string.Empty;
    public bool IsTunModeActive { get; init; }
    public bool EtwNetworkAvailable { get; init; }
    public string ActiveAdapterName { get; init; } = string.Empty;

    public int? DirectPingMs { get; init; }
    public int? ProxyPingMs { get; init; }
    public string ProxyPingNode { get; init; } = string.Empty;
}

public sealed class GpuSummary
{
    public string Name { get; init; } = string.Empty;
    public bool IsDedicated { get; init; }
    public string Luid { get; init; } = string.Empty;
    public double UsagePercent { get; init; }
    public double? TempC { get; init; }
    public long VramUsedBytes { get; init; }
    public long VramTotalBytes { get; init; }
    public double? PowerW { get; init; }
    public int? ClockMhz { get; init; }
}

public sealed class DiskTempSummary
{
    public string Name { get; init; } = string.Empty;
    public double? TempC { get; init; }
    public double ReadBps { get; init; }
    public double WriteBps { get; init; }
}

public sealed class SensorItem
{
    public string HardwareName { get; init; } = string.Empty;
    public string HardwareType { get; init; } = string.Empty;
    public string SensorName { get; init; } = string.Empty;
    public string SensorType { get; init; } = string.Empty;
    public double Value { get; init; }
    public string Unit { get; init; } = string.Empty;
}

public sealed class BatterySummary
{
    public bool HasBattery { get; init; }
    public int ChargePercent { get; init; }
    public bool IsPluggedIn { get; init; }
    public bool IsCharging { get; init; }
    public int? RemainingSeconds { get; init; }
    public double? PowerRateW { get; init; }
    public double? DesignedCapacityWh { get; init; }
    public double? FullChargedCapacityWh { get; init; }
    public double? HealthPercent { get; init; }
    public double? VoltageV { get; init; }
}

public sealed class HardwareSummary
{
    public string CpuName { get; init; } = string.Empty;
    public double CpuUsagePercent { get; init; }
    public double? CpuTempC { get; init; }
    public double? CpuPackagePowerW { get; init; }
    public IReadOnlyList<double> PerCoreCpuPercent { get; init; } = Array.Empty<double>();

    public long RamUsedBytes { get; init; }
    public long RamTotalBytes { get; init; }
    public double RamUsagePercent => RamTotalBytes > 0 ? RamUsedBytes * 100.0 / RamTotalBytes : 0;

    public IReadOnlyList<GpuSummary> Gpus { get; init; } = Array.Empty<GpuSummary>();
    public IReadOnlyList<DiskTempSummary> Disks { get; init; } = Array.Empty<DiskTempSummary>();
    public double TotalDiskReadBps { get; init; }
    public double TotalDiskWriteBps { get; init; }
    public BatterySummary Battery { get; init; } = new();
    public IReadOnlyList<SensorItem> AllSensors { get; init; } = Array.Empty<SensorItem>();

    public bool IsElevated { get; init; }
    public bool IsPawnIoInstalled { get; init; }
    public string SensorStatusMessage { get; init; } = string.Empty;
}

public sealed class FpsSummary
{
    public double CurrentFps { get; init; }
    public double OnePercentLowFps { get; init; }
    public double ZeroPointOnePercentLowFps { get; init; }
    public double FrameTimeMs { get; init; }
    public string ForegroundProcessName { get; init; } = string.Empty;
    public int ForegroundPid { get; init; }
    public bool IsActive { get; init; }
    public bool IsEtwAvailable { get; init; }
}

public sealed class TelemetryHistory
{
    public IReadOnlyList<double> DirectDownSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> ProxyDownSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> CpuSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> GpuSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> CpuTempSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> GpuTempSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> FpsSeries { get; init; } = Array.Empty<double>();
    public IReadOnlyList<double> FrameTimeSeries { get; init; } = Array.Empty<double>();
}

public sealed class TelemetrySnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public NetworkSummary Network { get; init; } = new();
    public HardwareSummary Hardware { get; init; } = new();
    public FpsSummary Fps { get; init; } = new();
    public TelemetryHistory History { get; init; } = new();
    public IReadOnlyList<ProcessTelemetry> Processes { get; init; } = Array.Empty<ProcessTelemetry>();
    public IReadOnlyList<ProxyConnectionRecord> ActiveProxyConnections { get; init; } = Array.Empty<ProxyConnectionRecord>();
}
