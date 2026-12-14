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

        TbDirectText.Foreground = brush;
        TbProxyText.Foreground = brush;
        TbCpuText.Foreground = brush;
        TbGpuText.Foreground = brush;
        TbRamText.Foreground = brush;
        TbExtraText.Foreground = brush;
    }

    public void ApplyColumnVisibility()
    {
        ColNet.Visibility = _settings.TbShowNetwork ? Visibility.Visible : Visibility.Collapsed;
        RowCpu.Visibility = _settings.TbShowCpu ? Visibility.Visible : Visibility.Collapsed;
        RowGpu.Visibility = _settings.TbShowGpu ? Visibility.Visible : Visibility.Collapsed;
        ColCompute.Visibility = (_settings.TbShowCpu || _settings.TbShowGpu) ? Visibility.Visible : Visibility.Collapsed;

        RowRam.Visibility = _settings.TbShowRam ? Visibility.Visible : Visibility.Collapsed;
        RowDiskFps.Visibility = _settings.TbShowDiskOrFps ? Visibility.Visible : Visibility.Collapsed;
        ColExtra.Visibility = (_settings.TbShowRam || _settings.TbShowDiskOrFps) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        TbDirectText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps),5} ↑{Formatters.FormatSpeedCompact(snap.Network.DirectUpBps),5}";
        TbProxyText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps),5} ↑{Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps),5}";

        string cpuTemp = snap.Hardware.CpuTempC.HasValue ? $"{snap.Hardware.CpuTempC.Value:0}°" : "--°";
        TbCpuText.Text = $"{snap.Hardware.CpuUsagePercent,3:0}% {cpuTemp,3}";
        TbCpuText.Foreground = GetTaskbarTempBrush(snap.Hardware.CpuTempC);

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        string gpuLoad = dGpu != null ? $"{dGpu.UsagePercent,3:0}%" : "--%";
        string gpuTemp = dGpu?.TempC.HasValue == true ? $"{dGpu.TempC.Value:0}°" : "--°";
        TbGpuText.Text = $"{gpuLoad} {gpuTemp,3}";
        TbGpuText.Foreground = GetTaskbarTempBrush(dGpu?.TempC);

        TbRamText.Text = $"{snap.Hardware.RamUsagePercent,3:0}%";

        var maxDiskTemp = snap.Hardware.Disks.Where(d => d.TempC.HasValue).Select(d => d.TempC!.Value).DefaultIfEmpty(0).Max();
        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            TbExtraLabel.Text = "FPS ";
            TbExtraText.Text = $"{snap.Fps.CurrentFps:0}";
            TbExtraText.Foreground = _defaultTextBrush;
        }
        else
        {
            TbExtraLabel.Text = "SSD ";
            TbExtraText.Text = maxDiskTemp > 0 ? $"{maxDiskTemp:0}°C" : "--°C";
            TbExtraText.Foreground = GetTaskbarTempBrush(maxDiskTemp > 0 ? maxDiskTemp : null);
        }

        // Rich tooltip for hover inspection
        string diskTip = snap.Hardware.Disks.Count > 0
            ? string.Join(" | ", snap.Hardware.Disks.Select(d => $"{d.Name}: {Formatters.FormatTemp(d.TempC)}"))
            : "SSD 温度未读出";
        RootBorder.ToolTip = $"PrismMonitor · 点击展开仪表盘\n" +
                             $"今日累计: 直连 {Formatters.FormatBytes(snap.Network.TodayDirectBytes)} | 梯子 {Formatters.FormatBytes(snap.Network.TodayProxyBytes)}\n" +
                             $"磁盘读写: 读 {Formatters.FormatSpeed(snap.Hardware.TotalDiskReadBps)} / 写 {Formatters.FormatSpeed(snap.Hardware.TotalDiskWriteBps)}\n" +
                             $"{diskTip}";
    }

    private MediaBrush GetTaskbarTempBrush(double? tempC)
    {
        if (tempC.HasValue && tempC.Value >= 75.0)
            return MetricColors.GetTempBrush(tempC, "TextPrimaryBrush");
        return _defaultTextBrush;
    }

    private void Root_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RootBorder.Background = _hoverBgBrush;
    }

    private void Root_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RootBorder.Background = new SolidColorBrush(MediaColor.FromArgb(1, 0, 0, 0));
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
