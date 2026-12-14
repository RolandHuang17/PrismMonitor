using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;

namespace PrismMonitor.App.Views;

public partial class TaskbarWidgetWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _saveSettings;
    private readonly Action _applySettings;
    private readonly Action _quitApp;
    private MediaBrush _defaultTextBrush = System.Windows.Media.Brushes.White;
    private MediaBrush _hoverBgBrush = System.Windows.Media.Brushes.Transparent;
    private MediaBrush _idleBgBrush = System.Windows.Media.Brushes.Transparent;

    public double DesiredWidthDip { get; private set; } = 344;

    public TaskbarWidgetWindow(
        AppSettings settings,
        Action openDashboard,
        Action saveSettings,
        Action applySettings,
        Action quitApp)
    {
        InitializeComponent();
        _settings = settings;
        _openDashboard = openDashboard;
        _saveSettings = saveSettings;
        _applySettings = applySettings;
        _quitApp = quitApp;

        var idle = new SolidColorBrush(MediaColor.FromArgb(1, 0, 0, 0));
        idle.Freeze();
        _idleBgBrush = idle;
        RootBorder.Background = _idleBgBrush;

        Loaded += (_, _) =>
        {
            BuildContextMenu();
            SyncTaskbarContrast();
            ApplyColumnVisibility();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        };

        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        };
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(SyncTaskbarContrast);
    }

    public void SyncTaskbarContrast()
    {
        bool isLightTaskbar = StartupTaskService.IsSystemTaskbarLightTheme();
        var primaryColor = isLightTaskbar ? MediaColor.FromRgb(15, 23, 42) : MediaColor.FromRgb(243, 246, 252);
        var brush = new SolidColorBrush(primaryColor);
        brush.Freeze();
        _defaultTextBrush = brush;

        var hoverColor = isLightTaskbar ? MediaColor.FromArgb(24, 15, 23, 42) : MediaColor.FromArgb(30, 255, 255, 255);
        var hBrush = new SolidColorBrush(hoverColor);
        hBrush.Freeze();
        _hoverBgBrush = hBrush;

        TbDirectDownText.Foreground = brush;
        TbDirectUpText.Foreground = brush;
        TbProxyDownText.Foreground = brush;
        TbProxyUpText.Foreground = brush;
        TbCpuLoadText.Foreground = brush;
        TbCpuTempText.Foreground = brush;
        TbGpuLoadText.Foreground = brush;
        TbGpuTempText.Foreground = brush;
        TbRamText.Foreground = brush;
        TbExtraText.Foreground = brush;
    }

    public void ApplyColumnVisibility()
    {
        bool showNet = _settings.TbShowNetwork;
        bool showCpu = _settings.TbShowCpu;
        bool showGpu = _settings.TbShowGpu;
        bool showCompute = showCpu || showGpu;
        bool showRam = _settings.TbShowRam;
        bool showDiskFps = _settings.TbShowDiskOrFps;
        bool showExtra = showRam || showDiskFps;

        ColNet.Visibility = showNet ? Visibility.Visible : Visibility.Collapsed;
        RowCpu.Visibility = showCpu ? Visibility.Visible : Visibility.Collapsed;
        RowGpu.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
        ColCompute.Visibility = showCompute ? Visibility.Visible : Visibility.Collapsed;

        RowRam.Visibility = showRam ? Visibility.Visible : Visibility.Collapsed;
        RowDiskFps.Visibility = showDiskFps ? Visibility.Visible : Visibility.Collapsed;
        ColExtra.Visibility = showExtra ? Visibility.Visible : Visibility.Collapsed;

        double totalW = 16; // Border horizontal padding (8 + 8)
        int visibleCols = 0;
        if (showNet) { totalW += 130; visibleCols++; }
        if (showCompute) { totalW += 102; visibleCols++; }
        if (showExtra) { totalW += 76; visibleCols++; }
        if (visibleCols > 1) totalW += (visibleCols - 1) * 10;

        ColNet.Margin = (showCompute || showExtra) ? new Thickness(0, 0, 10, 0) : new Thickness(0);
        ColCompute.Margin = showExtra ? new Thickness(0, 0, 10, 0) : new Thickness(0);

        DesiredWidthDip = Math.Max(80, totalW);
        Width = DesiredWidthDip;
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        TbDirectDownText.Text = Formatters.FormatSpeedCompact(snap.Network.DirectDownBps);
        TbDirectUpText.Text = Formatters.FormatSpeedCompact(snap.Network.DirectUpBps);
        TbProxyDownText.Text = Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps);
        TbProxyUpText.Text = Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps);

        TbCpuLoadText.Text = $"{snap.Hardware.CpuUsagePercent:0}%";
        TbCpuLoadText.Foreground = GetTaskbarLoadBrush(snap.Hardware.CpuUsagePercent, 70, 90);
        TbCpuTempText.Text = snap.Hardware.CpuTempC.HasValue ? $"{snap.Hardware.CpuTempC.Value:0}°C" : "--°C";
        TbCpuTempText.Foreground = GetTaskbarTempBrush(snap.Hardware.CpuTempC);

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        double gpuPct = dGpu?.UsagePercent ?? 0;
        TbGpuLoadText.Text = dGpu != null ? $"{gpuPct:0}%" : "--%";
        TbGpuLoadText.Foreground = GetTaskbarLoadBrush(gpuPct, 80, 95);
        TbGpuTempText.Text = dGpu?.TempC.HasValue == true ? $"{dGpu.TempC.Value:0}°C" : "--°C";
        TbGpuTempText.Foreground = GetTaskbarTempBrush(dGpu?.TempC);

        TbRamText.Text = $"{snap.Hardware.RamUsagePercent:0}%";
        TbRamText.Foreground = GetTaskbarLoadBrush(snap.Hardware.RamUsagePercent, 75, 90);

        var maxDiskTemp = snap.Hardware.Disks.Where(d => d.TempC.HasValue).Select(d => d.TempC!.Value).DefaultIfEmpty(0).Max();
        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            TbExtraLabel.Text = "FPS";
            TbExtraText.Text = $"{snap.Fps.CurrentFps:0}";
            TbExtraText.Foreground = _defaultTextBrush;
        }
        else
        {
            TbExtraLabel.Text = "SSD";
            TbExtraText.Text = maxDiskTemp > 0 ? $"{maxDiskTemp:0}°C" : "--°C";
            TbExtraText.Foreground = GetTaskbarTempBrush(maxDiskTemp > 0 ? maxDiskTemp : null);
        }

        string diskTip = snap.Hardware.Disks.Count > 0
            ? string.Join(" | ", snap.Hardware.Disks.Select(d => $"{d.Name}: {Formatters.FormatTemp(d.TempC)}"))
            : "SSD 温度未读出";
        string batTip = snap.Hardware.Battery.HasBattery
            ? $"\n电池状态: {snap.Hardware.Battery.ChargePercent}% ({(snap.Hardware.Battery.IsCharging ? "充电中" : snap.Hardware.Battery.IsPluggedIn ? "已接电源" : "电池供电")}" +
              (snap.Hardware.Battery.PowerRateW.HasValue ? $" {snap.Hardware.Battery.PowerRateW.Value:+0.0;-0.0;0.0}W" : string.Empty) + ")"
            : string.Empty;
        RootBorder.ToolTip = $"PrismMonitor {AppVersionInfo.DisplayVersion} · 点击展开仪表盘\n" +
                             $"今日累计: 直连 {Formatters.FormatBytes(snap.Network.TodayDirectBytes)} | 梯子 {Formatters.FormatBytes(snap.Network.TodayProxyBytes)}\n" +
                             $"磁盘读写: 读 {Formatters.FormatSpeed(snap.Hardware.TotalDiskReadBps)} / 写 {Formatters.FormatSpeed(snap.Hardware.TotalDiskWriteBps)}\n" +
                             $"{diskTip}{batTip}";
    }

    private MediaBrush GetTaskbarTempBrush(double? tempC)
    {
        if (tempC.HasValue && tempC.Value >= 75.0)
            return MetricColors.GetTempBrush(tempC, "TextPrimaryBrush");
        return _defaultTextBrush;
    }

    private MediaBrush GetTaskbarLoadBrush(double percent, double warnThreshold, double critThreshold)
    {
        if (percent >= warnThreshold)
            return MetricColors.GetLoadBrush(percent, warnThreshold, critThreshold, "TextPrimaryBrush");
        return _defaultTextBrush;
    }

    private void Root_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RootBorder.Background = _hoverBgBrush;
    }

    private void Root_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RootBorder.Background = _idleBgBrush;
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _openDashboard();
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();

        var openItem = new MenuItem { Header = "打开详情仪表盘" };
        openItem.Click += (_, _) => _openDashboard();

        var alignTrayLeft = new MenuItem
        {
            Header = "停靠在系统托盘左侧",
            IsCheckable = true,
            IsChecked = _settings.TaskbarAlignment == TaskbarAlignmentMode.TrayLeft
        };
        var alignLeft = new MenuItem
        {
            Header = "停靠在任务栏最左侧",
            IsCheckable = true,
            IsChecked = _settings.TaskbarAlignment == TaskbarAlignmentMode.TaskbarLeft
        };

        alignTrayLeft.Click += (_, _) =>
        {
            _settings.TaskbarAlignment = TaskbarAlignmentMode.TrayLeft;
            alignTrayLeft.IsChecked = true;
            alignLeft.IsChecked = false;
            _saveSettings();
            _applySettings();
        };
        alignLeft.Click += (_, _) =>
        {
            _settings.TaskbarAlignment = TaskbarAlignmentMode.TaskbarLeft;
            alignTrayLeft.IsChecked = false;
            alignLeft.IsChecked = true;
            _saveSettings();
            _applySettings();
        };

        var hideItem = new MenuItem { Header = "隐藏任务栏监控" };
        hideItem.Click += (_, _) =>
        {
            _settings.ShowTaskbarWidget = false;
            Hide();
            _saveSettings();
            _applySettings();
        };

        var quitItem = new MenuItem { Header = "退出 PrismMonitor" };
        quitItem.Click += (_, _) => _quitApp();

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(alignTrayLeft);
        menu.Items.Add(alignLeft);
        menu.Items.Add(hideItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);

        ContextMenu = menu;
    }
}
