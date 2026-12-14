using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PrismMonitor.Telemetry.Processes;

public readonly record struct ProcessResourceSample(
    int Pid,
    string Name,
    string ExecutablePath,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateBytes,
    double DiskReadBps,
    double DiskWriteBps);

public sealed class ProcessResourceCollector
{
    private readonly Dictionary<int, (TimeSpan CpuTime, DateTime Timestamp)> _prevCpu = new();
    private readonly Dictionary<int, (ulong ReadBytes, ulong WriteBytes, DateTime Timestamp)> _prevIo = new();
    private readonly Dictionary<int, (string Name, string Path)> _pathCache = new();
    private readonly int _logicalCores = Math.Max(1, Environment.ProcessorCount);
    private ulong _prevSysIdle;
    private ulong _prevSysKernel;
    private ulong _prevSysUser;
    private bool _hasSysCpuBaseline;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint DwLowDateTime;
        public uint DwHighDateTime;
        public ulong ToUInt64() => ((ulong)DwHighDateTime << 32) | DwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime lpIdleTime, out FileTime lpKernelTime, out FileTime lpUserTime);

    public double SampleSystemCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasSysCpuBaseline)
        {
            _prevSysIdle = idle;
            _prevSysKernel = kernel;
            _prevSysUser = user;
            _hasSysCpuBaseline = true;
            return 0;
        }

        ulong dIdle = idle - _prevSysIdle;
        ulong dKernel = kernel - _prevSysKernel;
        ulong dUser = user - _prevSysUser;

        _prevSysIdle = idle;
        _prevSysKernel = kernel;
        _prevSysUser = user;

        ulong total = dKernel + dUser;
        if (total == 0) return 0;

        double busy = (double)(total > dIdle ? total - dIdle : 0);
        return Math.Clamp((busy / total) * 100.0, 0, 100.0);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IoCounters lpIoCounters);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    private const uint ProcessQueryLimitedInformation = 0x1000;

    public (long UsedRamBytes, long TotalRamBytes) GetSystemMemory()
    {
        var ms = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref ms))
        {
            long total = (long)ms.ullTotalPhys;
            long avail = (long)ms.ullAvailPhys;
            return (Math.Max(0, total - avail), total);
        }
        return (0, 0);
    }

    public (List<ProcessResourceSample> Samples, double TotalCpuPercent) SampleAll()
    {
        var now = DateTime.UtcNow;
        var procs = Process.GetProcesses();
        var samples = new List<ProcessResourceSample>(procs.Length);
        var alivePids = new HashSet<int>(procs.Length);
        double totalCpu = 0;

        foreach (var proc in procs)
        {
            try
            {
                int pid = proc.Id;
                if (pid <= 0) continue; // Skip System Idle (0)
                alivePids.Add(pid);

                string name = proc.ProcessName;
                long ws = proc.WorkingSet64;
                long priv = proc.PrivateMemorySize64;

                double cpuPct = 0;
                try
                {
                    var totalCpuTime = proc.TotalProcessorTime;
                    if (_prevCpu.TryGetValue(pid, out var prev))
                    {
                        double elapsedMs = (now - prev.Timestamp).TotalMilliseconds;
                        if (elapsedMs > 50)
                        {
                            double cpuDeltaMs = (totalCpuTime - prev.CpuTime).TotalMilliseconds;
                            cpuPct = Math.Clamp((cpuDeltaMs / (elapsedMs * _logicalCores)) * 100.0, 0, 100.0);
                        }
                    }
                    _prevCpu[pid] = (totalCpuTime, now);
                }
                catch
                {
                    // Protected process (e.g. System / Registry) may throw on TotalProcessorTime when non-admin
                }

                totalCpu += cpuPct;

                if (!_pathCache.TryGetValue(pid, out var cached))
                {
                    string exePath = TryGetExecutablePath(pid, proc);
                    cached = (name, exePath);
                    _pathCache[pid] = cached;
                }

                var (diskReadBps, diskWriteBps) = SampleProcessIo(pid, now);

                samples.Add(new ProcessResourceSample(pid, cached.Name, cached.Path, cpuPct, ws, priv, diskReadBps, diskWriteBps));
            }
            catch
            {
                // Process exited mid-enumeration
            }
            finally
            {
                proc.Dispose();
            }
        }

        // Cleanup exited PIDs
        foreach (var pid in _prevCpu.Keys.Where(p => !alivePids.Contains(p)).ToArray())
            _prevCpu.Remove(pid);
        foreach (var pid in _prevIo.Keys.Where(p => !alivePids.Contains(p)).ToArray())
            _prevIo.Remove(pid);
        foreach (var pid in _pathCache.Keys.Where(p => !alivePids.Contains(p)).ToArray())
            _pathCache.Remove(pid);

        return (samples, Math.Clamp(totalCpu, 0, 100.0));
    }

    public (string Name, string Path) ResolvePid(int pid)
    {
        if (pid <= 0) return (string.Empty, string.Empty);
        if (_pathCache.TryGetValue(pid, out var cached)) return cached;

        if (_pathCache.Count >= 512)
        {
            _pathCache.Clear();
        }

        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(512);
                int len = sb.Capacity;
                if (QueryFullProcessImageNameW(handle, 0, sb, ref len) && len > 0)
                {
                    string exePath = sb.ToString(0, len);
                    string procName = Path.GetFileNameWithoutExtension(exePath);
                    var entry = (string.IsNullOrEmpty(procName) ? $"PID {pid}" : procName, exePath);
                    _pathCache[pid] = entry;
                    return entry;
                }
            }
            catch
            {
                // Fall through to managed lookup
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            var path = TryGetExecutablePath(pid, proc);
            var entry = (proc.ProcessName, path);
            _pathCache[pid] = entry;
            return entry;
        }
        catch
        {
            return ($"PID {pid}", string.Empty);
        }
    }

    private (double ReadBps, double WriteBps) SampleProcessIo(int pid, DateTime now)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return (0, 0);

        try
        {
            if (!GetProcessIoCounters(handle, out var io)) return (0, 0);

            double readBps = 0;
            double writeBps = 0;
            if (_prevIo.TryGetValue(pid, out var prev))
            {
                double dt = (now - prev.Timestamp).TotalSeconds;
                if (dt > 0.1)
                {
                    if (io.ReadTransferCount >= prev.ReadBytes)
                        readBps = (io.ReadTransferCount - prev.ReadBytes) / dt;
                    if (io.WriteTransferCount >= prev.WriteBytes)
                        writeBps = (io.WriteTransferCount - prev.WriteBytes) / dt;
                }
            }
            _prevIo[pid] = (io.ReadTransferCount, io.WriteTransferCount, now);
            return (readBps, writeBps);
        }
        catch
        {
            return (0, 0);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string TryGetExecutablePath(int pid, Process proc)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                if (QueryFullProcessImageNameW(handle, 0, sb, ref len))
                    return sb.ToString(0, len);
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        try
        {
            return proc.MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
