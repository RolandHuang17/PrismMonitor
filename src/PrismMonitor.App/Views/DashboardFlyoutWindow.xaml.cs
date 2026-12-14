using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PrismMonitor.App.Controls;
using PrismMonitor.App.Services;
using PrismMonitor.App.ViewModels;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Services;
using PrismMonitor.Core.Utils;
using PrismMonitor.Telemetry.Processes;

namespace PrismMonitor.App.Views;

public partial class DashboardFlyoutWindow : Window
{
    private readonly AppSettings _settings;
    private readonly TrafficLedgerStore _ledger;
    private readonly AlertMonitorService _alertMonitor;
    private readonly Func<IReadOnlyList<string>> _getAdapters;
    private readonly Func<string, Task<bool>> _closeConnection;
    private readonly Func<IEnumerable<string>, Task<int>> _closeConnections;
    private readonly Func<Task<(int? DirectMs, int? ProxyMs, string ProxyNode)>> _probeLatency;
    private readonly Func<Task<MemoryCleanResult>> _cleanMemory;
    private readonly Func<bool> _toggleHudDrag;
    private readonly Action<AppThemeMode> _setTheme;
    private readonly Action _saveSettings;
    private readonly Action _applySettings;
    private readonly Action _toggleTheme;
    private readonly Action<bool> _onVisibilityChanged;

    private TelemetrySnapshot _latest = new();
    private string? _selectedNetProcessKey;
    private bool _initialized;
    private bool _loadingSettingsUi;
    private DateTime _lastShownUtc = DateTime.MinValue;
    private bool _suppressAutoHide;
    private string? _transientConnNotice;
    private DateTime _transientConnNoticeUntilUtc = DateTime.MinValue;
    private DateTime _memCleanNoticeUntilUtc = DateTime.MinValue;

