using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PrismMonitor.App.Services;
using PrismMonitor.App.ViewModels;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.Views;

public partial class DashboardFlyoutWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action _applySettings;
    private readonly Action _toggleTheme;

    private TelemetrySnapshot _latest = new();
    private string? _selectedNetProcessKey;
    private bool _loadingSettingsUi;

    public DashboardFlyoutWindow(
        AppSettings settings,
        Action saveSettings,
        Action applySettings,
        Action toggleTheme)
    {
        InitializeComponent();
        _settings = settings;
        _saveSettings = saveSettings;
        _applySettings = applySettings;
        _toggleTheme = toggleTheme;

        Loaded += (_, _) =>
        {
            WindowInteropEx.ApplyWin11RoundedCorners(this);
            SyncSettingsUi();
        };
    }

    public void SyncSettingsUi()
    {
        _loadingSettingsUi = true;
        try
        {
            ChkShowPill.IsChecked = _settings.ShowFloatingPill;
            ChkShowTaskbar.IsChecked = _settings.ShowTaskbarWidget;
            ChkLockPill.IsChecked = _settings.PillLocked;
            ChkClickThrough.IsChecked = _settings.PillClickThrough;

            CmbTaskbarAlign.SelectedIndex = _settings.TaskbarAlignment == TaskbarAlignmentMode.TaskbarLeft ? 1 : 0;
            CmbRefreshRate.SelectedIndex = _settings.RefreshIntervalMs switch
            {
                <= 600 => 0,
                >= 1800 => 2,
                _ => 1
            };

            bool isAdmin = StartupTaskService.IsElevated();
            ElevateButton.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
            BtnElevateSettings.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

            bool autoStart = StartupTaskService.IsAutoStartTaskRegistered();
            BtnAutoStart.Content = autoStart ? "✓ 已开启高权限无弹窗开机自启（点击关闭）" : "配置高权限无弹窗开机自启 (计划任务)";
        }
        finally
        {
            _loadingSettingsUi = false;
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

        SyncSettingsUi();
        Show();
        Activate();
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        _latest = snap;
        if (!IsVisible) return;

        // Header badges
        if (snap.Network.MihomoConnected)
        {
            string mode = snap.Network.IsTunModeActive ? "TUN 模式" : "系统代理";
            ClashBadgeText.Text = $"Clash Verge 已连接 · {snap.Network.MihomoVersion} · {mode}";
        }
        else
        {
            ClashBadgeText.Text = "Clash Verge 未连接（仅常规网卡）";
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

        long sessDirect = snap.Network.SessionDirectDownBytes + snap.Network.SessionDirectUpBytes;
        long sessProxy = snap.Network.SessionProxyDownBytes + snap.Network.SessionProxyUpBytes;
        OvNetSession.Text = $"本次会话累计 · 直连 {Formatters.FormatBytes(sessDirect)} | 梯子 {Formatters.FormatBytes(sessProxy)}";

        // CPU
        OvCpuName.Text = string.IsNullOrEmpty(snap.Hardware.CpuName) ? "Processor" : snap.Hardware.CpuName;
        OvCpuLoad.Text = $"{snap.Hardware.CpuUsagePercent:0.0}%";
        OvCpuTemp.Text = Formatters.FormatTemp(snap.Hardware.CpuTempC);
        OvCpuPower.Text = snap.Hardware.CpuPackagePowerW.HasValue ? $"{snap.Hardware.CpuPackagePowerW.Value:0.0} W" : string.Empty;
        CpuSparkline.PrimaryValues = snap.History.CpuSeries;
        CpuSparkline.SecondaryValues = snap.History.CpuTempSeries;

        // GPU
        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        if (dGpu != null)
        {
            OvGpuName.Text = dGpu.Name;
            OvGpuLoad.Text = $"{dGpu.UsagePercent:0}%";
            OvGpuTemp.Text = Formatters.FormatTemp(dGpu.TempC);
            OvGpuVram.Text = dGpu.VramTotalBytes > 0
                ? $"VRAM {Formatters.FormatBytes(dGpu.VramUsedBytes)} / {Formatters.FormatBytes(dGpu.VramTotalBytes)}"
                : $"VRAM {Formatters.FormatBytes(dGpu.VramUsedBytes)}";
            var extraParts = new List<string>();
            if (dGpu.PowerW.HasValue) extraParts.Add($"{dGpu.PowerW.Value:0.0} W");
            if (dGpu.ClockMhz.HasValue) extraParts.Add($"{dGpu.ClockMhz.Value} MHz");
            var iGpu = snap.Hardware.Gpus.FirstOrDefault(g => !g.IsDedicated);
            if (iGpu != null) extraParts.Add($"核显 {iGpu.UsagePercent:0}%");
            OvGpuSub.Text = string.Join(" · ", extraParts);
        }
        GpuSparkline.PrimaryValues = snap.History.GpuSeries;
        GpuSparkline.SecondaryValues = snap.History.GpuTempSeries;

        // RAM + Disk + FPS
        OvRamText.Text = $"内存 {Formatters.FormatBytes(snap.Hardware.RamUsedBytes)} / {Formatters.FormatBytes(snap.Hardware.RamTotalBytes)} ({snap.Hardware.RamUsagePercent:0.0}%)";
        OvRamBar.Value = snap.Hardware.RamUsagePercent;

        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            OvFpsBadge.Text = $"{snap.Fps.CurrentFps:0} FPS";
            OvFpsDetail.Text = $"1% Low {snap.Fps.OnePercentLowFps:0} FPS · {snap.Fps.FrameTimeMs:0.0} ms · {snap.Fps.ForegroundProcessName}";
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

        if (snap.Hardware.Disks.Count > 0)
        {
            OvDiskTemps.Text = string.Join("   |   ",
                snap.Hardware.Disks.Select(d => $"{d.Name}: {Formatters.FormatTemp(d.TempC)}"));
        }
        else
        {
            OvDiskTemps.Text = "未读出硬盘温度（需管理员 + PawnIO 驱动）";
        }

        // Top strips
        var topNet = snap.Processes
            .Where(p => p.TotalNetBps > 1 || p.SessionDirectBytes + p.SessionProxyBytes > 0)
            .OrderByDescending(p => p.TotalNetBps)
            .ThenByDescending(p => p.SessionDirectBytes + p.SessionProxyBytes)
            .Take(3)
            .Select(p => $"{p.Name} (直{Formatters.FormatSpeedCompact(p.DirectDownBps + p.DirectUpBps)} / 梯{Formatters.FormatSpeedCompact(p.ProxyDownBps + p.ProxyUpBps)})");
        OvTopNetProcs.Text = topNet.Any() ? string.Join("  ·  ", topNet) : "暂无活跃流量进程";

        var topRes = snap.Processes
            .OrderByDescending(p => p.CpuPercent + p.GpuPercent)
            .Take(3)
            .Select(p => $"{p.Name} (CPU {p.CpuPercent:0.0}% / 内存 {Formatters.FormatBytes(p.WorkingSetBytes)})");
        OvTopResProcs.Text = topRes.Any() ? string.Join("  ·  ", topRes) : "--";
    }

    private void UpdateNetworkTab(TelemetrySnapshot snap)
    {
        string? selectedNetName = (NetProcessGrid.SelectedItem as NetworkProcessRow)?.Name;
        string search = NetSearchBox.Text.Trim();
        bool onlyProxy = NetFilterProxy.IsChecked == true;
        bool onlyDirect = NetFilterDirect.IsChecked == true;

        var rows = snap.Processes
            .Where(p => p.TotalNetBps > 0.5 || p.SessionDirectBytes > 0 || p.SessionProxyBytes > 0 || p.ActiveProxyConnCount > 0)
            .Where(p => !onlyProxy || p.ProxyDownBps + p.ProxyUpBps > 0.5 || p.SessionProxyBytes > 0)
            .Where(p => !onlyDirect || p.DirectDownBps + p.DirectUpBps > 0.5 || p.SessionDirectBytes > 0)
            .Where(p => string.IsNullOrEmpty(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.TotalNetBps)
            .ThenByDescending(p => p.SessionProxyBytes + p.SessionDirectBytes)
            .Take(100)
            .Select(NetworkProcessRow.From)
            .ToList();

        NetProcessGrid.ItemsSource = rows;
        if (!string.IsNullOrEmpty(selectedNetName))
        {
            NetProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Name.Equals(selectedNetName, StringComparison.OrdinalIgnoreCase));
        }

        var connRows = snap.ActiveProxyConnections
            .Where(c => string.IsNullOrEmpty(_selectedNetProcessKey) ||
                        c.ProcessName.Equals(_selectedNetProcessKey, StringComparison.OrdinalIgnoreCase) ||
                        c.ProcessPath.Equals(_selectedNetProcessKey, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.DownBps + c.UpBps)
            .ThenByDescending(c => c.TotalDownloadBytes + c.TotalUploadBytes)
            .Take(150)
            .Select(ConnectionRow.From)
            .ToList();

        ProxyConnGrid.ItemsSource = connRows;
    }

    private void UpdateComputeTab(TelemetrySnapshot snap)
    {
        int? selectedPid = (ComputeProcessGrid.SelectedItem as ComputeProcessRow)?.Pid;
        string search = ComputeSearchBox.Text.Trim();

        IEnumerable<ProcessTelemetry> q = snap.Processes
            .Where(p => string.IsNullOrEmpty(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));

        if (SortRam.IsChecked == true)
            q = q.OrderByDescending(p => p.WorkingSetBytes);
        else if (SortGpu.IsChecked == true)
            q = q.OrderByDescending(p => p.GpuPercent).ThenByDescending(p => p.GpuDedicatedBytes);
        else if (SortVram.IsChecked == true)
            q = q.OrderByDescending(p => p.GpuDedicatedBytes).ThenByDescending(p => p.GpuPercent);
        else
            q = q.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.WorkingSetBytes);

        var rows = q.Take(120).Select(ComputeProcessRow.From).ToList();
        ComputeProcessGrid.ItemsSource = rows;
        if (selectedPid.HasValue && selectedPid.Value > 0)
        {
            ComputeProcessGrid.SelectedItem = rows.FirstOrDefault(r => r.Pid == selectedPid.Value);
        }
    }

    private void UpdateHardwareTab(TelemetrySnapshot snap)
    {
        HwStatusText.Text = snap.Hardware.SensorStatusMessage;
        SensorsGrid.ItemsSource = snap.Hardware.AllSensors;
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

    private void NetFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) UpdateNetworkTab(_latest);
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

    private void ClearProcFilterBtn_Click(object sender, RoutedEventArgs e)
    {
        _selectedNetProcessKey = null;
        NetProcessGrid.SelectedItem = null;
        ConnHeaderText.Text = "Clash Verge 实时连接明细（点击上方进程可筛选）";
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

    private void SettingCheckbox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        _settings.ShowFloatingPill = ChkShowPill.IsChecked == true;
        _settings.ShowTaskbarWidget = ChkShowTaskbar.IsChecked == true;
        _settings.PillLocked = ChkLockPill.IsChecked == true;
        _settings.PillClickThrough = ChkClickThrough.IsChecked == true;
        _saveSettings();
        _applySettings();
    }

    private void CmbTaskbarAlign_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        if (CmbTaskbarAlign.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _settings.TaskbarAlignment = tag == "TaskbarLeft" ? TaskbarAlignmentMode.TaskbarLeft : TaskbarAlignmentMode.TrayLeft;
            _saveSettings();
            _applySettings();
        }
    }

    private void CmbRefreshRate_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettingsUi) return;
        if (CmbRefreshRate.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int ms))
        {
            _settings.RefreshIntervalMs = ms;
            _saveSettings();
            _applySettings();
        }
    }

    private void BtnAutoStart_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyEnabled = StartupTaskService.IsAutoStartTaskRegistered();
        var (ok, msg) = StartupTaskService.SetAutoStartTask(!currentlyEnabled);
        _settings.AutoStartElevated = StartupTaskService.IsAutoStartTaskRegistered();
        _saveSettings();
        SyncSettingsUi();
        System.Windows.MessageBox.Show(msg, "PrismMonitor", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void BtnInstallPawnIo_Click(object sender, RoutedEventArgs e)
    {
        StartupTaskService.InstallPawnIoViaWinget();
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
        }
    }
}
