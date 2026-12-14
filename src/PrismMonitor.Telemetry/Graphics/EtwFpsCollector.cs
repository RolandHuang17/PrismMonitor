using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using PrismMonitor.Core.Models;

namespace PrismMonitor.Telemetry.Graphics;

public sealed class EtwFpsCollector : IDisposable
{
    private readonly string _sessionName;
    private static readonly Guid DxgiProviderGuid = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid D3d9ProviderGuid = new("783aca0a-790e-4d7f-8451-aa850511c6b9");

    private readonly FpsWindowCalculator _calculator = new(2.0);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TraceEventSession? _session;
    private Thread? _thread;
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
        if (_thread != null) return;

        try
        {
            try
            {
                using var existing = TraceEventSession.GetActiveSession(_sessionName);
                existing?.Stop(true);
            }
            catch
            {
                // Ignore
            }

            _session = new TraceEventSession(_sessionName);
            _session.EnableProvider(DxgiProviderGuid, TraceEventLevel.Informational);
            _session.EnableProvider(D3d9ProviderGuid, TraceEventLevel.Informational);

            _session.Source.Dynamic.All += data =>
            {
                // DXGI Present_Start = 42, D3D9 Present_Start = 1
                if ((data.ProviderGuid == DxgiProviderGuid && (int)data.ID == 42) ||
                    (data.ProviderGuid == D3d9ProviderGuid && (int)data.ID == 1))
                {
                    if (data.ProcessID > 0)
                    {
                        _calculator.RecordFrame(data.ProcessID, _clock.Elapsed.TotalSeconds);
                    }
                }
            };

            IsAvailable = true;
            _thread = new Thread(() =>
            {
                try
                {
                    _session.Source.Process();
                }
                catch
                {
                    if (!_disposed) IsAvailable = false;
                }
            })
            {
                IsBackground = true,
                Name = "PrismMonitor.EtwFps"
            };
            _thread.Start();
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
        try { _session?.Stop(true); } catch { }
        try { _session?.Dispose(); } catch { }
        _session = null;
    }

    public void Dispose()
    {
        _disposed = true;
        CleanupSession();
    }
}
