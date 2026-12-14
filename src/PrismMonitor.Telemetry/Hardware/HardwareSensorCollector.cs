using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace PrismMonitor.Telemetry.Hardware;

public sealed class HardwareSensorCollector : IDisposable
{
    private readonly object _lock = new();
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
            TryInitDiskPdh();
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
        if (!_initialized) Start();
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

    public void Dispose()
    {
        lock (_lock)
        {
            if (_diskPdhQuery != IntPtr.Zero)
            {
                DiskPdhNative.PdhCloseQuery(_diskPdhQuery);
                _diskPdhQuery = IntPtr.Zero;
            }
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
