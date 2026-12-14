using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PrismMonitor.App.Services;
using PrismMonitor.App.Views;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using PrismMonitor.Core.Utils;
using PrismMonitor.Telemetry;
using PrismMonitor.Telemetry.Processes;
using Application = System.Windows.Application;

namespace PrismMonitor.App;

public partial class App : Application
{
    static App()
    {
        // Must be set before PresentationCore initializes MediaContext during Application construction
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    private const string ControlPipeName = "PrismMonitor_Control";
    private const int HotkeyIdGameHud = 0x504D;
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint VkF12 = 0x7B;

    private Mutex? _singleInstanceMutex;
    private SettingsStore _settingsStore = null!;
    private AppSettings _settings = null!;
    private TelemetryHub _hub = null!;
    private readonly AlertMonitorService _alertMonitor = new();

    private FloatingPillWindow? _pillWindow;
    private TaskbarWidgetWindow? _taskbarWindow;
    private TaskbarEmbedder? _taskbarEmbedder;
    private DashboardFlyoutWindow? _dashboardWindow;
    private GameHudWindow? _gameHudWindow;
    private TrayMenuWindow? _trayMenuWindow;
    private NativeTrayIconService? _trayIcon;
    private HwndSource? _hotkeySource;
    private CancellationTokenSource? _ipcCts;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Force WPF software rendering (WARP) to eliminate ~150MB GPU driver module bloat (nvgpucomp64/nvd3dumx/D3DCompiler)
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                LogCrash("UnhandledException", ex);
        };

