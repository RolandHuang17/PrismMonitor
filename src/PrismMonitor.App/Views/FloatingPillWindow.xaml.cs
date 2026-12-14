using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.Views;

public partial class FloatingPillWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _saveSettings;
    private readonly Action _toggleTheme;
    private readonly Action _quitApp;

    public FloatingPillWindow(
        AppSettings settings,
        Action openDashboard,
        Action saveSettings,
        Action toggleTheme,
        Action quitApp)
    {
        InitializeComponent();
        _settings = settings;
        _openDashboard = openDashboard;
        _saveSettings = saveSettings;
        _toggleTheme = toggleTheme;
        _quitApp = quitApp;

        Loaded += (_, _) =>
        {
            ApplyPositionFromSettings();
            ApplyOverlayFlags();
            BuildContextMenu();
        };
    }

    public void ApplyOverlayFlags()
    {
        PillBorder.Opacity = _settings.PillOpacity;
        WindowInteropEx.ConfigureOverlayWindow(this, _settings.PillClickThrough);
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        DirectDownText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)}";
        DirectUpText.Text = $"↑{Formatters.FormatSpeedCompact(snap.Network.DirectUpBps)}";
        ProxyDownText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)}";
        ProxyUpText.Text = $"↑{Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps)}";

        CpuText.Text = Formatters.FormatPercent(snap.Hardware.CpuUsagePercent);
        CpuTempText.Text = snap.Hardware.CpuTempC.HasValue ? Formatters.FormatTemp(snap.Hardware.CpuTempC) : string.Empty;
        CpuTempText.Foreground = MetricColors.GetTempBrush(snap.Hardware.CpuTempC, "TextSecondaryBrush");

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        GpuText.Text = dGpu != null ? Formatters.FormatPercent(dGpu.UsagePercent) : "--%";
        GpuTempText.Text = dGpu?.TempC.HasValue == true ? Formatters.FormatTemp(dGpu.TempC) : string.Empty;
        GpuTempText.Foreground = MetricColors.GetTempBrush(dGpu?.TempC, "TextSecondaryBrush");

        RamText.Text = Formatters.FormatPercent(snap.Hardware.RamUsagePercent);

        var maxDiskTemp = snap.Hardware.Disks.Where(d => d.TempC.HasValue).Select(d => d.TempC!.Value).DefaultIfEmpty(0).Max();
        DiskTempText.Text = maxDiskTemp > 0 ? $"SSD {maxDiskTemp:0}°C" : string.Empty;
        DiskTempText.Foreground = MetricColors.GetTempBrush(maxDiskTemp > 0 ? maxDiskTemp : null, "TextSecondaryBrush");

        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            FpsPanel.Visibility = Visibility.Visible;
            FpsText.Text = $"{snap.Fps.CurrentFps:0} FPS";
        }
        else
        {
            FpsPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyPositionFromSettings()
    {
        var workArea = SystemParameters.WorkArea;
        if (double.IsNaN(_settings.PillLeft) || _settings.PillLeft < workArea.Left - 50 || _settings.PillLeft > workArea.Right - 60)
        {
            Left = workArea.Left + Math.Max(20, (workArea.Width - ActualWidth) / 2);
            Top = workArea.Top + 14;
        }
        else
        {
            Left = _settings.PillLeft;
            Top = Math.Clamp(_settings.PillTop, workArea.Top, workArea.Bottom - 40);
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInsideButton(d)) return;
        if (_settings.PillLocked) return;

        try
        {
            DragMove();
            SnapToEdges();
            _settings.PillLeft = Left;
            _settings.PillTop = Top;
            _saveSettings();
        }
        catch
        {
            // Ignore drag interruptions
        }
    }

    private static bool IsInsideButton(DependencyObject obj)
    {
        while (obj != null)
        {
            if (obj is System.Windows.Controls.Button) return true;
            obj = System.Windows.Media.VisualTreeHelper.GetParent(obj);
        }
        return false;
    }

    private void SnapToEdges()
    {
        var wa = SystemParameters.WorkArea;
        const double snapThreshold = 18;
        if (Math.Abs(Left - wa.Left) < snapThreshold) Left = wa.Left + 6;
        if (Math.Abs(Left + ActualWidth - wa.Right) < snapThreshold) Left = wa.Right - ActualWidth - 6;
        if (Math.Abs(Top - wa.Top) < snapThreshold) Top = wa.Top + 6;
        if (Math.Abs(Top + ActualHeight - wa.Bottom) < snapThreshold) Top = wa.Bottom - ActualHeight - 6;
    }

    private void Root_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        _openDashboard();
    }

    private void ExpandButton_Click(object sender, RoutedEventArgs e)
    {
        _openDashboard();
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();

        var openItem = new MenuItem { Header = "打开详情仪表盘" };
        openItem.Click += (_, _) => _openDashboard();

        var lockItem = new MenuItem { Header = "锁定胶囊位置", IsCheckable = true, IsChecked = _settings.PillLocked };
        lockItem.Click += (_, _) =>
        {
            _settings.PillLocked = lockItem.IsChecked;
            _saveSettings();
        };

        var clickThroughItem = new MenuItem { Header = "鼠标穿透（可从托盘关闭）", IsCheckable = true, IsChecked = _settings.PillClickThrough };
        clickThroughItem.Click += (_, _) =>
        {
            _settings.PillClickThrough = clickThroughItem.IsChecked;
            ApplyOverlayFlags();
            _saveSettings();
        };

        var themeItem = new MenuItem { Header = "切换深色/浅色主题" };
        themeItem.Click += (_, _) => _toggleTheme();

        var hideItem = new MenuItem { Header = "隐藏悬浮胶囊" };
        hideItem.Click += (_, _) =>
        {
            _settings.ShowFloatingPill = false;
            Hide();
            _saveSettings();
        };

        var quitItem = new MenuItem { Header = "退出 PrismMonitor" };
        quitItem.Click += (_, _) => _quitApp();

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(lockItem);
        menu.Items.Add(clickThroughItem);
        menu.Items.Add(themeItem);
        menu.Items.Add(hideItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);

        ContextMenu = menu;
    }
}
