using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PrismMonitor.Core.Models;

namespace PrismMonitor.Telemetry.Processes;

public readonly record struct ProcessGpuSample(
    double GpuPercent,
    long DedicatedBytes,
    long SharedBytes,
    string EngineSummary);

public sealed class GpuProcessCollector : IDisposable
{
    private static readonly Regex GpuEngineRegex = new(
        @"^pid_(\d+)_luid_(0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)_.*_engtype_(.+)$",
        RegexOptions.Compiled);

    private static readonly Regex GpuMemRegex = new(
        @"^pid_(\d+)_luid_(0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)_",
        RegexOptions.Compiled);

    private IntPtr _pdhQuery = IntPtr.Zero;
    private IntPtr _gpuEngineCounter = IntPtr.Zero;
    private IntPtr _gpuDedicatedCounter = IntPtr.Zero;
    private IntPtr _gpuSharedCounter = IntPtr.Zero;
    private bool _pdhInitialized;

    private bool _nvmlAvailable;
    private IntPtr _nvmlDevice = IntPtr.Zero;
    private string _nvmlName = string.Empty;

    public bool IsNvmlAvailable => _nvmlAvailable;

    public GpuProcessCollector()
    {
        TryInitNvml();
        TryInitPdh();
    }

    private void TryInitNvml()
    {
        try
        {
            if (NvmlNative.nvmlInit_v2() == 0 && NvmlNative.nvmlDeviceGetHandleByIndex_v2(0, out _nvmlDevice) == 0)
            {
                var sb = new StringBuilder(128);
                if (NvmlNative.nvmlDeviceGetName(_nvmlDevice, sb, (uint)sb.Capacity) == 0)
                    _nvmlName = sb.ToString();
                _nvmlAvailable = true;
            }
        }
        catch
        {
            _nvmlAvailable = false;
        }
    }

