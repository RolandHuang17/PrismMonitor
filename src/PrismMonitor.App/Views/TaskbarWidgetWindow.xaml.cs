using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;
using MediaColor = System.Windows.Media.Color;

namespace PrismMonitor.App.Views;

public partial class TaskbarWidgetWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _saveSettings;
    private readonly Action _quitApp;

    public TaskbarWidgetWindow(
        AppSettings settings,
        Action openDashboard,
        Action saveSettings,
        Action quitApp)
    {
        InitializeComponent();
        _settings = settings;
        _openDashboard = openDashboard;
        _saveSettings = saveSettings;
        _quitApp = quitApp;

        Loaded += (_, _) =>
        {
            BuildContextMenu();
            SyncTaskbarContrast();
        };
    }

    public void SyncTaskbarContrast()
    {
        bool isLightTaskbar = StartupTaskService.IsSystemTaskbarLightTheme();
        var primaryColor = isLightTaskbar ? MediaColor.FromRgb(15, 23, 42) : MediaColor.FromRgb(243, 246, 252);
        var brush = new SolidColorBrush(primaryColor);
        brush.Freeze();

        TbDirectText.Foreground = brush;
        TbProxyText.Foreground = brush;
        TbCpuText.Foreground = brush;
        TbGpuText.Foreground = brush;
        TbRamText.Foreground = brush;
        TbExtraText.Foreground = brush;
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        TbDirectText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)} ↑{Formatters.FormatSpeedCompact(snap.Network.DirectUpBps)}";
        TbProxyText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)} ↑{Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps)}";

        string cpuTemp = snap.Hardware.CpuTempC.HasValue ? $"{snap.Hardware.CpuTempC.Value:0}°" : "--°";
        TbCpuText.Text = $"{snap.Hardware.CpuUsagePercent:0}% {cpuTemp}";

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        string gpuLoad = dGpu != null ? $"{dGpu.UsagePercent:0}%" : "--%";
        string gpuTemp = dGpu?.TempC.HasValue == true ? $"{dGpu.TempC.Value:0}°" : "--°";
        TbGpuText.Text = $"{gpuLoad} {gpuTemp}";

        TbRamText.Text = $"{snap.Hardware.RamUsagePercent:0}%";

        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            TbExtraLabel.Text = "FPS ";
            TbExtraText.Text = $"{snap.Fps.CurrentFps:0}";
        }
        else
        {
            var maxDiskTemp = snap.Hardware.Disks.Where(d => d.TempC.HasValue).Select(d => d.TempC!.Value).DefaultIfEmpty(0).Max();
            TbExtraLabel.Text = "SSD ";
            TbExtraText.Text = maxDiskTemp > 0 ? $"{maxDiskTemp:0}°C" : "--°C";
        }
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
        };
        alignLeft.Click += (_, _) =>
        {
            _settings.TaskbarAlignment = TaskbarAlignmentMode.TaskbarLeft;
            alignTrayLeft.IsChecked = false;
            alignLeft.IsChecked = true;
            _saveSettings();
        };

        var hideItem = new MenuItem { Header = "隐藏任务栏监控" };
        hideItem.Click += (_, _) =>
        {
            _settings.ShowTaskbarWidget = false;
            Hide();
            _saveSettings();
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
