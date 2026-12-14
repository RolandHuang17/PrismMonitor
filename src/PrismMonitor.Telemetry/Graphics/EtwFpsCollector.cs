using System.Diagnostics;
using System.Runtime.InteropServices;
using PrismMonitor.Core.Models;
using PrismMonitor.Telemetry.Native;

namespace PrismMonitor.Telemetry.Graphics;

public sealed class EtwFpsCollector : IDisposable
{
    private readonly string _sessionName;
    private static readonly Guid DxgiProviderGuid = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid D3d9ProviderGuid = new("783aca0a-790e-4d7f-8451-aa850511c6b9");

    private readonly FpsWindowCalculator _calculator = new(2.0);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private NativeEtwSession? _session;
    private volatile bool _disposed;

    public EtwFpsCollector(string sessionNameSuffix = "")
    {
        _sessionName = "PrismMonitor-Fps-ETW" + sessionNameSuffix;
    }

    public bool IsAvailable { get; private set; }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    public void Start()
    {
        if (_session != null) return;

        try
        {
            _session = NativeEtwSession.StartProviderSession(
                _sessionName,
                new[] { DxgiProviderGuid, D3d9ProviderGuid },
                OnEtwEvent,
                "PrismMonitor.EtwFps");
            IsAvailable = true;
        }
        catch (UnauthorizedAccessException)
        {
            IsAvailable = false;
            CleanupSession();
        }
        catch
        {
            IsAvailable = false;
            CleanupSession();
        }
    }

    private void OnEtwEvent(in NativeEtwEvent ev)
    {
        if (_disposed) return;
        // DXGI Present_Start = 42, D3D9 Present_Start = 1
        if ((ev.ProviderId == DxgiProviderGuid && ev.EventId == 42) ||
            (ev.ProviderId == D3d9ProviderGuid && ev.EventId == 1))
        {
            if (ev.ProcessId > 0)
            {
                _calculator.RecordFrame(ev.ProcessId, _clock.Elapsed.TotalSeconds);
            }
        }
    }

    public FpsSummary Sample(Func<int, (string Name, string Path)> pidResolver)
    {
        int fgPid = 0;
        var hwnd = GetForegroundWindow();
        if (hwnd != IntPtr.Zero)
        {
            GetWindowThreadProcessId(hwnd, out fgPid);
        }

        var fgName = fgPid > 0 ? pidResolver(fgPid).Name : string.Empty;

        if (!IsAvailable)
        {
            return new FpsSummary
            {
                ForegroundPid = fgPid,
                ForegroundProcessName = fgName,
                IsActive = false,
                IsEtwAvailable = false
            };
        }

        var (activePid, metrics) = _calculator.ComputeForForegroundApp(
            fgPid,
            fgName,
            pid => pidResolver(pid).Name,
            _clock.Elapsed.TotalSeconds);
        string procName = activePid > 0 ? pidResolver(activePid).Name : fgName;

        return new FpsSummary
        {
            CurrentFps = metrics.CurrentFps,
            OnePercentLowFps = metrics.OnePercentLowFps,
            ZeroPointOnePercentLowFps = metrics.ZeroPointOnePercentLowFps,
            FrameTimeMs = metrics.FrameTimeMs,
            ForegroundPid = activePid,
            ForegroundProcessName = procName,
            IsActive = metrics.IsActive,
            IsEtwAvailable = true
        };
    }

    private void CleanupSession()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    public void Dispose()
    {
        _disposed = true;
        CleanupSession();
    }
}
