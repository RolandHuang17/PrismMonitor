using System.Runtime.InteropServices;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using PrismMonitor.Core.Models;

namespace PrismMonitor.Telemetry.Hardware;

public sealed class HardwareSensorCollector : IDisposable
{
    private Computer? _computer;
    private readonly object _lock = new();
    private DateTime _lastPollUtc = DateTime.MinValue;
    private HardwareSensorSnapshot _cachedSnapshot = new();
    private bool _initialized;

    private IntPtr _diskPdhQuery = IntPtr.Zero;
    private IntPtr _diskReadCounter = IntPtr.Zero;
    private IntPtr _diskWriteCounter = IntPtr.Zero;
    private bool _diskPdhReady;

    public bool IsElevated { get; } = CheckIsElevated();

    public static bool CheckIsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool CheckPawnIoInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static string GetCpuFriendlyName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Processor";
        }
        catch
        {
            return "Processor";
        }
    }

    public void Start(bool includeGpuInLhm = false)
    {
        lock (_lock)
        {
            if (_initialized) return;
            _initialized = true;
            TryInitDiskPdh();
            try
            {
                _computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = includeGpuInLhm,
                    IsStorageEnabled = true,
                    IsMotherboardEnabled = false,
                    IsMemoryEnabled = false,
                    IsControllerEnabled = false,
                    IsNetworkEnabled = false,
                    IsBatteryEnabled = true
                };
                _computer.Open();
            }
            catch
            {
                _computer = null;
            }
        }
    }

    private void TryInitDiskPdh()
    {
        try
        {
            if (DiskPdhNative.PdhOpenQueryW(null, IntPtr.Zero, out _diskPdhQuery) != 0) return;
            DiskPdhNative.PdhAddEnglishCounterW(_diskPdhQuery, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", IntPtr.Zero, out _diskReadCounter);
            DiskPdhNative.PdhAddEnglishCounterW(_diskPdhQuery, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _diskWriteCounter);
            DiskPdhNative.PdhCollectQueryData(_diskPdhQuery);
            _diskPdhReady = true;
        }
        catch
        {
            _diskPdhReady = false;
        }
    }

    public (double ReadBps, double WriteBps) SampleDiskThroughput()
    {
        if (!_diskPdhReady || _diskPdhQuery == IntPtr.Zero) return (0, 0);
        try
        {
            if (DiskPdhNative.PdhCollectQueryData(_diskPdhQuery) != 0) return (0, 0);
            double r = ReadCounterDouble(_diskReadCounter);
            double w = ReadCounterDouble(_diskWriteCounter);
            return (Math.Max(0, r), Math.Max(0, w));
        }
        catch
        {
            return (0, 0);
        }
    }

    private static double ReadCounterDouble(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        if (DiskPdhNative.PdhGetFormattedCounterValue(counter, DiskPdhNative.PdhFmtDouble, out _, out var val) == 0 &&
            val.CStatus == 0)
        {
            return val.DoubleValue;
        }
        return 0;
    }

    public HardwareSensorSnapshot Collect(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (!_initialized) Start();

            if (!forceRefresh && DateTime.UtcNow - _lastPollUtc < TimeSpan.FromSeconds(2.5) && _lastPollUtc != DateTime.MinValue)
            {
                return _cachedSnapshot;
            }

            _lastPollUtc = DateTime.UtcNow;
            bool pawnIoInstalled = CheckPawnIoInstalled();
            double? cpuTemp = null;
            double? cpuPower = null;
            var diskTemps = new List<DiskTempSummary>();
            var gpuSensors = new Dictionary<string, (double? Temp, double? Load, double? Power)>(StringComparer.OrdinalIgnoreCase);
            var allSensors = new List<SensorItem>();
            double? batChargeW = null, batDischargeW = null, batDesignedWh = null, batFullWh = null, batVolt = null;

            if (_computer != null)
            {
                try
                {
                    foreach (var hw in _computer.Hardware)
                    {
                        UpdateHardwareRecursive(hw);

                        foreach (var sensor in EnumerateSensorsRecursive(hw))
                        {
                            if (!sensor.Value.HasValue) continue;
                            double val = sensor.Value.Value;

                            allSensors.Add(new SensorItem
                            {
                                HardwareName = hw.Name,
                                HardwareType = hw.HardwareType.ToString(),
                                SensorName = sensor.Name,
                                SensorType = sensor.SensorType.ToString(),
                                Value = Math.Round(val, 2),
                                Unit = GetUnit(sensor.SensorType)
                            });

                            if (hw.HardwareType == HardwareType.Cpu)
                            {
                                if (sensor.SensorType == SensorType.Temperature && val > 0 && val < 130)
                                {
                                    if (sensor.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                                        sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                    {
                                        cpuTemp = val;
                                    }
                                    else
                                    {
                                        cpuTemp ??= val;
                                    }
                                }
                                else if (sensor.SensorType == SensorType.Power &&
                                         sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuPower = val;
                                }
                            }
                            else if (hw.HardwareType == HardwareType.Storage)
                            {
                                if (sensor.SensorType == SensorType.Temperature && val > 0 && val < 120)
                                {
                                    if (!diskTemps.Any(d => d.Name.Equals(hw.Name, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        diskTemps.Add(new DiskTempSummary
                                        {
                                            Name = hw.Name,
                                            TempC = val
                                        });
                                    }
                                }
                            }
                            else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                            {
                                gpuSensors.TryGetValue(hw.Name, out var g);
                                if (sensor.SensorType == SensorType.Temperature && sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                                    g.Temp = val;
                                else if (sensor.SensorType == SensorType.Temperature && !g.Temp.HasValue)
                                    g.Temp = val;
                                else if (sensor.SensorType == SensorType.Load && sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                                    g.Load = val;
                                else if (sensor.SensorType == SensorType.Power)
                                    g.Power = val;
                                gpuSensors[hw.Name] = g;
                            }
                            else if (hw.HardwareType == HardwareType.Battery)
                            {
                                if (sensor.SensorType == SensorType.Power)
                                {
                                    if (sensor.Name.Contains("Charge", StringComparison.OrdinalIgnoreCase) &&
                                        !sensor.Name.Contains("Discharge", StringComparison.OrdinalIgnoreCase))
                                        batChargeW = val;
                                    else if (sensor.Name.Contains("Discharge", StringComparison.OrdinalIgnoreCase))
                                        batDischargeW = val;
                                }
                                else if (sensor.SensorType == SensorType.Energy)
                                {
                                    // LHM reports Energy in mWh or Wh depending on unit/version; normalize > 500 as mWh
                                    double wh = val > 500 ? val / 1000.0 : val;
                                    if (sensor.Name.Contains("Designed", StringComparison.OrdinalIgnoreCase))
                                        batDesignedWh = wh;
                                    else if (sensor.Name.Contains("Full", StringComparison.OrdinalIgnoreCase))
                                        batFullWh = wh;
                                }
                                else if (sensor.SensorType == SensorType.Voltage)
                                {
                                    batVolt = val;
                                }
                            }
                        }

                        if (hw.HardwareType == HardwareType.Storage &&
                            !diskTemps.Any(d => d.Name.Equals(hw.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            diskTemps.Add(new DiskTempSummary { Name = hw.Name, TempC = null });
                        }
                    }
                }
                catch
                {
                    // Sensor query failed gracefully
                }
            }

            string statusMsg;
            if (!IsElevated)
                statusMsg = "当前为普通权限：CPU/硬盘温度与 ETW 帧率/直连分进程需以管理员运行";
            else if (!pawnIoInstalled && !cpuTemp.HasValue)
                statusMsg = "未检测到 PawnIO 驱动：请在“硬件与设置”中一键安装 PawnIO 以解锁 Ryzen CPU 温度";
            else
                statusMsg = "硬件传感器正常运行中";

            BatterySensorData? batData = (batChargeW.HasValue || batDischargeW.HasValue || batDesignedWh.HasValue || batFullWh.HasValue || batVolt.HasValue)
                ? new BatterySensorData(batChargeW, batDischargeW, batDesignedWh, batFullWh, batVolt)
                : null;

            _cachedSnapshot = new HardwareSensorSnapshot
            {
                CpuName = GetCpuFriendlyName(),
                CpuTempC = cpuTemp,
                CpuPackagePowerW = cpuPower,
                Disks = diskTemps,
                GpuSensors = gpuSensors,
                BatterySensors = batData,
                AllSensors = allSensors,
                IsElevated = IsElevated,
                IsPawnIoInstalled = pawnIoInstalled,
                StatusMessage = statusMsg
            };

            return _cachedSnapshot;
        }
    }

    private static void UpdateHardwareRecursive(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware)
        {
            UpdateHardwareRecursive(sub);
        }
    }

    private static IEnumerable<ISensor> EnumerateSensorsRecursive(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return s;
        foreach (var sub in hw.SubHardware)
        {
            foreach (var ss in EnumerateSensorsRecursive(sub)) yield return ss;
        }
    }

    private static string GetUnit(SensorType type) => type switch
    {
        SensorType.Temperature => "°C",
        SensorType.Load => "%",
        SensorType.Power => "W",
        SensorType.Clock => "MHz",
        SensorType.Voltage => "V",
        SensorType.Fan => "RPM",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Throughput => "B/s",
        _ => string.Empty
    };

    public void Dispose()
    {
        lock (_lock)
        {
            if (_diskPdhQuery != IntPtr.Zero)
            {
                DiskPdhNative.PdhCloseQuery(_diskPdhQuery);
                _diskPdhQuery = IntPtr.Zero;
            }
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
    }

    private static class DiskPdhNative
    {
        public const uint PdhFmtDouble = 0x00000200;

        [StructLayout(LayoutKind.Explicit)]
        public struct PdhFmtCountervalue
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double DoubleValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        public static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        public static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

        [DllImport("pdh.dll")]
        public static extern uint PdhCollectQueryData(IntPtr hQuery);

        [DllImport("pdh.dll")]
        public static extern uint PdhGetFormattedCounterValue(IntPtr hCounter, uint dwFormat, out uint lpdwType, out PdhFmtCountervalue pValue);

        [DllImport("pdh.dll")]
        public static extern uint PdhCloseQuery(IntPtr hQuery);
    }
}

public sealed class HardwareSensorSnapshot
{
    public string CpuName { get; init; } = string.Empty;
    public double? CpuTempC { get; init; }
    public double? CpuPackagePowerW { get; init; }
    public IReadOnlyList<DiskTempSummary> Disks { get; init; } = Array.Empty<DiskTempSummary>();
    public IReadOnlyDictionary<string, (double? Temp, double? Load, double? Power)> GpuSensors { get; init; }
        = new Dictionary<string, (double?, double?, double?)>();
    public BatterySensorData? BatterySensors { get; init; }
    public IReadOnlyList<SensorItem> AllSensors { get; init; } = Array.Empty<SensorItem>();
    public bool IsElevated { get; init; }
    public bool IsPawnIoInstalled { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
}
