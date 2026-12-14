using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PrismMonitor.Telemetry.Processes;

public readonly record struct MemoryCleanResult(
    int TrimmedCount,
    long BeforeUsedBytes,
    long AfterUsedBytes,
    long FreedBytes);

public sealed class MemoryCleanerService
{
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system",
        "registry",
        "idle",
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "winlogon",
        "dwm",
        "audiodg",
        "fontdrvhost",
        "memory compression",
        "secure system",
        "prismmonitor.app"
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    public static bool IsSafeToTrim(int pid, string? processName, int currentPid, int foregroundPid)
    {
        if (pid <= 4) return false;
        if (pid == currentPid || (foregroundPid > 0 && pid == foregroundPid)) return false;

        var norm = (processName ?? string.Empty).Trim();
        if (norm.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            norm = norm[..^4];

        return !string.IsNullOrEmpty(norm) && !ProtectedProcessNames.Contains(norm);
    }

    public Task<MemoryCleanResult> CleanBackgroundMemoryAsync(Func<(long UsedBytes, long TotalBytes)> memorySampler)
    {
        return Task.Run(() =>
        {
            long before = memorySampler().UsedBytes;
            int currentPid = Environment.ProcessId;
            int fgPid = 0;
            var fgHwnd = GetForegroundWindow();
            if (fgHwnd != IntPtr.Zero)
                GetWindowThreadProcessId(fgHwnd, out fgPid);

            int trimmed = 0;
            var procs = Process.GetProcesses();
            foreach (var p in procs)
            {
                try
                {
                    int pid = p.Id;
                    string name = p.ProcessName;
                    if (!IsSafeToTrim(pid, name, currentPid, fgPid)) continue;

                    IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryLimitedInformation, false, pid);
                    if (handle == IntPtr.Zero) continue;
                    try
                    {
                        if (EmptyWorkingSet(handle))
                            trimmed++;
                    }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
                catch
                {
                    // Access denied or exited
                }
                finally
                {
                    p.Dispose();
                }
            }

            long after = memorySampler().UsedBytes;
            long freed = Math.Max(0, before - after);
            return new MemoryCleanResult(trimmed, before, after, freed);
        });
    }
}
