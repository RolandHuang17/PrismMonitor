using System.Runtime.InteropServices;

namespace PrismMonitor.Telemetry.Processes;

public sealed class PerCoreCpuCollector
{
    private const int SystemProcessorPerformanceInformation = 8;
    private const int StructSize = 48; // 6 x Int64 (IdleTime, KernelTime, UserTime, DpcTime, InterruptTime, InterruptCount/Reserved)

    private (long Idle, long Kernel, long User)[]? _prevCores;
    private readonly int _coreCount = Math.Max(1, Environment.ProcessorCount);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        int systemInformationLength,
        out int returnLength);

    public IReadOnlyList<double> SamplePerCoreCpuPercent()
    {
        int bufSize = _coreCount * StructSize;
        IntPtr buffer = Marshal.AllocHGlobal(bufSize);
        try
        {
            int status = NtQuerySystemInformation(SystemProcessorPerformanceInformation, buffer, bufSize, out int retLen);
            if (status != 0 || retLen < StructSize)
                return Array.Empty<double>();

            int count = Math.Min(_coreCount, retLen / StructSize);
            var curr = new (long Idle, long Kernel, long User)[count];
            for (int i = 0; i < count; i++)
            {
                IntPtr entry = IntPtr.Add(buffer, i * StructSize);
                long idle = Marshal.ReadInt64(entry, 0);
                long kernel = Marshal.ReadInt64(entry, 8);
                long user = Marshal.ReadInt64(entry, 16);
                curr[i] = (idle, kernel, user);
            }

            if (_prevCores == null || _prevCores.Length != count)
            {
                _prevCores = curr;
                return new double[count];
            }

            var result = ComputeCorePercentages(_prevCores, curr);
            _prevCores = curr;
            return result;
        }
        catch
        {
            return Array.Empty<double>();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static double[] ComputeCorePercentages(
        ReadOnlySpan<(long Idle, long Kernel, long User)> prev,
        ReadOnlySpan<(long Idle, long Kernel, long User)> curr)
    {
        int count = Math.Min(prev.Length, curr.Length);
        var result = new double[count];
        for (int i = 0; i < count; i++)
        {
            long dIdle = Math.Max(0, curr[i].Idle - prev[i].Idle);
            long dKernel = Math.Max(0, curr[i].Kernel - prev[i].Kernel);
            long dUser = Math.Max(0, curr[i].User - prev[i].User);

            long total = dKernel + dUser;
            if (total <= 0)
            {
                result[i] = 0;
                continue;
            }

            double busy = total > dIdle ? total - dIdle : 0;
            result[i] = Math.Round(Math.Clamp((busy / total) * 100.0, 0, 100.0), 1);
        }
        return result;
    }
}
