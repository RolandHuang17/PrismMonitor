using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Forms;
using PrismMonitor.App.Services;
using PrismMonitor.App.Views;
using PrismMonitor.Core.Models;
using PrismMonitor.Telemetry;
using Application = System.Windows.Application;

namespace PrismMonitor.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsStore _settingsStore = null!;
    private AppSettings _settings = null!;
    private TelemetryHub _hub = null!;

    private FloatingPillWindow? _pillWindow;
    private TaskbarWidgetWindow? _taskbarWindow;
    private TaskbarEmbedder? _taskbarEmbedder;
    private DashboardFlyoutWindow? _dashboardWindow;
    private NotifyIcon? _trayIcon;
    private Icon? _generatedTrayIcon;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    protected override async void OnStartup(StartupEventArgs e)
    {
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

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            int code = await RunSelfTestAsync();
            Shutdown(code);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "Local\\PrismMonitor_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            Shutdown(0);
            return;
        }

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        ApplyThemeDictionary(_settings.Theme);

        _hub = new TelemetryHub();
        _hub.UpdateSettings(_settings);

        _dashboardWindow = new DashboardFlyoutWindow(_settings, SaveSettings, ApplyDisplaySettings, ToggleTheme);
        _pillWindow = new FloatingPillWindow(_settings, OpenDashboardFromPill, SaveSettings, ToggleTheme, QuitApp);
        _taskbarWindow = new TaskbarWidgetWindow(_settings, OpenDashboardFromTaskbar, SaveSettings, QuitApp);
        _taskbarEmbedder = new TaskbarEmbedder(_taskbarWindow);

        SetupTrayIcon();

        _hub.SnapshotUpdated += OnSnapshotUpdated;
        _hub.Start();

        ApplyDisplaySettings();

        // One-time post-startup working-set trim to release initial WPF/JIT pages
        _ = Task.Run(async () =>
        {
            await Task.Delay(5000).ConfigureAwait(false);
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
                // Ignore
            }
        });
    }

    private async Task<int> RunSelfTestAsync()
    {
        try
        {
            using var hub = new TelemetryHub("-SelfTest");
            hub.Start();
            await Task.Delay(3200);
            var snap = await hub.SampleOnceAsync();

            var report = new
            {
                timestamp = snap.Timestamp,
                elevated = snap.Hardware.IsElevated,
                pawnIoInstalled = snap.Hardware.IsPawnIoInstalled,
                sensorStatus = snap.Hardware.SensorStatusMessage,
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
                    activeProxyConnectionCount = snap.ActiveProxyConnections.Count
                },
                hardware = new
                {
                    cpuName = snap.Hardware.CpuName,
                    cpuUsagePercent = snap.Hardware.CpuUsagePercent,
                    cpuTempC = snap.Hardware.CpuTempC,
                    ramUsedMB = Math.Round(snap.Hardware.RamUsedBytes / (1024.0 * 1024.0), 1),
                    ramTotalMB = Math.Round(snap.Hardware.RamTotalBytes / (1024.0 * 1024.0), 1),
                    gpus = snap.Hardware.Gpus,
                    disks = snap.Hardware.Disks
                },
                fps = snap.Fps,
                topProcessesCount = snap.Processes.Count,
                topCpuProcesses = snap.Processes.OrderByDescending(p => p.CpuPercent).Take(5).Select(p => new { p.Pid, p.Name, p.CpuPercent, wsMB = Math.Round(p.WorkingSetBytes / (1024.0 * 1024.0), 1), p.GpuPercent, vramMB = Math.Round(p.GpuDedicatedBytes / (1024.0 * 1024.0), 1) }),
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
    }

    private void OnSnapshotUpdated(TelemetrySnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_pillWindow?.IsVisible == true)
                _pillWindow.UpdateSnapshot(snap);
            if (_taskbarWindow?.IsVisible == true)
                _taskbarWindow.UpdateSnapshot(snap);
            if (_dashboardWindow?.IsVisible == true)
                _dashboardWindow.UpdateSnapshot(snap);
        });
    }

    private void ApplyDisplaySettings()
    {
        _hub.UpdateSettings(_settings);

        if (_pillWindow != null)
        {
            if (_settings.ShowFloatingPill)
            {
                if (!_pillWindow.IsVisible) _pillWindow.Show();
                _pillWindow.ApplyOverlayFlags();
            }
            else if (_pillWindow.IsVisible)
            {
                _pillWindow.Hide();
            }
        }

        if (_taskbarWindow != null && _taskbarEmbedder != null)
        {
            if (_settings.ShowTaskbarWidget)
            {
                // Ensure window handle is created before embedding
                if (!_taskbarWindow.IsVisible)
                {
                    _taskbarWindow.Show();
                }
                _taskbarWindow.SyncTaskbarContrast();
                _taskbarEmbedder.Attach(_settings.TaskbarAlignment);
            }
            else
            {
                _taskbarEmbedder.Detach();
            }
        }
    }

    private void SaveSettings()
    {
        _settingsStore.Save(_settings);
    }

    private void ToggleTheme()
    {
        _settings.Theme = _settings.Theme == AppThemeMode.DarkGlass ? AppThemeMode.LightGlass : AppThemeMode.DarkGlass;
        ApplyThemeDictionary(_settings.Theme);
        SaveSettings();
    }

    private void ApplyThemeDictionary(AppThemeMode mode)
    {
        bool useLight = mode == AppThemeMode.LightGlass;
        string uri = useLight ? "Themes/LightGlassTheme.xaml" : "Themes/DarkGlassTheme.xaml";

        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(uri, UriKind.Relative)
        });
    }

    private void OpenDashboardFromPill()
    {
        if (_dashboardWindow == null) return;
        if (_dashboardWindow.IsVisible)
        {
            _dashboardWindow.Hide();
            return;
        }
        _dashboardWindow.ShowNearAnchor();
    }

    private void OpenDashboardFromTaskbar()
    {
        if (_dashboardWindow == null || _taskbarEmbedder == null) return;
        if (_dashboardWindow.IsVisible)
        {
            _dashboardWindow.Hide();
            return;
        }
        var (left, top, _) = _taskbarEmbedder.GetAnchorRectDip();
        _dashboardWindow.ShowNearAnchor(left, top);
    }

    private void SetupTrayIcon()
    {
        _generatedTrayIcon = CreatePrismIcon();
        _trayIcon = new NotifyIcon
        {
            Icon = _generatedTrayIcon,
            Text = "PrismMonitor - 系统与代理分流监控",
            Visible = true
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开详情仪表盘", null, (_, _) => OpenDashboardFromPill());
        menu.Items.Add(new ToolStripSeparator());

        var togglePill = new ToolStripMenuItem("显示桌面悬浮胶囊") { Checked = _settings.ShowFloatingPill, CheckOnClick = true };
        togglePill.CheckedChanged += (_, _) =>
        {
            _settings.ShowFloatingPill = togglePill.Checked;
            SaveSettings();
            ApplyDisplaySettings();
        };

        var toggleTaskbar = new ToolStripMenuItem("显示任务栏嵌入监控") { Checked = _settings.ShowTaskbarWidget, CheckOnClick = true };
        toggleTaskbar.CheckedChanged += (_, _) =>
        {
            _settings.ShowTaskbarWidget = toggleTaskbar.Checked;
            SaveSettings();
            ApplyDisplaySettings();
        };

        var toggleClickThrough = new ToolStripMenuItem("关闭胶囊鼠标穿透") { Visible = _settings.PillClickThrough };
        toggleClickThrough.Click += (_, _) =>
        {
            _settings.PillClickThrough = false;
            SaveSettings();
            ApplyDisplaySettings();
        };

        menu.Opening += (_, _) =>
        {
            togglePill.Checked = _settings.ShowFloatingPill;
            toggleTaskbar.Checked = _settings.ShowTaskbarWidget;
            toggleClickThrough.Visible = _settings.PillClickThrough;
        };

        menu.Items.Add(togglePill);
        menu.Items.Add(toggleTaskbar);
        menu.Items.Add(toggleClickThrough);
        menu.Items.Add("切换深色/浅色主题", null, (_, _) => ToggleTheme());

        if (!StartupTaskService.IsElevated())
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("以管理员身份重启（解锁全部传感器）", null, (_, _) => StartupTaskService.RelaunchAsAdmin());
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 PrismMonitor", null, (_, _) => QuitApp());

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenDashboardFromPill();
        };
    }

    private static Icon CreatePrismIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new LinearGradientBrush(
            new Rectangle(2, 2, 28, 28),
            Color.FromArgb(56, 189, 248),
            Color.FromArgb(168, 85, 247),
            45f);

        var pts = new[]
        {
            new System.Drawing.Point(16, 2),
            new System.Drawing.Point(30, 16),
            new System.Drawing.Point(16, 30),
            new System.Drawing.Point(2, 16)
        };
        g.FillPolygon(bgBrush, pts);

        using var innerPen = new Pen(Color.White, 2.2f);
        g.DrawLines(innerPen, new[]
        {
            new System.Drawing.Point(9, 17),
            new System.Drawing.Point(13, 17),
            new System.Drawing.Point(15, 11),
            new System.Drawing.Point(18, 21),
            new System.Drawing.Point(20, 15),
            new System.Drawing.Point(23, 15)
        });

        IntPtr hIcon = bmp.GetHicon();
        return (Icon)Icon.FromHandle(hIcon).Clone();
    }

    private void QuitApp()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _generatedTrayIcon?.Dispose();
        _taskbarEmbedder?.Dispose();
        _hub?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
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