        if (e.Args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase)))
        {
            await SendIpcCommandAsync("QUIT");
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            int code = await RunSelfTestAsync();
            Shutdown(code);
            return;
        }

        int previewIdx = Array.FindIndex(e.Args, a => a.Equals("--preview", StringComparison.OrdinalIgnoreCase));
        if (previewIdx >= 0 && previewIdx + 1 < e.Args.Length)
        {
            int code = RenderPreviewScreenshots(e.Args[previewIdx + 1]);
            Shutdown(code);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "Local\\PrismMonitor_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            await SendIpcCommandAsync("SHOW");
            Shutdown(0);
            return;
        }

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        ApplyThemeDictionary(_settings.Theme);

        _hub = new TelemetryHub();
        _hub.UpdateSettings(_settings);

        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

        SetupTrayIcon();
        SetupGlobalHotkey();
        StartIpcServer();

        _hub.SnapshotUpdated += OnSnapshotUpdated;
        _hub.Start();

        ApplyDisplaySettings();
        ScheduleWorkingSetTrim(4500);
    }

    private DashboardFlyoutWindow EnsureDashboardWindow()
    {
        if (_dashboardWindow != null) return _dashboardWindow;
        _dashboardWindow = new DashboardFlyoutWindow(
            _settings,
            _hub.Ledger,
            _alertMonitor,
            () => _hub.GetAvailableNetworkAdapters(),
            id => _hub.CloseProxyConnectionAsync(id),
            ids => _hub.CloseProxyConnectionsAsync(ids),
            () => _hub.TriggerLatencyProbeAsync(),
            () => _hub.CleanBackgroundMemoryAsync(),
            ToggleGameHudDrag,
            SetTheme,
            SaveSettings,
            ApplyDisplaySettings,
            ToggleTheme,
            OnDashboardVisibilityChanged);
        return _dashboardWindow;
    }

    private FloatingPillWindow EnsurePillWindow()
    {
        return _pillWindow ??= new FloatingPillWindow(_settings, OpenDashboardFromPill, SaveSettings, ToggleTheme, QuitApp);
    }

    private TaskbarWidgetWindow EnsureTaskbarWindow()
    {
        if (_taskbarWindow == null)
        {
            _taskbarWindow = new TaskbarWidgetWindow(_settings, OpenDashboardFromTaskbar, SaveSettings, ApplyDisplaySettings, QuitApp);
            _taskbarEmbedder = new TaskbarEmbedder(_taskbarWindow, () => _taskbarWindow.DesiredWidthDip);
        }
        return _taskbarWindow;
    }

    private GameHudWindow EnsureGameHudWindow()
    {
        return _gameHudWindow ??= new GameHudWindow(_settings, SaveSettings);
    }

    private TrayMenuWindow EnsureTrayMenuWindow()
    {
        return _trayMenuWindow ??= new TrayMenuWindow(
            _settings,
            OpenDashboardFromPill,
            SaveSettings,
            ApplyDisplaySettings,
            ToggleTheme,
            TriggerMemoryCleanFromTray,
            QuitApp);
    }

    private void OnDashboardVisibilityChanged(bool isVisible)
    {
        _hub.HighFrequencyDetailMode = isVisible;
        if (isVisible)
        {
            _ = _hub.SampleOnceAsync();
        }
        else
        {
            ScheduleWorkingSetTrim(1200);
        }
    }

    private static void ScheduleWorkingSetTrim(int delayMs)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
                // Ignore
            }
        });
    }

    private void SetupGlobalHotkey()
    {
        try
        {
            var parameters = new HwndSourceParameters("PrismMonitorHotkeySink")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hotkeySource = new HwndSource(parameters);
            _hotkeySource.AddHook(HotkeyWndProc);
            RegisterHotKey(_hotkeySource.Handle, HotkeyIdGameHud, ModAlt, VkF12);
        }
        catch
        {
            // Ignore hotkey registration failures
        }
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyIdGameHud)
        {
            _settings.ShowGameHud = !_settings.ShowGameHud;
            SaveSettings();
            ApplyDisplaySettings();
            if (_dashboardWindow?.IsVisible == true)
                _dashboardWindow.SyncSettingsUi();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void StartIpcServer()
    {
        _ipcCts = new CancellationTokenSource();
        var ct = _ipcCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = CreateControlPipeServer();
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server);
                    var cmd = (await reader.ReadLineAsync(ct).ConfigureAwait(false))?.Trim();
                    if (string.Equals(cmd, "SHOW", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = Dispatcher.BeginInvoke(OpenDashboardFromPill);
                    }
                    else if (string.Equals(cmd, "QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = Dispatcher.BeginInvoke(QuitApp);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
            }
        }, ct);
    }

    private static NamedPipeServerStream CreateControlPipeServer()
    {
        try
        {
            var ps = new PipeSecurity();
            var authSid = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
            ps.AddAccessRule(new PipeAccessRule(authSid, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            var server = NamedPipeServerStreamAcl.Create(
                ControlPipeName,
                PipeDirection.In,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                0,
                0,
                ps);
            WindowInteropEx.LowerPipeIntegrityToMedium(server.SafePipeHandle);
            return server;
        }
        catch
        {
            return new NamedPipeServerStream(ControlPipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }
    }

    private static async Task SendIpcCommandAsync(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", ControlPipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            await client.ConnectAsync(800).ConfigureAwait(false);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            await writer.WriteLineAsync(command).ConfigureAwait(false);
        }
        catch
        {
            // Ignore if server unavailable
        }
    }

    private async Task<int> RunSelfTestAsync()
    {
        string tempLedger = Path.Combine(Path.GetTempPath(), $"prism_selftest_ledger_{Guid.NewGuid():N}.json");
        try
        {
            using var hub = new TelemetryHub("-SelfTest", tempLedger) { HighFrequencyDetailMode = true };
            hub.Start();
            await Task.Delay(3200);
            var snap = await hub.SampleOnceAsync();

            var report = new
            {
                version = AppVersionInfo.Version,
                timestamp = snap.Timestamp,
                elevated = snap.Hardware.IsElevated,
                network = new
                {
                    mihomoConnected = snap.Network.MihomoConnected,
                    mihomoVersion = snap.Network.MihomoVersion,
                    tunMode = snap.Network.IsTunModeActive,
                    etwNetAvailable = snap.Network.EtwNetworkAvailable,
                    activeAdapter = snap.Network.ActiveAdapterName,
                    directDownBps = Math.Round(snap.Network.DirectDownBps, 1),
                    directUpBps = Math.Round(snap.Network.DirectUpBps, 1),
                    proxyDownBps = Math.Round(snap.Network.ProxyDownBps, 1),
                    proxyUpBps = Math.Round(snap.Network.ProxyUpBps, 1),
                    sessionDirectDownBytes = snap.Network.SessionDirectDownBytes,
                    sessionDirectUpBytes = snap.Network.SessionDirectUpBytes,
                    sessionProxyDownBytes = snap.Network.SessionProxyDownBytes,
                    sessionProxyUpBytes = snap.Network.SessionProxyUpBytes,
                    todayDirectBytes = snap.Network.TodayDirectBytes,
                    todayProxyBytes = snap.Network.TodayProxyBytes,
                    directPingMs = snap.Network.DirectPingMs,
                    proxyPingMs = snap.Network.ProxyPingMs,
                    proxyPingNode = snap.Network.ProxyPingNode,
                    todayNodeBreakdown = hub.Ledger.GetNodeBreakdown(DateTime.Now, 1),
                    activeProxyConnectionCount = snap.ActiveProxyConnections.Count
                },
                hardware = new
                {
                    cpuName = snap.Hardware.CpuName,
                    cpuUsagePercent = snap.Hardware.CpuUsagePercent,
                    perCoreCount = snap.Hardware.PerCoreCpuPercent.Count,
                    ramUsedMB = Math.Round(snap.Hardware.RamUsedBytes / (1024.0 * 1024.0), 1),
                    ramTotalMB = Math.Round(snap.Hardware.RamTotalBytes / (1024.0 * 1024.0), 1),
                    diskReadBps = Math.Round(snap.Hardware.TotalDiskReadBps, 1),
                    diskWriteBps = Math.Round(snap.Hardware.TotalDiskWriteBps, 1),
                    gpus = snap.Hardware.Gpus,
                    battery = snap.Hardware.Battery
                },
                fps = snap.Fps,
                topProcessesCount = snap.Processes.Count,
                topCpuProcesses = snap.Processes.OrderByDescending(p => p.CpuPercent).Take(5).Select(p => new { p.Pid, p.Name, p.CpuPercent, wsMB = Math.Round(p.WorkingSetBytes / (1024.0 * 1024.0), 1), p.GpuPercent, vramMB = Math.Round(p.GpuDedicatedBytes / (1024.0 * 1024.0), 1), p.DiskReadBps, p.DiskWriteBps }),
                topNetworkProcesses = snap.Processes
                    .Where(p => p.TotalNetBps > 0 || p.SessionDirectBytes + p.SessionProxyBytes > 0)
                    .OrderByDescending(p => p.TotalNetBps)
                    .ThenByDescending(p => p.SessionDirectBytes + p.SessionProxyBytes)
                    .Take(8)
                    .Select(p => new
                    {
                        p.Name,
                        directDownBps = Math.Round(p.DirectDownBps, 1),
                        proxyDownBps = Math.Round(p.ProxyDownBps, 1),
                        p.SessionDirectBytes,
                        p.SessionProxyBytes,
                        p.TopProxyNode,
                        p.ActiveProxyConnCount
                    }),
                sampleProxyConnections = snap.ActiveProxyConnections
                    .OrderByDescending(c => c.DownBps + c.UpBps)
                    .ThenByDescending(c => c.TotalDownloadBytes + c.TotalUploadBytes)
                    .Take(5)
                    .Select(c => new
                    {
                        c.ProcessName,
                        Destination = c.DisplayDestination,
                        RouteKind = c.RouteKind.ToString(),
                        c.EffectiveNode,
                        c.Rule,
                        c.TotalDownloadBytes
                    })
            };

            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
        finally
        {
            try { if (File.Exists(tempLedger)) File.Delete(tempLedger); } catch { }
        }
    }

    private int RenderPreviewScreenshots(string outputDir)
    {
        string tempLedger = Path.Combine(Path.GetTempPath(), $"prism_preview_ledger_{Guid.NewGuid():N}.json");
        try
        {
            Directory.CreateDirectory(outputDir);
            ApplyThemeDictionary(AppThemeMode.DarkGlass);

            var cfg = new AppSettings
            {
                Theme = AppThemeMode.DarkGlass,
                ShowFloatingPill = true,
                ShowTaskbarWidget = true,
                TaskbarStyle = TaskbarVisualStyle.ModernBars,
                ShowGameHud = true
            };

            using var ledger = new TrafficLedgerStore(tempLedger);
            var now = DateTime.Now;
            for (int d = 6; d >= 0; d--)
            {
                long dirB = (400L + d * 110) * 1024 * 1024;
                long prxB = (250L + (6 - d) * 140) * 1024 * 1024;
                ledger.RecordDeltas(now.AddDays(-d), dirB / 6, dirB, prxB / 8, prxB, new[]
                {
                    ("chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", 50_000_000L, 420_000_000L, 35_000_000L, 680_000_000L, "🇯🇵 Japan | 08"),
                    ("Code", @"C:\VSCode\Code.exe", 12_000_000L, 95_000_000L, 8_000_000L, 140_000_000L, "🇭🇰 Hong Kong | 02"),
                    ("steam", @"C:\Steam\steam.exe", 20_000_000L, 510_000_000L, 0L, 0L, string.Empty)
                });
            }

            var alerts = new AlertMonitorService();
            var snap = BuildMockPreviewSnapshot(now);
            var adapterList = new[] { "WLAN", "以太网" };

            var tb = new TaskbarWidgetWindow(cfg, () => { }, () => { }, () => { }, () => { });
            RenderElementToPng(tb, tb.DesiredWidthDip, 44, Path.Combine(outputDir, "taskbar.png"), () =>
            {
                tb.SyncTaskbarContrast();
                tb.ApplyColumnVisibility();
                tb.UpdateSnapshot(snap);
            }, new SolidColorBrush(System.Windows.Media.Color.FromRgb(28, 30, 36)));

            var pill = new FloatingPillWindow(cfg, () => { }, () => { }, () => { }, () => { });
            RenderElementToPng(pill, 460, 46, Path.Combine(outputDir, "pill.png"), () =>
            {
                pill.ApplyOverlayFlags();
                pill.UpdateSnapshot(snap);
            }, new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 20, 30)));

            var tray = new TrayMenuWindow(cfg, () => { }, () => { }, () => { }, () => { }, () => { }, () => { });
            RenderElementToPng(tray, 296, 420, Path.Combine(outputDir, "tray_menu.png"), () =>
            {
                tray.SyncFromSettings(snap);
            });

            var dash = new DashboardFlyoutWindow(
                cfg,
                ledger,
                alerts,
                () => adapterList,
                _ => Task.FromResult(true),
                _ => Task.FromResult(1),
                () => Task.FromResult<(int?, int?, string)>((32, 84, "🇯🇵 Japan | 08")),
                () => Task.FromResult(new MemoryCleanResult(18, 8_500_000_000, 7_800_000_000, 700_000_000)),
                () => false,
                _ => { },
                () => { },
                () => { },
                () => { },
                _ => { });

            RenderElementToPng(dash, 880, 630, Path.Combine(outputDir, "dashboard_overview.png"), () =>
            {
                dash.SyncSettingsUi();
                dash.SelectTabForPreview(0);
                dash.UpdateSnapshot(snap);
            });
            RenderElementToPng(dash, 880, 630, Path.Combine(outputDir, "dashboard_network.png"), () =>
            {
                dash.SelectTabForPreview(1);
                dash.UpdateSnapshot(snap);
            });
            RenderElementToPng(dash, 880, 630, Path.Combine(outputDir, "dashboard_compute.png"), () =>
            {
                dash.SelectTabForPreview(2);
                dash.UpdateSnapshot(snap);
            });
            RenderElementToPng(dash, 880, 630, Path.Combine(outputDir, "dashboard_settings.png"), () =>
            {
                dash.SelectTabForPreview(3);
                dash.UpdateSnapshot(snap);
            });

            ApplyThemeDictionary(AppThemeMode.LightGlass);
            RenderElementToPng(tray, 296, 420, Path.Combine(outputDir, "tray_menu_light.png"), () =>
            {
                cfg.Theme = AppThemeMode.LightGlass;
                tray.SyncFromSettings(snap);
            });

            tb.Close();
            pill.Close();
            tray.Close();
            dash.Close();
            return 0;
        }
        catch (Exception ex)
        {
            LogCrash("RenderPreviewScreenshots", ex);
            return 1;
        }
        finally
        {
            try { if (File.Exists(tempLedger)) File.Delete(tempLedger); } catch { }
        }
    }

    private static void RenderElementToPng(Window win, double width, double height, string path, Action prepare, Brush? backdrop = null)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -10000;
        win.Top = -10000;
        win.ShowActivated = false;
        win.Show();
        prepare();
        win.UpdateLayout();

        // Pump WPF dispatcher once at ContextIdle so DataGrid star columns finish layout pass
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ContextIdle,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        win.UpdateLayout();

        double actualW = win.ActualWidth > 10 ? win.ActualWidth : width;
        double actualH = win.ActualHeight > 10 ? win.ActualHeight : height;
        var root = win.Content as FrameworkElement;
        if (root == null) return;

        const double scale = 1.5;
        int pxW = (int)Math.Ceiling(actualW * scale);
        int pxH = (int)Math.Ceiling(actualH * scale);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (backdrop != null)
                dc.DrawRectangle(backdrop, null, new Rect(0, 0, actualW, actualH));
            var vb = new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
            dc.DrawRectangle(vb, null, new Rect(0, 0, actualW, actualH));
        }

        var rtb = new RenderTargetBitmap(pxW, pxH, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Open(path, FileMode.Create);
        enc.Save(fs);
    }

    private static TelemetrySnapshot BuildMockPreviewSnapshot(DateTime now)
    {
        return new TelemetrySnapshot
        {
            Timestamp = now,
            Network = new NetworkSummary
            {
                DirectDownBps = 1_450_000,
                DirectUpBps = 185_000,
                ProxyDownBps = 8_620_000,
                ProxyUpBps = 420_000,
                TotalDownBps = 10_070_000,
                TotalUpBps = 605_000,
                SessionDirectDownBytes = 328_000_000,
                SessionDirectUpBytes = 42_000_000,
                SessionProxyDownBytes = 1_180_000_000,
                SessionProxyUpBytes = 94_000_000,
                TodayDirectBytes = 1_240_000_000,
                TodayProxyBytes = 2_480_000_000,
                MihomoConnected = true,
                MihomoVersion = "v1.19.33",
                IsTunModeActive = true,
                EtwNetworkAvailable = true,
                ActiveAdapterName = "WLAN",
                DirectPingMs = 28,
                ProxyPingMs = 76,
                ProxyPingNode = "🇯🇵 Japan | 08"
            },
            Hardware = new HardwareSummary
            {
                CpuName = "AMD Ryzen 7 6800H with Radeon Graphics",
                CpuUsagePercent = 28.4,
                PerCoreCpuPercent = new double[] { 42, 18, 65, 22, 31, 14, 78, 19, 12, 24, 38, 16, 29, 11, 44, 15 },
                RamUsedBytes = 8_920_000_000,
                RamTotalBytes = 16_384_000_000,
                TotalDiskReadBps = 14_200_000,
                TotalDiskWriteBps = 3_800_000,
                Battery = new BatterySummary { HasBattery = true, ChargePercent = 82, IsPluggedIn = true, IsCharging = false, HealthPercent = 84.5 },
                Gpus = new[]
                {
                    new GpuSummary { Name = "NVIDIA GeForce RTX 3060 Laptop GPU", IsDedicated = true, UsagePercent = 42, VramUsedBytes = 2_350_000_000, VramTotalBytes = 6_442_450_944, PowerW = 48.2, ClockMhz = 1425 },
                    new GpuSummary { Name = "AMD Radeon(TM) Graphics", IsDedicated = false, UsagePercent = 8 }
                },
                IsElevated = true
            },
            Fps = new FpsSummary
            {
                CurrentFps = 144,
                OnePercentLowFps = 118,
                ZeroPointOnePercentLowFps = 96,
                FrameTimeMs = 6.9,
                ForegroundProcessName = "Cyberpunk2077",
                IsActive = true,
                IsEtwAvailable = true
            },
            History = new TelemetryHistory
            {
                DirectDownSeries = new double[] { 400_000, 620_000, 510_000, 900_000, 1_100_000, 840_000, 1_300_000, 1_650_000, 1_200_000, 980_000, 1_420_000, 1_450_000 },
                ProxyDownSeries = new double[] { 2_100_000, 3_400_000, 4_800_000, 6_200_000, 5_100_000, 7_400_000, 6_800_000, 9_200_000, 8_100_000, 7_900_000, 8_400_000, 8_620_000 },
                CpuSeries = new double[] { 18, 22, 26, 35, 31, 24, 29, 41, 34, 27, 25, 28.4 },
                GpuSeries = new double[] { 20, 28, 34, 48, 42, 36, 39, 52, 46, 40, 44, 42 }
            },
            Processes = new[]
            {
                new ProcessTelemetry { Pid = 1024, Name = "chrome", CpuPercent = 11.4, WorkingSetBytes = 1_420_000_000, PrivateBytes = 1_180_000_000, GpuPercent = 8.2, GpuDedicatedBytes = 380_000_000, GpuEngineSummary = "3D", DiskReadBps = 2_100_000, DiskWriteBps = 620_000, DirectDownBps = 420_000, DirectUpBps = 48_000, ProxyDownBps = 6_820_000, ProxyUpBps = 310_000, SessionDirectBytes = 190_000_000, SessionProxyBytes = 890_000_000, TopProxyNode = "🇯🇵 Japan | 08", ActiveProxyConnCount = 12 },
                new ProcessTelemetry { Pid = 2048, Name = "Code", CpuPercent = 6.8, WorkingSetBytes = 940_000_000, PrivateBytes = 820_000_000, GpuPercent = 3.1, GpuDedicatedBytes = 160_000_000, GpuEngineSummary = "Copy", DiskReadBps = 4_800_000, DiskWriteBps = 1_200_000, DirectDownBps = 120_000, DirectUpBps = 18_000, ProxyDownBps = 1_420_000, ProxyUpBps = 90_000, SessionDirectBytes = 42_000_000, SessionProxyBytes = 210_000_000, TopProxyNode = "🇭🇰 Hong Kong | 02", ActiveProxyConnCount = 4 },
                new ProcessTelemetry { Pid = 3096, Name = "steam", CpuPercent = 3.2, WorkingSetBytes = 510_000_000, PrivateBytes = 440_000_000, GpuPercent = 1.4, GpuDedicatedBytes = 90_000_000, GpuEngineSummary = "3D", DiskReadBps = 6_400_000, DiskWriteBps = 1_900_000, DirectDownBps = 880_000, DirectUpBps = 110_000, SessionDirectBytes = 96_000_000, TopProxyNode = "DIRECT" }
            },
            ActiveProxyConnections = new[]
            {
                new ProxyConnectionRecord { Id = "c1", ProcessName = "chrome.exe", Host = "github.com", DestinationPort = "443", Rule = "DomainSuffix", RulePayload = "github.com", RouteKind = TrafficRouteKind.Proxy, EffectiveNode = "🇯🇵 Japan | 08", DownBps = 5_200_000, UpBps = 210_000, TotalDownloadBytes = 420_000_000 },
                new ProxyConnectionRecord { Id = "c2", ProcessName = "Code.exe", Host = "api.github.com", DestinationPort = "443", Rule = "DomainSuffix", RulePayload = "github.com", RouteKind = TrafficRouteKind.Proxy, EffectiveNode = "🇭🇰 Hong Kong | 02", DownBps = 1_420_000, UpBps = 90_000, TotalDownloadBytes = 112_000_000 },
                new ProxyConnectionRecord { Id = "c3", ProcessName = "steam.exe", Host = "cdn.akamai.steamstatic.com", DestinationPort = "443", Rule = "GeoIP", RulePayload = "CN", RouteKind = TrafficRouteKind.Direct, EffectiveNode = "DIRECT", DownBps = 880_000, UpBps = 110_000, TotalDownloadBytes = 96_000_000 }
            }
        };
    }

    private void OnSnapshotUpdated(TelemetrySnapshot snap)
    {
        var alerts = _alertMonitor.Evaluate(snap, _settings, DateTime.UtcNow);
        Dispatcher.BeginInvoke(() =>
        {
            if (_pillWindow?.IsVisible == true)
                _pillWindow.UpdateSnapshot(snap);
            if (_taskbarWindow?.IsVisible == true)
                _taskbarWindow.UpdateSnapshot(snap);
            if (_gameHudWindow?.IsVisible == true)
                _gameHudWindow.UpdateSnapshot(snap);
            if (_dashboardWindow?.IsVisible == true)
                _dashboardWindow.UpdateSnapshot(snap);
            if (_trayMenuWindow?.IsVisible == true)
                _trayMenuWindow.UpdateTelemetryReadout(snap);

            if (_trayIcon != null)
            {
                _trayIcon.UpdateTooltip(
                    $"PrismMonitor {AppVersionInfo.DisplayVersion}\n" +
                    $"直连 ↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)}  梯子 ↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)}\n" +
                    $"CPU {snap.Hardware.CpuUsagePercent:0}%  RAM {snap.Hardware.RamUsagePercent:0}%");

                if (alerts.Count > 0)
                {
                    var first = alerts[0];
                    _trayIcon.ShowNotification($"PrismMonitor · {first.Title}", first.Message, first.Severity == AlertSeverity.Critical);
                }
            }
        });
    }

    private void ApplyDisplaySettings()
    {
        _hub.UpdateSettings(_settings);

        if (_settings.ShowFloatingPill)
        {
            var pill = EnsurePillWindow();
            if (!pill.IsVisible) pill.Show();
            pill.ApplyOverlayFlags();
        }
        else if (_pillWindow != null)
        {
            _pillWindow.Close();
            _pillWindow = null;
        }

        if (_settings.ShowTaskbarWidget)
        {
            var tb = EnsureTaskbarWindow();
            if (!tb.IsVisible) tb.Show();
            tb.SyncTaskbarContrast();
            tb.ApplyColumnVisibility();
            _taskbarEmbedder?.Attach(_settings.TaskbarAlignment, _settings.TaskbarOffsetX);
        }
        else if (_taskbarWindow != null || _taskbarEmbedder != null)
        {
            _taskbarEmbedder?.Dispose();
            _taskbarEmbedder = null;
            _taskbarWindow?.Close();
            _taskbarWindow = null;
        }

        if (_settings.ShowGameHud)
        {
            var hud = EnsureGameHudWindow();
            if (!hud.IsVisible) hud.Show();
            hud.ApplyHudConfig();
        }
        else if (_gameHudWindow != null)
        {
            _gameHudWindow.Close();
            _gameHudWindow = null;
        }
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.Theme == AppThemeMode.System)
        {
            Dispatcher.BeginInvoke(() => ApplyThemeDictionary(AppThemeMode.System));
        }
    }

    private bool ToggleGameHudDrag()
    {
        if (_gameHudWindow == null) return false;
        bool next = !_gameHudWindow.IsDragUnlocked;
        _gameHudWindow.SetDragUnlocked(next);
        return next;
    }

    private void SaveSettings()
    {
        _settingsStore.Save(_settings);
    }

    private void SetTheme(AppThemeMode mode)
    {
        _settings.Theme = mode;
        ApplyThemeDictionary(mode);
        SaveSettings();
        if (_dashboardWindow?.IsVisible == true)
            _dashboardWindow.SyncSettingsUi();
    }

    private void ToggleTheme()
    {
        var next = _settings.Theme switch
        {
            AppThemeMode.DarkGlass => AppThemeMode.LightGlass,
            AppThemeMode.LightGlass => AppThemeMode.NordFrost,
            AppThemeMode.NordFrost => AppThemeMode.CyberMidnight,
            AppThemeMode.CyberMidnight => AppThemeMode.System,
            _ => AppThemeMode.DarkGlass
        };
        SetTheme(next);
    }

    private void ApplyThemeDictionary(AppThemeMode mode)
    {
        var effective = mode == AppThemeMode.System
            ? (StartupTaskService.IsSystemAppsLightTheme() ? AppThemeMode.LightGlass : AppThemeMode.DarkGlass)
            : mode;

        string uri = effective switch
        {
            AppThemeMode.LightGlass => "Themes/LightGlassTheme.xaml",
            AppThemeMode.NordFrost => "Themes/NordFrostTheme.xaml",
            AppThemeMode.CyberMidnight => "Themes/CyberMidnightTheme.xaml",
            _ => "Themes/DarkGlassTheme.xaml"
        };

        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(uri, UriKind.Relative)
        });
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("Themes/FluentControls.xaml", UriKind.Relative)
        });
    }

    private void OpenDashboardFromPill()
    {
        var dash = EnsureDashboardWindow();
        if (dash.IsVisible)
        {
            dash.Hide();
            return;
        }
        dash.ShowNearAnchor();
    }

    private void OpenDashboardFromTaskbar()
    {
        if (_taskbarEmbedder == null) return;
        var dash = EnsureDashboardWindow();
        if (dash.IsVisible)
        {
            dash.Hide();
            return;
        }
        var (left, top, _) = _taskbarEmbedder.GetAnchorRectDip();
        dash.ShowNearAnchor(left, top);
    }

    private async void TriggerMemoryCleanFromTray()
    {
        var res = await _hub.CleanBackgroundMemoryAsync();
        _trayIcon?.ShowNotification(
            "PrismMonitor 内存清理",
            $"已清理 {res.TrimmedCount} 个后台进程，释放 {Formatters.FormatBytes(res.FreedBytes)}");
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new NativeTrayIconService($"PrismMonitor {AppVersionInfo.DisplayVersion} - 系统与代理分流监控");
        _trayIcon.LeftClick += () => Dispatcher.BeginInvoke(OpenDashboardFromPill);
        _trayIcon.RightClick += (x, y) => Dispatcher.BeginInvoke(() =>
        {
            EnsureTrayMenuWindow().ShowAtScreenPoint(x, y, _hub.LatestSnapshot);
        });
    }

    private void QuitApp()
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        _ipcCts?.Cancel();
        if (_hotkeySource != null)
        {
            try { UnregisterHotKey(_hotkeySource.Handle, HotkeyIdGameHud); } catch { }
            _hotkeySource.RemoveHook(HotkeyWndProc);
            _hotkeySource.Dispose();
            _hotkeySource = null;
        }
        _trayIcon?.Dispose();
        _trayIcon = null;
        _trayMenuWindow?.Close();
        _dashboardWindow?.Close();
        _pillWindow?.Close();
        _gameHudWindow?.Close();
        _taskbarEmbedder?.Dispose();
        _taskbarWindow?.Close();
        _hub?.Dispose();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        Shutdown(0);
    }

    private static void LogCrash(string kind, Exception ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrismMonitor");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:O}] {kind}: {ex}\r\n");
        }
        catch
        {
            // Ignore logging error
        }
    }
}
