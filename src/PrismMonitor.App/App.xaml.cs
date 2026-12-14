using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using Microsoft.Win32;
using PrismMonitor.App.Services;
using PrismMonitor.App.Views;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using PrismMonitor.Core.Utils;
using PrismMonitor.Telemetry;
using Application = System.Windows.Application;

namespace PrismMonitor.App;

public partial class App : Application
{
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
    private NotifyIcon? _trayIcon;
    private Icon? _generatedTrayIcon;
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

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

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
        _pillWindow = new FloatingPillWindow(_settings, OpenDashboardFromPill, SaveSettings, ToggleTheme, QuitApp);
        _taskbarWindow = new TaskbarWidgetWindow(_settings, OpenDashboardFromTaskbar, SaveSettings, ApplyDisplaySettings, QuitApp);
        _taskbarEmbedder = new TaskbarEmbedder(_taskbarWindow, () => _taskbarWindow.DesiredWidthDip);
        _gameHudWindow = new GameHudWindow(_settings, SaveSettings);

        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

        SetupTrayIcon();
        SetupGlobalHotkey();
        StartIpcServer();

        _hub.SnapshotUpdated += OnSnapshotUpdated;
        _hub.Start();

        ApplyDisplaySettings();
        ScheduleWorkingSetTrim(5000);
    }

    private void OnDashboardVisibilityChanged(bool isVisible)
    {
        _hub.HighFrequencyDetailMode = isVisible;
        if (!isVisible)
        {
            ScheduleWorkingSetTrim(1500);
        }
    }

    private static void ScheduleWorkingSetTrim(int delayMs)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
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
                    cpuTempC = snap.Hardware.CpuTempC,
                    perCoreCount = snap.Hardware.PerCoreCpuPercent.Count,
                    ramUsedMB = Math.Round(snap.Hardware.RamUsedBytes / (1024.0 * 1024.0), 1),
                    ramTotalMB = Math.Round(snap.Hardware.RamTotalBytes / (1024.0 * 1024.0), 1),
                    diskReadBps = Math.Round(snap.Hardware.TotalDiskReadBps, 1),
                    diskWriteBps = Math.Round(snap.Hardware.TotalDiskWriteBps, 1),
                    gpus = snap.Hardware.Gpus,
                    disks = snap.Hardware.Disks,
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

            if (_trayIcon != null && alerts.Count > 0)
            {
                var first = alerts[0];
                var icon = first.Severity == AlertSeverity.Critical ? ToolTipIcon.Warning : ToolTipIcon.Info;
                _trayIcon.ShowBalloonTip(3500, $"PrismMonitor · {first.Title}", first.Message, icon);
            }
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
                if (!_taskbarWindow.IsVisible)
                    _taskbarWindow.Show();
                _taskbarWindow.SyncTaskbarContrast();
                _taskbarWindow.ApplyColumnVisibility();
                _taskbarEmbedder.Attach(_settings.TaskbarAlignment, _settings.TaskbarOffsetX);
            }
            else
            {
                _taskbarEmbedder.Detach();
            }
        }

        if (_gameHudWindow != null)
        {
            if (_settings.ShowGameHud)
            {
                if (!_gameHudWindow.IsVisible) _gameHudWindow.Show();
                _gameHudWindow.ApplyHudConfig();
            }
            else if (_gameHudWindow.IsVisible)
            {
                _gameHudWindow.Hide();
            }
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
            Text = $"PrismMonitor {AppVersionInfo.DisplayVersion} - 系统与代理分流监控",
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

        var toggleHud = new ToolStripMenuItem("游戏内点击穿透 HUD (Alt+F12)") { Checked = _settings.ShowGameHud, CheckOnClick = true };
        toggleHud.CheckedChanged += (_, _) =>
        {
            _settings.ShowGameHud = toggleHud.Checked;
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
            toggleHud.Checked = _settings.ShowGameHud;
            toggleClickThrough.Visible = _settings.PillClickThrough;
        };

        menu.Items.Add(togglePill);
        menu.Items.Add(toggleTaskbar);
        menu.Items.Add(toggleHud);
        menu.Items.Add(toggleClickThrough);
        menu.Items.Add("切换主题皮肤", null, (_, _) => ToggleTheme());
        menu.Items.Add("一键清理闲置内存", null, async (_, _) =>
        {
            var res = await _hub.CleanBackgroundMemoryAsync();
            _trayIcon?.ShowBalloonTip(2500, "PrismMonitor 内存清理",
                $"已清理 {res.TrimmedCount} 个后台进程，释放 {Formatters.FormatBytes(res.FreedBytes)}",
                ToolTipIcon.Info);
        });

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
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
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
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _generatedTrayIcon?.Dispose();
        _taskbarEmbedder?.Dispose();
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
