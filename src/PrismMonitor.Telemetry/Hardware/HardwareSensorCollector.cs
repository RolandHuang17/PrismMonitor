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

    public void Start()
    {
        lock (_lock)
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                _computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsStorageEnabled = true,
                    IsMotherboardEnabled = false,
                    IsMemoryEnabled = false,
                    IsControllerEnabled = false,
                    IsNetworkEnabled = false
                };
                _computer.Open();
            }
            catch
            {
                _computer = null;
            }
        }
    }

    public HardwareSensorSnapshot Collect(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (!_initialized) Start();

            if (!forceRefresh && DateTime.UtcNow - _lastPollUtc < TimeSpan.FromSeconds(1.8) && _lastPollUtc != DateTime.MinValue)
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

            _cachedSnapshot = new HardwareSensorSnapshot
            {
                CpuName = GetCpuFriendlyName(),
                CpuTempC = cpuTemp,
                CpuPackagePowerW = cpuPower,
                Disks = diskTemps,
                GpuSensors = gpuSensors,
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
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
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
    public IReadOnlyList<SensorItem> AllSensors { get; init; } = Array.Empty<SensorItem>();
    public bool IsElevated { get; init; }
    public bool IsPawnIoInstalled { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
}