    public DashboardFlyoutWindow(
        AppSettings settings,
        TrafficLedgerStore ledger,
        AlertMonitorService alertMonitor,
        Func<IReadOnlyList<string>> getAdapters,
        Func<string, Task<bool>> closeConnection,
        Func<IEnumerable<string>, Task<int>> closeConnections,
        Func<Task<(int? DirectMs, int? ProxyMs, string ProxyNode)>> probeLatency,
        Func<Task<MemoryCleanResult>> cleanMemory,
        Func<bool> toggleHudDrag,
        Action<AppThemeMode> setTheme,
        Action saveSettings,
        Action applySettings,
        Action toggleTheme,
        Action<bool> onVisibilityChanged)
    {
        InitializeComponent();
        _settings = settings;
        _ledger = ledger;
        _alertMonitor = alertMonitor;
        _getAdapters = getAdapters;
        _closeConnection = closeConnection;
        _closeConnections = closeConnections;
        _probeLatency = probeLatency;
        _cleanMemory = cleanMemory;
        _toggleHudDrag = toggleHudDrag;
        _setTheme = setTheme;
        _saveSettings = saveSettings;
        _applySettings = applySettings;
        _toggleTheme = toggleTheme;
        _onVisibilityChanged = onVisibilityChanged;
        _initialized = true;

        VersionBadgeText.Text = AppVersionInfo.DisplayVersion;
        AboutVersionText.Text = $"版本：{AppVersionInfo.DisplayVersion}";
        AboutPathText.Text = $"路径：{Environment.ProcessPath ?? string.Empty}";

        Loaded += (_, _) =>
        {
            WindowInteropEx.ApplyWin11RoundedCorners(this);
            SyncSettingsUi();
        };

        Deactivated += (_, _) =>
        {
            if (_settings.DashboardPinned || _suppressAutoHide || !IsVisible) return;
            if ((DateTime.UtcNow - _lastShownUtc).TotalMilliseconds < 250) return;
            Hide();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                NetProcessGrid.ItemsSource = null;
                ProxyConnGrid.ItemsSource = null;
                ComputeProcessGrid.ItemsSource = null;
                ProcessIconCache.TrimIfLarge(48);
            }
            _onVisibilityChanged(IsVisible);
        };
    }

    public void SyncSettingsUi()
    {
        _loadingSettingsUi = true;
        try
        {
            CmbTheme.SelectedIndex = _settings.Theme switch
            {
                AppThemeMode.LightGlass => 1,
                AppThemeMode.NordFrost => 2,
                AppThemeMode.CyberMidnight => 3,
                AppThemeMode.System => 4,
                _ => 0
            };

            ChkShowPill.IsChecked = _settings.ShowFloatingPill;
            ChkPillCompact.IsChecked = _settings.PillCompactMode;
            ChkPillAutoHide.IsChecked = _settings.PillAutoHideOnEdge;
            ChkShowTaskbar.IsChecked = _settings.ShowTaskbarWidget;
            ChkShowGameHud.IsChecked = _settings.ShowGameHud;
            ChkHudGraph.IsChecked = _settings.GameHudShowGraph;
            ChkLockPill.IsChecked = _settings.PillLocked;
            ChkClickThrough.IsChecked = _settings.PillClickThrough;
            ChkLatencyProbe.IsChecked = _settings.EnableLatencyProbe;
            ChkEnableAlerts.IsChecked = _settings.EnableAlerts;

            SelectComboByIntTag(CmbRamAlert, (int)Math.Round(_settings.RamAlertPercent), 2);
            SelectComboByIntTag(CmbProxyQuota, _settings.DailyProxyQuotaMB, 0);

            int pillPct = (int)Math.Round(_settings.PillOpacity * 100);
            SldPillOpacity.Value = pillPct;
            TxtPillOpacityLabel.Text = $"悬浮胶囊透明度: {pillPct}%";

            int hudPct = (int)Math.Round(_settings.GameHudOpacity * 100);
            SldHudOpacity.Value = hudPct;
            TxtHudOpacityLabel.Text = $"游戏 HUD 透明度: {hudPct}%";

            CmbHudCorner.SelectedIndex = _settings.GameHudCorner switch
            {
                GameHudCornerMode.TopRight => 1,
                GameHudCornerMode.BottomLeft => 2,
                GameHudCornerMode.BottomRight => 3,
                GameHudCornerMode.Custom => 4,
                _ => 0
            };

            ChkTbNet.IsChecked = _settings.TbShowNetwork;
            ChkTbCpu.IsChecked = _settings.TbShowCpu;
            ChkTbGpu.IsChecked = _settings.TbShowGpu;
            ChkTbRam.IsChecked = _settings.TbShowRam;
            ChkTbExtra.IsChecked = _settings.TbShowDiskOrFps;

            SldTaskbarOffset.Value = _settings.TaskbarOffsetX;
            TxtTbOffsetLabel.Text = $"任务栏水平微调: {_settings.TaskbarOffsetX} px";

            ModeGroupApp.IsChecked = _settings.GroupProcessesByApp;
            ModeGroupPid.IsChecked = !_settings.GroupProcessesByApp;

            CmbTaskbarAlign.SelectedIndex = _settings.TaskbarAlignment == TaskbarAlignmentMode.TaskbarLeft ? 1 : 0;
            CmbTaskbarStyle.SelectedIndex = _settings.TaskbarStyle switch
            {
                TaskbarVisualStyle.CompactMinimal => 1,
                TaskbarVisualStyle.NetFocus => 2,
                _ => 0
            };
            SyncNetworkAdapterCombo();
            CmbRefreshRate.SelectedIndex = _settings.RefreshIntervalMs switch
            {
                <= 600 => 0,
                >= 1800 => 2,
                _ => 1
            };

            bool isAdmin = StartupTaskService.IsElevated();
            ElevateButton.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
            BtnElevateSettings.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

            UpdatePinButtonUi();

            bool autoStart = StartupTaskService.IsAutoStartTaskRegistered();
            BtnAutoStart.Content = autoStart ? "✓ 已开启高权限无弹窗开机自启（点击关闭）" : "配置高权限无弹窗开机自启 (计划任务)";
        }
        finally
        {
            _loadingSettingsUi = false;
        }
    }

    private void UpdatePinButtonUi()
    {
        PinGlyph.Text = _settings.DashboardPinned ? "\uE840" : "\uE718";
        PinLabel.Text = _settings.DashboardPinned ? "已置顶" : "自动收起";
    }

    public void SelectTabForPreview(int tabIndex)
    {
        switch (tabIndex)
        {
            case 1: TabNetwork.IsChecked = true; break;
            case 2: TabCompute.IsChecked = true; break;
            case 3: TabHardware.IsChecked = true; break;
            default: TabOverview.IsChecked = true; break;
        }
    }

    public void ShowNearAnchor(double? anchorLeftDip = null, double? anchorTopDip = null)
    {
        var wa = SystemParameters.WorkArea;
        if (anchorLeftDip.HasValue && anchorTopDip.HasValue)
        {
            Left = Math.Clamp(anchorLeftDip.Value - Width / 2.0 + 130, wa.Left + 10, wa.Right - Width - 10);
            Top = Math.Clamp(anchorTopDip.Value - Height - 8, wa.Top + 10, wa.Bottom - Height - 10);
        }
        else
        {
            Left = wa.Left + Math.Max(10, (wa.Width - Width) / 2);
            Top = wa.Top + Math.Max(10, (wa.Height - Height) / 2);
        }

        _lastShownUtc = DateTime.UtcNow;
        SyncSettingsUi();
        Show();
        Activate();
        UpdateSnapshot(_latest);
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        _latest = snap;
        if (!IsVisible) return;

        if (snap.Network.MihomoConnected)
        {
            string mode = snap.Network.IsTunModeActive ? "TUN 模式" : "系统代理";
            ClashBadgeText.Text = $"Clash Verge 已连接 · {snap.Network.MihomoVersion} · {mode}";
            if (System.Windows.Application.Current?.TryFindResource("CpuBrush") is System.Windows.Media.Brush okBr)
                ClashStatusDot.Fill = okBr;
        }
        else
        {
            ClashBadgeText.Text = "Clash Verge 未连接（仅常规网卡）";
            if (System.Windows.Application.Current?.TryFindResource("TextMutedBrush") is System.Windows.Media.Brush mutBr)
                ClashStatusDot.Fill = mutBr;
        }

        if (PanelOverview.Visibility == Visibility.Visible) UpdateOverview(snap);
        if (PanelNetwork.Visibility == Visibility.Visible) UpdateNetworkTab(snap);
        if (PanelCompute.Visibility == Visibility.Visible) UpdateComputeTab(snap);
        if (PanelHardware.Visibility == Visibility.Visible) UpdateHardwareTab(snap);
    }

    private void UpdateOverview(TelemetrySnapshot snap)
    {
        OvNicName.Text = snap.Network.ActiveAdapterName;
        OvDirectDown.Text = $"↓ {Formatters.FormatSpeed(snap.Network.DirectDownBps)}";
        OvDirectUp.Text = $"↑ {Formatters.FormatSpeed(snap.Network.DirectUpBps)}";
        OvProxyDown.Text = $"↓ {Formatters.FormatSpeed(snap.Network.ProxyDownBps)}";
        OvProxyUp.Text = $"↑ {Formatters.FormatSpeed(snap.Network.ProxyUpBps)}";

        NetSparkline.PrimaryValues = snap.History.DirectDownSeries;
        NetSparkline.SecondaryValues = snap.History.ProxyDownSeries;
        double peakNet = 0;
        foreach (var v in snap.History.DirectDownSeries) if (v > peakNet) peakNet = v;
        foreach (var v in snap.History.ProxyDownSeries) if (v > peakNet) peakNet = v;
        NetSparkline.PeakLabel = peakNet > 0 ? $"峰值 {Formatters.FormatSpeed(peakNet)}" : string.Empty;

        long sessDirect = snap.Network.SessionDirectDownBytes + snap.Network.SessionDirectUpBytes;
        long sessProxy = snap.Network.SessionProxyDownBytes + snap.Network.SessionProxyUpBytes;
        OvNetSession.Text = $"本次 直{Formatters.FormatBytes(sessDirect)} / 梯{Formatters.FormatBytes(sessProxy)} · 今日 直{Formatters.FormatBytes(snap.Network.TodayDirectBytes)} / 梯{Formatters.FormatBytes(snap.Network.TodayProxyBytes)}";
        string lat = FormatLatencySummary(snap.Network);
        OvNetLatency.Text = lat;
        OvNetLatency.Margin = string.IsNullOrEmpty(lat) ? new Thickness(0) : new Thickness(8, 0, 0, 0);

        // CPU
        OvCpuName.Text = string.IsNullOrEmpty(snap.Hardware.CpuName) ? "Processor" : snap.Hardware.CpuName;
        OvCpuLoad.Text = $"{snap.Hardware.CpuUsagePercent:0.0}%";
        OvCpuLoad.Foreground = MetricColors.GetLoadBrush(snap.Hardware.CpuUsagePercent, 70, 90, "CpuBrush");
        CpuSparkline.PrimaryValues = snap.History.CpuSeries;
        CpuCoreBars.Values = snap.Hardware.PerCoreCpuPercent;
        if (snap.Hardware.PerCoreCpuPercent.Count > 0)
        {
            double maxCore = snap.Hardware.PerCoreCpuPercent.Max();
            OvCpuBadge.Text = $"{snap.Hardware.PerCoreCpuPercent.Count} 核 · 峰值 {maxCore:0}%";
            CpuCoreBars.ToolTip = $"逻辑核心数: {snap.Hardware.PerCoreCpuPercent.Count} · 单核最高: {maxCore:0.0}%";
        }
        else
        {
            OvCpuBadge.Text = string.Empty;
        }

        // GPU
        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        if (dGpu != null)
        {
            OvGpuName.Text = dGpu.Name;
            OvGpuLoad.Text = $"{dGpu.UsagePercent:0}%";
            OvGpuLoad.Foreground = MetricColors.GetLoadBrush(dGpu.UsagePercent, 80, 95, "GpuBrush");
            OvGpuVram.Text = dGpu.VramTotalBytes > 0
                ? $"VRAM {Formatters.FormatBytes(dGpu.VramUsedBytes)} / {Formatters.FormatBytes(dGpu.VramTotalBytes)}"
                : $"VRAM {Formatters.FormatBytes(dGpu.VramUsedBytes)}";
            var badgeParts = new List<string>();
            if (dGpu.PowerW.HasValue) badgeParts.Add($"{dGpu.PowerW.Value:0.0}W");
            if (dGpu.ClockMhz.HasValue) badgeParts.Add($"{dGpu.ClockMhz.Value}MHz");
            OvGpuBadge.Text = string.Join(" · ", badgeParts);

            var iGpu = snap.Hardware.Gpus.FirstOrDefault(g => !g.IsDedicated);
            OvGpuSub.Text = iGpu != null ? $"核显负载 {iGpu.UsagePercent:0}%" : string.Empty;
        }
        GpuSparkline.PrimaryValues = snap.History.GpuSeries;

        // RAM + Disk R/W + Disk Temps + FPS
        OvRamText.Text = $"内存 {Formatters.FormatBytes(snap.Hardware.RamUsedBytes)} / {Formatters.FormatBytes(snap.Hardware.RamTotalBytes)} ({snap.Hardware.RamUsagePercent:0.0}%)";
        OvRamText.Foreground = MetricColors.GetLoadBrush(snap.Hardware.RamUsagePercent, 75, 90, "RamBrush");
        OvRamBar.Value = snap.Hardware.RamUsagePercent;
        OvRamBar.Foreground = MetricColors.GetLoadBrush(snap.Hardware.RamUsagePercent, 75, 90, "RamBrush");

        if (OvMemCleanFeedback.Visibility == Visibility.Visible && DateTime.UtcNow > _memCleanNoticeUntilUtc)
        {
            OvMemCleanFeedback.Visibility = Visibility.Collapsed;
        }

        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            OvFpsBadge.Text = $"{snap.Fps.CurrentFps:0} FPS";
            OvFpsDetail.Text = $"1% Low {snap.Fps.OnePercentLowFps:0} · 0.1% Low {snap.Fps.ZeroPointOnePercentLowFps:0} · {snap.Fps.FrameTimeMs:0.0} ms · {snap.Fps.ForegroundProcessName}";
        }
        else if (!snap.Fps.IsEtwAvailable)
        {
            OvFpsBadge.Text = "需提权";
            OvFpsDetail.Text = "ETW 无注入帧率采集需管理员权限";
        }
        else
        {
            OvFpsBadge.Text = "待机";
            OvFpsDetail.Text = string.IsNullOrEmpty(snap.Fps.ForegroundProcessName)
                ? "当前无活跃 3D 渲染窗口"
                : $"前台窗口：{snap.Fps.ForegroundProcessName}（静态画面）";
        }

        OvDiskRw.Text = $"磁盘读写：读 {Formatters.FormatSpeed(snap.Hardware.TotalDiskReadBps)} · 写 {Formatters.FormatSpeed(snap.Hardware.TotalDiskWriteBps)}";

        var bat = snap.Hardware.Battery;
        if (bat.HasBattery)
        {
            OvBatteryText.Visibility = Visibility.Visible;
            string plug = bat.IsCharging ? "充电中" : (bat.IsPluggedIn ? "已接电源" : "电池供电");
            string rate = bat.PowerRateW.HasValue ? $" · {(bat.PowerRateW.Value >= 0 ? "+" : "")}{bat.PowerRateW.Value:0.0}W" : string.Empty;
            string health = bat.HealthPercent.HasValue ? $" · 健康 {bat.HealthPercent.Value:0.0}%" : string.Empty;
            string rem = (!bat.IsPluggedIn && bat.RemainingSeconds.HasValue && bat.RemainingSeconds.Value > 0)
                ? $" · 预计 {bat.RemainingSeconds.Value / 3600}h{(bat.RemainingSeconds.Value % 3600) / 60:D2}m"
                : string.Empty;
            OvBatteryText.Text = $"电池：{bat.ChargePercent}% ({plug}{rate}{rem}{health})";
        }
        else
        {
            OvBatteryText.Visibility = Visibility.Collapsed;
        }

        var topNet = snap.Processes
            .Where(p => p.TotalNetBps > 1 || p.SessionDirectBytes + p.SessionProxyBytes > 0)
            .OrderByDescending(p => p.TotalNetBps)
            .ThenByDescending(p => p.SessionDirectBytes + p.SessionProxyBytes)
            .Take(2)
            .Select(p => $"{p.Name} (直{Formatters.FormatSpeedCompact(p.DirectDownBps + p.DirectUpBps)} / 梯{Formatters.FormatSpeedCompact(p.ProxyDownBps + p.ProxyUpBps)})");
        OvTopNetProcs.Text = topNet.Any() ? string.Join("  ·  ", topNet) : "暂无活跃流量进程";

        var topRes = ProcessAggregator.AggregateByApp(snap.Processes)
            .OrderByDescending(p => p.CpuPercent + p.GpuPercent)
            .Take(2)
            .Select(p => $"{p.Name} (CPU {p.CpuPercent:0.0}% / 内存 {Formatters.FormatBytes(p.WorkingSetBytes)})");
        OvTopResProcs.Text = topRes.Any() ? string.Join("  ·  ", topRes) : "--";
    }

    private void UpdateNetworkTab(TelemetrySnapshot snap)
    {
        string? selectedNetName = (NetProcessGrid.SelectedItem as NetworkProcessRow)?.Name;
        string search = NetSearchBox.Text.Trim();
        bool onlyProxy = NetFilterProxy.IsChecked == true;
        bool onlyDirect = NetFilterDirect.IsChecked == true;

        bool isToday = NetScopeToday.IsChecked == true;
        bool is7Days = NetScope7Days.IsChecked == true;
        BtnResetTodayLedger.Visibility = isToday ? Visibility.Visible : Visibility.Collapsed;

        var nowLocal = DateTime.Now;
        int breakdownDays = is7Days ? 7 : 1;
        NetDailyChart.Points = _ledger.GetDailySeries(nowLocal, 7);
        NetNodesHeader.Text = is7Days ? "出口节点流量占比 (近7天)" : "出口节点流量占比 (今日)";
        var nodes = _ledger.GetNodeBreakdown(nowLocal, breakdownDays);
        NetNodeBreakdownText.Text = nodes.Count > 0
            ? string.Join("  ·  ", nodes.Take(5).Select(n => $"{n.NodeName} {n.SharePercent:0.#}% ({Formatters.FormatBytes(n.Bytes)})"))
            : "暂无节点累计数据";
        NetLatencyBadge.Text = FormatLatencySummary(snap.Network);

        if (_transientConnNotice != null && DateTime.UtcNow <= _transientConnNoticeUntilUtc)
        {
            ConnHeaderText.Text = _transientConnNotice;
        }
        else if (string.IsNullOrEmpty(_selectedNetProcessKey))
        {
            ConnHeaderText.Text = "Clash Verge 实时连接明细（点击上方进程可筛选，右键可断开）";
        }

        List<NetworkProcessRow> rows;
        if (isToday || is7Days)
        {
            var summary = _ledger.GetSummary(DateTime.Now, is7Days ? 7 : 1);
            ColNetTotal.Header = is7Days ? "近7天累计 (直连 / 梯子)" : "今日累计 (直连 / 梯子)";
            rows = summary.Apps
                .Where(a => !onlyProxy || a.TotalProxyBytes > 0)
                .Where(a => !onlyDirect || a.TotalDirectBytes > 0)
                .Where(a => string.IsNullOrEmpty(search) || a.AppName.Contains(search, StringComparison.OrdinalIgnoreCase))
                .Take(120)
                .Select(NetworkProcessRow.FromLedger)
                .ToList();
        }
        else
        {
            ColNetTotal.Header = "本次累计 (直连 / 梯子)";
            rows = snap.Processes
                .Where(p => p.TotalNetBps > 0.5 || p.SessionDirectBytes > 0 || p.SessionProxyBytes > 0 || p.ActiveProxyConnCount > 0)
                .Where(p => !onlyProxy || p.ProxyDownBps + p.ProxyUpBps > 0.5 || p.SessionProxyBytes > 0)
                .Where(p => !onlyDirect || p.DirectDownBps + p.DirectUpBps > 0.5 || p.SessionDirectBytes > 0)
                .Where(p => string.IsNullOrEmpty(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.TotalNetBps)
                .ThenByDescending(p => p.SessionProxyBytes + p.SessionDirectBytes)
                .Take(100)
                .Select(NetworkProcessRow.From)
                .ToList();
        }

        PreserveScrollAndUpdate(NetProcessGrid, () =>
        {
            NetProcessGrid.ItemsSource = rows;
            if (!string.IsNullOrEmpty(selectedNetName))
            {
                NetProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Name.Equals(selectedNetName, StringComparison.OrdinalIgnoreCase));
            }
        });

        string normFilter = NormalizeProcMatch(_selectedNetProcessKey);
        var connRows = snap.ActiveProxyConnections
            .Where(c => string.IsNullOrEmpty(normFilter) ||
                        NormalizeProcMatch(c.ProcessName).Equals(normFilter, StringComparison.OrdinalIgnoreCase) ||
                        NormalizeProcMatch(c.ProcessPath).Equals(normFilter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.DownBps + c.UpBps)
            .ThenByDescending(c => c.TotalDownloadBytes + c.TotalUploadBytes)
            .Take(150)
            .Select(ConnectionRow.From)
            .ToList();

        PreserveScrollAndUpdate(ProxyConnGrid, () => ProxyConnGrid.ItemsSource = connRows);
    }

    private static string NormalizeProcMatch(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath)) return string.Empty;
        var s = nameOrPath.Trim();
        if (s.Contains('\\') || s.Contains('/'))
            s = Path.GetFileName(s);
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        return s.ToLowerInvariant();
    }

    private void UpdateComputeTab(TelemetrySnapshot snap)
    {
        string? selectedName = (ComputeProcessGrid.SelectedItem as ComputeProcessRow)?.Name;
        int? selectedPid = (ComputeProcessGrid.SelectedItem as ComputeProcessRow)?.Pid;
        string search = ComputeSearchBox.Text.Trim();

        IEnumerable<ProcessTelemetry> source = _settings.GroupProcessesByApp
            ? ProcessAggregator.AggregateByApp(snap.Processes)
            : snap.Processes;

        IEnumerable<ProcessTelemetry> q = source
            .Where(p => string.IsNullOrEmpty(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));

        if (SortRam.IsChecked == true)
            q = q.OrderByDescending(p => p.WorkingSetBytes);
        else if (SortGpu.IsChecked == true)
            q = q.OrderByDescending(p => p.GpuPercent).ThenByDescending(p => p.GpuDedicatedBytes);
        else if (SortVram.IsChecked == true)
            q = q.OrderByDescending(p => p.GpuDedicatedBytes).ThenByDescending(p => p.GpuPercent);
        else if (SortDiskIo.IsChecked == true)
            q = q.OrderByDescending(p => p.TotalDiskIoBps).ThenByDescending(p => p.CpuPercent);
        else
            q = q.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.WorkingSetBytes);

        var rows = q.Take(120).Select(ComputeProcessRow.From).ToList();
        PreserveScrollAndUpdate(ComputeProcessGrid, () =>
        {
            ComputeProcessGrid.ItemsSource = rows;
            if (_settings.GroupProcessesByApp && !string.IsNullOrEmpty(selectedName))
            {
                ComputeProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Name.Equals(selectedName, StringComparison.OrdinalIgnoreCase));
            }
            else if (selectedPid.HasValue && selectedPid.Value > 0)
            {
                ComputeProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Pid == selectedPid.Value);
            }
        });
    }

    private void UpdateHardwareTab(TelemetrySnapshot snap)
    {
        var alerts = _alertMonitor.RecentAlerts;
        TxtAlertHistory.Text = alerts.Count > 0
            ? "最近告警：" + string.Join("\n", alerts.Take(4).Select(a => $"[{a.Timestamp:HH:mm:ss}] {a.Message}"))
            : "最近告警：暂无告警记录";
    }

    private static void PreserveScrollAndUpdate(System.Windows.Controls.DataGrid grid, Action updateItems)
    {
        var sv = FindDescendant<ScrollViewer>(grid);
        double offset = sv?.VerticalOffset ?? 0;
        updateItems();
        if (sv != null && offset > 0)
        {
            sv.ScrollToVerticalOffset(offset);
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindDescendant<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelOverview == null) return;
        PanelOverview.Visibility = TabOverview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelNetwork.Visibility = TabNetwork.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelCompute.Visibility = TabCompute.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelHardware.Visibility = TabHardware.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        UpdateSnapshot(_latest);
    }

    private void NetScope_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateNetworkTab(_latest);
    }

    private void NetFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateNetworkTab(_latest);
    }

    private void ComputeGroup_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.GroupProcessesByApp = ModeGroupApp.IsChecked == true;
        _saveSettings();
        UpdateComputeTab(_latest);
    }

    private void ComputeSort_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateComputeTab(_latest);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PanelNetwork.Visibility == Visibility.Visible) UpdateNetworkTab(_latest);
        if (PanelCompute.Visibility == Visibility.Visible) UpdateComputeTab(_latest);
    }

    private void BtnResetTodayLedger_Click(object sender, RoutedEventArgs e)
    {
        _suppressAutoHide = true;
        try
        {
            var res = System.Windows.MessageBox.Show("确定要清空今日的流量账本统计吗？（不影响历史其他天）", "PrismMonitor", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                _ledger.ResetToday(DateTime.Now);
                UpdateNetworkTab(_latest);
            }
        }
        finally
        {
            _suppressAutoHide = false;
        }
    }

    private void NetProcessGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NetProcessGrid.SelectedItem is NetworkProcessRow row)
        {
            _selectedNetProcessKey = !string.IsNullOrEmpty(row.ExecutablePath) ? row.ExecutablePath : row.Name;
            ConnHeaderText.Text = $"Clash Verge 连接明细 — 仅显示 {row.Name}";
            ClearProcFilterBtn.Visibility = Visibility.Visible;
            UpdateNetworkTab(_latest);
        }
    }

    private static string FormatLatencySummary(NetworkSummary net)
    {
        if (!net.DirectPingMs.HasValue && !net.ProxyPingMs.HasValue) return string.Empty;
        var parts = new List<string>(2);
        if (net.DirectPingMs.HasValue) parts.Add($"直连 {net.DirectPingMs.Value}ms");
        if (net.ProxyPingMs.HasValue) parts.Add($"梯子 {net.ProxyPingMs.Value}ms");
        return string.Join(" · ", parts);
    }

    private void SetTransientConnNotice(string message)
    {
        _transientConnNotice = message;
        _transientConnNoticeUntilUtc = DateTime.UtcNow.AddSeconds(4);
        ConnHeaderText.Text = message;
    }

    private async void BtnProbeLatency_Click(object sender, RoutedEventArgs e)
    {
        BtnProbeLatency.IsEnabled = false;
        BtnProbeLatency.Content = "测速中...";
        try
        {
            var (directMs, proxyMs, node) = await _probeLatency();
            var parts = new List<string>();
            if (directMs.HasValue) parts.Add($"直连 {directMs.Value}ms");
            if (proxyMs.HasValue) parts.Add($"{node} {proxyMs.Value}ms");
            NetLatencyBadge.Text = parts.Count > 0 ? string.Join(" · ", parts) : "探测超时";
            OvNetLatency.Text = FormatLatencySummary(new NetworkSummary { DirectPingMs = directMs, ProxyPingMs = proxyMs });
        }
        finally
        {
            BtnProbeLatency.IsEnabled = true;
            BtnProbeLatency.Content = "测延迟";
        }
    }

    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        _suppressAutoHide = true;
        try
        {
            bool is7Days = NetScope7Days.IsChecked == true;
            int days = is7Days ? 7 : 1;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出流量报表 (CSV)",
                Filter = "CSV 文件 (*.csv)|*.csv",
                FileName = $"PrismMonitor_Traffic_{(is7Days ? "7Days" : "Today")}_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog() == true)
            {
                _ledger.ExportCsv(DateTime.Now, days, dlg.FileName);
                SetTransientConnNotice($"✓ 已导出 CSV 报表：{Path.GetFileName(dlg.FileName)}");
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"导出失败: {ex.Message}", "PrismMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _suppressAutoHide = false;
        }
    }

    private async void CloseSelectedConn_Click(object sender, RoutedEventArgs e)
    {
        if (ProxyConnGrid.SelectedItem is not ConnectionRow row || string.IsNullOrEmpty(row.Id)) return;
        bool ok = await _closeConnection(row.Id);
        SetTransientConnNotice(ok
            ? $"✓ 已断开连接：{row.ProcessName} -> {row.Destination}"
            : $"断开连接失败（连接可能已关闭）");
    }

    private async void CloseAppConns_Click(object sender, RoutedEventArgs e)
    {
        if (ProxyConnGrid.SelectedItem is not ConnectionRow row) return;
        var normTarget = NormalizeProcMatch(!string.IsNullOrEmpty(row.ProcessPath) ? row.ProcessPath : row.ProcessName);
        var ids = _latest.ActiveProxyConnections
            .Where(c => NormalizeProcMatch(!string.IsNullOrEmpty(c.ProcessPath) ? c.ProcessPath : c.ProcessName)
                .Equals(normTarget, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();
        if (ids.Count == 0) return;

        int closed = await _closeConnections(ids);
        SetTransientConnNotice($"✓ 已断开 {row.ProcessName} 的 {closed}/{ids.Count} 条代理连接");
    }

    private void CopyConnDest_Click(object sender, RoutedEventArgs e)
    {
        if (ProxyConnGrid.SelectedItem is ConnectionRow row && !string.IsNullOrEmpty(row.RawHost))
        {
            System.Windows.Clipboard.SetText(row.RawHost);
        }
    }

    private void CopyConnRule_Click(object sender, RoutedEventArgs e)
    {
        if (ProxyConnGrid.SelectedItem is ConnectionRow row)
        {
            System.Windows.Clipboard.SetText($"{row.Rule} -> {row.Node}");
        }
    }

    private void ClearProcFilterBtn_Click(object sender, RoutedEventArgs e)
    {
        _selectedNetProcessKey = null;
        NetProcessGrid.SelectedItem = null;
        ConnHeaderText.Text = "Clash Verge 实时连接明细（点击上方进程可筛选，右键可断开）";
        ClearProcFilterBtn.Visibility = Visibility.Collapsed;
        UpdateNetworkTab(_latest);
    }

    private void OpenProcessFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ComputeProcessGrid.SelectedItem is ComputeProcessRow row && !string.IsNullOrEmpty(row.ExecutablePath) && File.Exists(row.ExecutablePath))
        {
            Process.Start("explorer.exe", $"/select,\"{row.ExecutablePath}\"");
        }
    }

    private void CopyProcessPath_Click(object sender, RoutedEventArgs e)
    {
        if (ComputeProcessGrid.SelectedItem is ComputeProcessRow row && !string.IsNullOrEmpty(row.ExecutablePath))
        {
            System.Windows.Clipboard.SetText(row.ExecutablePath);
        }
    }

    private void KillProcess_Click(object sender, RoutedEventArgs e)
    {
        if (ComputeProcessGrid.SelectedItem is not ComputeProcessRow row || row.Pid <= 0) return;

        _suppressAutoHide = true;
        try
        {
            var res = System.Windows.MessageBox.Show(
                $"确定要结束进程 {row.Name} (PID: {row.Pid}) 吗？",
                "PrismMonitor 确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                try
                {
                    using var p = Process.GetProcessById(row.Pid);
                    p.Kill();
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"结束进程失败: {ex.Message}", "PrismMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        finally
        {
            _suppressAutoHide = false;
        }
    }

    private void SettingCheckbox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        _settings.ShowFloatingPill = ChkShowPill.IsChecked == true;
        _settings.PillCompactMode = ChkPillCompact.IsChecked == true;
        _settings.PillAutoHideOnEdge = ChkPillAutoHide.IsChecked == true;
        _settings.ShowTaskbarWidget = ChkShowTaskbar.IsChecked == true;
        _settings.ShowGameHud = ChkShowGameHud.IsChecked == true;
        _settings.GameHudShowGraph = ChkHudGraph.IsChecked == true;
        _settings.PillLocked = ChkLockPill.IsChecked == true;
        _settings.PillClickThrough = ChkClickThrough.IsChecked == true;
        _settings.EnableLatencyProbe = ChkLatencyProbe.IsChecked == true;
        _settings.EnableAlerts = ChkEnableAlerts.IsChecked == true;

        _settings.TbShowNetwork = ChkTbNet.IsChecked == true;
        _settings.TbShowCpu = ChkTbCpu.IsChecked == true;
        _settings.TbShowGpu = ChkTbGpu.IsChecked == true;
        _settings.TbShowRam = ChkTbRam.IsChecked == true;
        _settings.TbShowDiskOrFps = ChkTbExtra.IsChecked == true;

        _saveSettings();
        _applySettings();
    }

    private async void BtnCleanMemory_Click(object sender, RoutedEventArgs e)
    {
        BtnCleanMemory.IsEnabled = false;
        BtnCleanMemory.Content = "清理中...";
        try
        {
            var res = await _cleanMemory();
            OvMemCleanFeedback.Text = $"✓ 已清理 {res.TrimmedCount} 个后台进程，释放 {Formatters.FormatBytes(res.FreedBytes)}";
            OvMemCleanFeedback.Visibility = Visibility.Visible;
            _memCleanNoticeUntilUtc = DateTime.UtcNow.AddSeconds(5);
        }
        finally
        {
            BtnCleanMemory.IsEnabled = true;
            BtnCleanMemory.Content = "清理内存";
        }
    }

    private void CmbTheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbTheme.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<AppThemeMode>(tag, out var mode))
        {
            _setTheme(mode);
        }
    }

    private void SldPillOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _loadingSettingsUi || TxtPillOpacityLabel == null) return;
        int pct = (int)Math.Round(SldPillOpacity.Value);
        _settings.PillOpacity = Math.Clamp(pct / 100.0, 0.35, 1.0);
        TxtPillOpacityLabel.Text = $"悬浮胶囊透明度: {pct}%";
        _saveSettings();
        _applySettings();
    }

    private void SldHudOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _loadingSettingsUi || TxtHudOpacityLabel == null) return;
        int pct = (int)Math.Round(SldHudOpacity.Value);
        _settings.GameHudOpacity = Math.Clamp(pct / 100.0, 0.40, 1.0);
        TxtHudOpacityLabel.Text = $"游戏 HUD 透明度: {pct}%";
        _saveSettings();
        _applySettings();
    }

    private void CmbHudCorner_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbHudCorner.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<GameHudCornerMode>(tag, out var corner))
        {
            _settings.GameHudCorner = corner;
            _saveSettings();
            _applySettings();
        }
    }

    private void BtnToggleHudDrag_Click(object sender, RoutedEventArgs e)
    {
        bool unlocked = _toggleHudDrag();
        BtnToggleHudDrag.Content = unlocked ? "锁定 HUD 穿透" : "解锁拖动 HUD";
        if (unlocked && !_settings.ShowGameHud)
        {
            _settings.ShowGameHud = true;
            ChkShowGameHud.IsChecked = true;
            _saveSettings();
            _applySettings();
        }
    }

    private void SldTaskbarOffset_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _loadingSettingsUi || TxtTbOffsetLabel == null) return;
        _settings.TaskbarOffsetX = (int)Math.Round(SldTaskbarOffset.Value);
        TxtTbOffsetLabel.Text = $"任务栏水平微调: {_settings.TaskbarOffsetX} px";
        _saveSettings();
        _applySettings();
    }

    private void BtnResetTbOffset_Click(object sender, RoutedEventArgs e)
    {
        SldTaskbarOffset.Value = 0;
    }

    private void CmbTaskbarStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbTaskbarStyle.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<TaskbarVisualStyle>(tag, out var style))
        {
            _settings.TaskbarStyle = style;
            _saveSettings();
            _applySettings();
        }
    }

    private void CmbTaskbarAlign_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbTaskbarAlign.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _settings.TaskbarAlignment = tag == "TaskbarLeft" ? TaskbarAlignmentMode.TaskbarLeft : TaskbarAlignmentMode.TrayLeft;
            _saveSettings();
            _applySettings();
        }
    }

    private void SyncNetworkAdapterCombo()
    {
        CmbNetworkAdapter.Items.Clear();
        CmbNetworkAdapter.Items.Add(new ComboBoxItem { Content = "自动聚合全部物理网卡（推荐）", Tag = string.Empty });
        int selectedIdx = 0;

        foreach (var nicName in _getAdapters())
        {
            var idx = CmbNetworkAdapter.Items.Add(new ComboBoxItem { Content = nicName, Tag = nicName });
            if (!string.IsNullOrEmpty(_settings.PreferredNetworkAdapter) &&
                nicName.Equals(_settings.PreferredNetworkAdapter, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = idx;
            }
        }
        CmbNetworkAdapter.SelectedIndex = selectedIdx;
    }

    private void CmbNetworkAdapter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbNetworkAdapter.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _settings.PreferredNetworkAdapter = tag;
            _saveSettings();
            _applySettings();
        }
    }

    private static void SelectComboByIntTag(System.Windows.Controls.ComboBox combo, int value, int fallbackIdx)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int tag) && tag == value)
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        combo.SelectedIndex = fallbackIdx;
    }

    private void AlertThreshold_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbRamAlert.SelectedItem is ComboBoxItem ramItem && int.TryParse(ramItem.Tag?.ToString(), out int ramPct))
            _settings.RamAlertPercent = ramPct;
        if (CmbProxyQuota.SelectedItem is ComboBoxItem quotaItem && int.TryParse(quotaItem.Tag?.ToString(), out int quotaMb))
            _settings.DailyProxyQuotaMB = quotaMb;

        _saveSettings();
    }

    private void CmbRefreshRate_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _loadingSettingsUi) return;
        if (CmbRefreshRate.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int ms))
        {
            _settings.RefreshIntervalMs = ms;
            _saveSettings();
            _applySettings();
        }
    }

    private void BtnAutoStart_Click(object sender, RoutedEventArgs e)
    {
        _suppressAutoHide = true;
        try
        {
            bool currentlyEnabled = StartupTaskService.IsAutoStartTaskRegistered();
            var (ok, msg) = StartupTaskService.SetAutoStartTask(!currentlyEnabled);
            _settings.AutoStartElevated = StartupTaskService.IsAutoStartTaskRegistered();
            _saveSettings();
            SyncSettingsUi();
            System.Windows.MessageBox.Show(msg, "PrismMonitor", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            _suppressAutoHide = false;
        }
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.DashboardPinned = !_settings.DashboardPinned;
        UpdatePinButtonUi();
        _saveSettings();
    }

    private void BtnOpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AppVersionInfo.GitHubUrl) { UseShellExecute = true });
        }
        catch
        {
            // Ignore
        }
    }

    private void ElevateButton_Click(object sender, RoutedEventArgs e)
    {
        StartupTaskService.RelaunchAsAdmin();
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        _toggleTheme();
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D1:
                case Key.NumPad1:
                    TabOverview.IsChecked = true;
                    e.Handled = true;
                    break;
                case Key.D2:
                case Key.NumPad2:
                    TabNetwork.IsChecked = true;
                    e.Handled = true;
                    break;
                case Key.D3:
                case Key.NumPad3:
                    TabCompute.IsChecked = true;
                    e.Handled = true;
                    break;
                case Key.D4:
                case Key.NumPad4:
                    TabHardware.IsChecked = true;
                    e.Handled = true;
                    break;
                case Key.F:
                    if (PanelNetwork.Visibility == Visibility.Visible)
                        NetSearchBox.Focus();
                    else if (PanelCompute.Visibility == Visibility.Visible)
                        ComputeSearchBox.Focus();
                    e.Handled = true;
                    break;
                case Key.P:
                    PinButton_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
            }
        }
    }
}