    private void TryInitPdh()
    {
        try
        {
            if (PdhNative.PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) != 0)
                return;

            // Use PdhAddEnglishCounterW so Chinese Windows 11 resolves English counter names reliably
            PdhNative.PdhAddEnglishCounterW(_pdhQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpuEngineCounter);
            PdhNative.PdhAddEnglishCounterW(_pdhQuery, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out _gpuDedicatedCounter);
            PdhNative.PdhAddEnglishCounterW(_pdhQuery, @"\GPU Process Memory(*)\Shared Usage", IntPtr.Zero, out _gpuSharedCounter);
            PdhNative.PdhCollectQueryData(_pdhQuery);
            _pdhInitialized = true;
        }
        catch
        {
            _pdhInitialized = false;
        }
    }

    public (Dictionary<int, ProcessGpuSample> PerProcess, List<GpuSummary> GpuSummaries) Collect()
        => CollectFullWithPdh();

    public GpuSummary? CollectNvmlOnly()
    {
        if (!_nvmlAvailable) return null;

        double? temp = null, power = null, util = null;
        long vramUsed = 0, vramTotal = 0;
        int? clock = null;

        if (NvmlNative.nvmlDeviceGetTemperature(_nvmlDevice, 0, out uint t) == 0)
            temp = t;
        if (NvmlNative.nvmlDeviceGetUtilizationRates(_nvmlDevice, out var u) == 0)
            util = u.Gpu;
        if (NvmlNative.nvmlDeviceGetMemoryInfo(_nvmlDevice, out var mem) == 0)
        {
            vramUsed = (long)mem.Used;
            vramTotal = (long)mem.Total;
        }
        if (NvmlNative.nvmlDeviceGetPowerUsage(_nvmlDevice, out uint mw) == 0)
            power = mw / 1000.0;
        if (NvmlNative.nvmlDeviceGetClockInfo(_nvmlDevice, 0, out uint mhz) == 0)
            clock = (int)mhz;

        return new GpuSummary
        {
            Name = string.IsNullOrWhiteSpace(_nvmlName) ? "NVIDIA GPU" : _nvmlName,
            IsDedicated = true,
            UsagePercent = util ?? 0,
            TempC = temp,
            VramUsedBytes = vramUsed,
            VramTotalBytes = vramTotal,
            PowerW = power,
            ClockMhz = clock
        };
    }

    public (Dictionary<int, ProcessGpuSample> PerProcess, List<GpuSummary> GpuSummaries) CollectFullWithPdh()
    {
        var perPidEngine = new Dictionary<int, Dictionary<string, double>>();
        var perPidDedicated = new Dictionary<int, long>();
        var perPidShared = new Dictionary<int, long>();
        var luidUsage = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        var luidVram = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        if (_pdhInitialized && _pdhQuery != IntPtr.Zero)
        {
            try
            {
                PdhNative.PdhCollectQueryData(_pdhQuery);

                if (_gpuEngineCounter != IntPtr.Zero)
                {
                    foreach (var (instance, val) in ReadFormattedArray(_gpuEngineCounter, PdhNative.PdhFmtDouble))
                    {
                        if (val <= 0.01) continue;
                        var m = GpuEngineRegex.Match(instance);
                        if (!m.Success) continue;
                        int pid = int.Parse(m.Groups[1].Value);
                        string luid = m.Groups[2].Value;
                        string engType = m.Groups[3].Value;

                        if (!perPidEngine.TryGetValue(pid, out var engMap))
                        {
                            engMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                            perPidEngine[pid] = engMap;
                        }
                        engMap[engType] = engMap.TryGetValue(engType, out var cur) ? cur + val : val;

                        if (!luidUsage.TryGetValue(luid, out var lMap))
                        {
                            lMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                            luidUsage[luid] = lMap;
                        }
                        lMap[engType] = lMap.TryGetValue(engType, out var lcur) ? lcur + val : val;
                    }
                }

                if (_gpuDedicatedCounter != IntPtr.Zero)
                {
                    foreach (var (instance, val) in ReadFormattedArray(_gpuDedicatedCounter, PdhNative.PdhFmtLarge))
                    {
                        long bytes = (long)val;
                        if (bytes <= 0) continue;
                        var m = GpuMemRegex.Match(instance);
                        if (!m.Success) continue;
                        int pid = int.Parse(m.Groups[1].Value);
                        string luid = m.Groups[2].Value;
                        perPidDedicated[pid] = perPidDedicated.TryGetValue(pid, out var c) ? c + bytes : bytes;
                        luidVram[luid] = luidVram.TryGetValue(luid, out var lc) ? lc + bytes : bytes;
                    }
                }

                if (_gpuSharedCounter != IntPtr.Zero)
                {
                    foreach (var (instance, val) in ReadFormattedArray(_gpuSharedCounter, PdhNative.PdhFmtLarge))
                    {
                        long bytes = (long)val;
                        if (bytes <= 0) continue;
                        var m = GpuMemRegex.Match(instance);
                        if (!m.Success) continue;
                        int pid = int.Parse(m.Groups[1].Value);
                        perPidShared[pid] = perPidShared.TryGetValue(pid, out var c) ? c + bytes : bytes;
                    }
                }
            }
            catch
            {
                // Ignore transient PDH refresh failures
            }
        }

        var allPids = new HashSet<int>(perPidEngine.Keys);
        allPids.UnionWith(perPidDedicated.Keys);
        allPids.UnionWith(perPidShared.Keys);

        var perProcess = new Dictionary<int, ProcessGpuSample>(allPids.Count);
        foreach (int pid in allPids)
        {
            double maxEng = 0;
            string topEng = string.Empty;
            if (perPidEngine.TryGetValue(pid, out var engMap) && engMap.Count > 0)
            {
                foreach (var kv in engMap)
                {
                    if (kv.Value > maxEng)
                    {
                        maxEng = kv.Value;
                        topEng = kv.Key;
                    }
                }
            }

            perPidDedicated.TryGetValue(pid, out long ded);
            perPidShared.TryGetValue(pid, out long shd);

            perProcess[pid] = new ProcessGpuSample(
                Math.Clamp(maxEng, 0, 100.0),
                ded,
                shd,
                topEng);
        }

        var summaries = new List<GpuSummary>();
        var nvmlSummary = CollectNvmlOnly();
        if (nvmlSummary != null)
        {
            summaries.Add(nvmlSummary);
        }

        // Also capture aggregate PDH load for iGPU / secondary adapter if multiple LUIDs active
        if (luidUsage.Count > 1 || (! _nvmlAvailable && luidUsage.Count > 0))
        {
            var orderedLuids = luidVram.OrderByDescending(k => k.Value).Select(k => k.Key).ToList();
            foreach (var luid in luidUsage.Keys)
            {
                // Skip the top VRAM adapter if NVML already represents the dedicated GPU
                if (_nvmlAvailable && orderedLuids.Count > 0 && luid.Equals(orderedLuids[0], StringComparison.OrdinalIgnoreCase))
                    continue;

                double peak = luidUsage[luid].Values.DefaultIfEmpty(0).Max();
                luidVram.TryGetValue(luid, out long lvram);
                summaries.Add(new GpuSummary
                {
                    Name = "Integrated / Secondary GPU",
                    IsDedicated = false,
                    Luid = luid,
                    UsagePercent = Math.Clamp(peak, 0, 100.0),
                    VramUsedBytes = lvram
                });
                break;
            }
        }

        return (perProcess, summaries);
    }

    private static List<(string Instance, double Value)> ReadFormattedArray(IntPtr counter, uint formatFlag)
    {
        var list = new List<(string, double)>();
        uint bufferSize = 0;
        uint itemCount = 0;

        uint status = PdhNative.PdhGetFormattedCounterArrayW(counter, formatFlag, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status != PdhNative.PdhMoreData || bufferSize == 0)
            return list;

        IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhNative.PdhGetFormattedCounterArrayW(counter, formatFlag, ref bufferSize, ref itemCount, buffer);
            if (status != 0) return list;

            int structSize = Marshal.SizeOf<PdhNative.PdhFmtCountervalueItem>();
            for (int i = 0; i < itemCount; i++)
            {
                IntPtr ptr = IntPtr.Add(buffer, i * structSize);
                var item = Marshal.PtrToStructure<PdhNative.PdhFmtCountervalueItem>(ptr);
                if (item.FmtValue.CStatus != 0 || item.SzName == IntPtr.Zero) continue;
                string name = Marshal.PtrToStringUni(item.SzName) ?? string.Empty;
                double val = formatFlag == PdhNative.PdhFmtLarge
                    ? item.FmtValue.LargeValue
                    : item.FmtValue.DoubleValue;
                list.Add((name, val));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return list;
    }

    public void Dispose()
    {
        if (_pdhQuery != IntPtr.Zero)
        {
            PdhNative.PdhCloseQuery(_pdhQuery);
            _pdhQuery = IntPtr.Zero;
        }
        if (_nvmlAvailable)
        {
            try { NvmlNative.nvmlShutdown(); } catch { }
            _nvmlAvailable = false;
        }
    }

    private static class PdhNative
    {
        public const uint PdhFmtLong = 0x00000100;
        public const uint PdhFmtDouble = 0x00000200;
        public const uint PdhFmtLarge = 0x00000400;
        public const uint PdhMoreData = 0x800007D2;

        [StructLayout(LayoutKind.Explicit)]
        public struct PdhFmtCountervalue
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public int LongValue;
            [FieldOffset(8)] public double DoubleValue;
            [FieldOffset(8)] public long LargeValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PdhFmtCountervalueItem
        {
            public IntPtr SzName;
            public PdhFmtCountervalue FmtValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        public static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        public static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

        [DllImport("pdh.dll")]
        public static extern uint PdhCollectQueryData(IntPtr hQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        public static extern uint PdhGetFormattedCounterArrayW(
            IntPtr hCounter,
            uint dwFormat,
            ref uint lpdwBufferSize,
            ref uint lpdwBufferCount,
            IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        public static extern uint PdhCloseQuery(IntPtr hQuery);
    }

    private static class NvmlNative
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct NvmlUtilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NvmlMemory
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlInit_v2();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlShutdown();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetName(IntPtr device, [MarshalAs(UnmanagedType.LPStr)] StringBuilder name, uint length);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetTemperature(IntPtr device, int sensorType, out uint temp);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMilliwatts);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int nvmlDeviceGetClockInfo(IntPtr device, int clockType, out uint clockMhz);
    }
}
