using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.Views;

public partial class FloatingPillWindow : Window
{
    private enum DockEdge
    {
        None,
        Top,
        Left,
        Right
    }

    private readonly AppSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _saveSettings;
    private readonly Action _toggleTheme;
    private readonly Action _quitApp;
    private readonly DispatcherTimer _edgeHideTimer;

    private bool _isEdgeCollapsed;
    private DockEdge _collapsedEdge = DockEdge.None;
    private double _expandedLeft;
    private double _expandedTop;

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

        _edgeHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1200)
        };
        _edgeHideTimer.Tick += (_, _) =>
        {
            _edgeHideTimer.Stop();
            TryCollapseToEdge();
        };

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

        bool compact = _settings.PillCompactMode;
        var labelVis = compact ? Visibility.Collapsed : Visibility.Visible;
        LblDirect.Visibility = labelVis;
        LblProxy.Visibility = labelVis;
        LblCpu.Visibility = labelVis;
        LblGpu.Visibility = labelVis;
        SepRam.Visibility = labelVis;
        RamPanel.Visibility = labelVis;

        if (!_settings.PillAutoHideOnEdge || _settings.PillClickThrough)
        {
            ExpandFromEdge();
        }
        else if (!IsMouseOver && DetectDockEdge() != DockEdge.None)
        {
            _edgeHideTimer.Stop();
            _edgeHideTimer.Start();
        }
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        DirectDownText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)}";
        DirectUpText.Text = $"↑{Formatters.FormatSpeedCompact(snap.Network.DirectUpBps)}";
        ProxyDownText.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)}";
        ProxyUpText.Text = $"↑{Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps)}";

        CpuText.Text = Formatters.FormatPercent(snap.Hardware.CpuUsagePercent);
        CpuText.Foreground = MetricColors.GetLoadBrush(snap.Hardware.CpuUsagePercent, 70, 90, "CpuBrush");
        CpuTempText.Text = snap.Hardware.CpuTempC.HasValue ? Formatters.FormatTemp(snap.Hardware.CpuTempC) : string.Empty;
        CpuTempText.Foreground = MetricColors.GetTempBrush(snap.Hardware.CpuTempC, "TextSecondaryBrush");

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        double gpuPct = dGpu?.UsagePercent ?? 0;
        GpuText.Text = dGpu != null ? Formatters.FormatPercent(gpuPct) : "--%";
        GpuText.Foreground = MetricColors.GetLoadBrush(gpuPct, 80, 95, "GpuBrush");
        GpuTempText.Text = dGpu?.TempC.HasValue == true ? Formatters.FormatTemp(dGpu.TempC) : string.Empty;
        GpuTempText.Foreground = MetricColors.GetTempBrush(dGpu?.TempC, "TextSecondaryBrush");

        RamText.Text = Formatters.FormatPercent(snap.Hardware.RamUsagePercent);
        RamText.Foreground = MetricColors.GetLoadBrush(snap.Hardware.RamUsagePercent, 75, 90, "RamBrush");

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

    private DockEdge DetectDockEdge()
    {
        var wa = SystemParameters.WorkArea;
        if (Top <= wa.Top + 10) return DockEdge.Top;
        if (Left <= wa.Left + 10) return DockEdge.Left;
        if (Left + ActualWidth >= wa.Right - 10) return DockEdge.Right;
        return DockEdge.None;
    }

    private void TryCollapseToEdge()
    {
        if (_isEdgeCollapsed || !_settings.PillAutoHideOnEdge || _settings.PillClickThrough) return;
        if (ContextMenu?.IsOpen == true || IsMouseOver) return;

        var edge = DetectDockEdge();
        if (edge == DockEdge.None) return;

        _expandedLeft = Left;
        _expandedTop = Top;
        _collapsedEdge = edge;
        _isEdgeCollapsed = true;

        var wa = SystemParameters.WorkArea;
        if (edge == DockEdge.Top)
        {
            PillHandleBorder.Width = 84;
            PillHandleBorder.Height = 6;
            PillBorder.Visibility = Visibility.Collapsed;
            PillHandleBorder.Visibility = Visibility.Visible;
            Left = Math.Clamp(_expandedLeft + Math.Max(0, (ActualWidth - 92) / 2.0), wa.Left + 8, wa.Right - 100);
            Top = wa.Top + 1;
        }
        else if (edge == DockEdge.Left)
        {
            PillHandleBorder.Width = 6;
            PillHandleBorder.Height = 52;
            PillBorder.Visibility = Visibility.Collapsed;
            PillHandleBorder.Visibility = Visibility.Visible;
            Left = wa.Left + 1;
            Top = _expandedTop;
        }
        else if (edge == DockEdge.Right)
        {
            PillHandleBorder.Width = 6;
            PillHandleBorder.Height = 52;
            PillBorder.Visibility = Visibility.Collapsed;
            PillHandleBorder.Visibility = Visibility.Visible;
            Left = wa.Right - 15;
            Top = _expandedTop;
        }
    }

    private void ExpandFromEdge()
    {
        _edgeHideTimer.Stop();
        if (!_isEdgeCollapsed) return;

        _isEdgeCollapsed = false;
        PillHandleBorder.Visibility = Visibility.Collapsed;
        PillBorder.Visibility = Visibility.Visible;

        var wa = SystemParameters.WorkArea;
        Left = Math.Clamp(_expandedLeft, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - 220));
        Top = Math.Clamp(_expandedTop, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - 44));
        _collapsedEdge = DockEdge.None;
    }

    private void Root_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ExpandFromEdge();
    }

    private void Root_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_settings.PillAutoHideOnEdge || _settings.PillClickThrough || ContextMenu?.IsOpen == true) return;
        if (DetectDockEdge() != DockEdge.None)
        {
            _edgeHideTimer.Stop();
            _edgeHideTimer.Start();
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
        if (_isEdgeCollapsed)
        {
            ExpandFromEdge();
            return;
        }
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

        var compactItem = new MenuItem { Header = "极简紧凑模式", IsCheckable = true, IsChecked = _settings.PillCompactMode };
        compactItem.Click += (_, _) =>
        {
            _settings.PillCompactMode = compactItem.IsChecked;
            ApplyOverlayFlags();
            _saveSettings();
        };

        var autoHideItem = new MenuItem { Header = "贴边自动收起", IsCheckable = true, IsChecked = _settings.PillAutoHideOnEdge };
        autoHideItem.Click += (_, _) =>
        {
            _settings.PillAutoHideOnEdge = autoHideItem.IsChecked;
            ApplyOverlayFlags();
            _saveSettings();
        };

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

        menu.Opened += (_, _) =>
        {
            _edgeHideTimer.Stop();
            compactItem.IsChecked = _settings.PillCompactMode;
            autoHideItem.IsChecked = _settings.PillAutoHideOnEdge;
            lockItem.IsChecked = _settings.PillLocked;
            clickThroughItem.IsChecked = _settings.PillClickThrough;
        };

        var themeItem = new MenuItem { Header = "切换主题皮肤" };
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
        menu.Items.Add(compactItem);
        menu.Items.Add(autoHideItem);
        menu.Items.Add(lockItem);
        menu.Items.Add(clickThroughItem);
        menu.Items.Add(themeItem);
        menu.Items.Add(hideItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);

        ContextMenu = menu;
    }
}
