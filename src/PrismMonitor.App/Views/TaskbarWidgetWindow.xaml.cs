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
    private MediaBrush _mutedLabelBrush = System.Windows.Media.Brushes.Gray;
    private MediaBrush _hoverBgBrush = System.Windows.Media.Brushes.Transparent;
    private MediaBrush _hoverBorderBrush = System.Windows.Media.Brushes.Transparent;
    private MediaBrush _idleBgBrush = System.Windows.Media.Brushes.Transparent;

    public double DesiredWidthDip { get; private set; } = 322;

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
        var pBrush = new SolidColorBrush(primaryColor);
        pBrush.Freeze();
        _defaultTextBrush = pBrush;

        var mutedColor = isLightTaskbar ? MediaColor.FromRgb(100, 116, 139) : MediaColor.FromRgb(138, 152, 175);
        var mBrush = new SolidColorBrush(mutedColor);
        mBrush.Freeze();
        _mutedLabelBrush = mBrush;

        var hoverColor = isLightTaskbar ? MediaColor.FromArgb(20, 15, 23, 42) : MediaColor.FromArgb(26, 255, 255, 255);
        var hBrush = new SolidColorBrush(hoverColor);
        hBrush.Freeze();
        _hoverBgBrush = hBrush;

        var hoverBorder = isLightTaskbar ? MediaColor.FromArgb(38, 15, 23, 42) : MediaColor.FromArgb(44, 255, 255, 255);
        var hbBrush = new SolidColorBrush(hoverBorder);
        hbBrush.Freeze();
        _hoverBorderBrush = hbBrush;

        var divColor = isLightTaskbar ? MediaColor.FromArgb(30, 15, 23, 42) : MediaColor.FromArgb(28, 255, 255, 255);
        var dBrush = new SolidColorBrush(divColor);
        dBrush.Freeze();

        Sep1.Background = dBrush;
        Sep2.Background = dBrush;

        TbDirectDownText.Foreground = pBrush;
        TbDirectUpText.Foreground = pBrush;
        TbProxyDownText.Foreground = pBrush;
        TbProxyUpText.Foreground = pBrush;
        ArrDirectUp.Foreground = mBrush;
        ArrProxyUp.Foreground = mBrush;

        LblTbCpu.Foreground = mBrush;
        LblTbGpu.Foreground = mBrush;
        LblTbRam.Foreground = mBrush;
        TbExtraLabel.Foreground = mBrush;

        TbCpuLoadText.Foreground = pBrush;
        TbGpuLoadText.Foreground = pBrush;
        TbRamText.Foreground = pBrush;
        TbExtraText.Foreground = pBrush;
    }

    public void ApplyColumnVisibility()
    {
        bool netFocus = _settings.TaskbarStyle == TaskbarVisualStyle.NetFocus;
        bool showBars = _settings.TaskbarStyle == TaskbarVisualStyle.ModernBars;

        bool showNet = netFocus || _settings.TbShowNetwork;
        bool showCpu = !netFocus && _settings.TbShowCpu;
        bool showGpu = !netFocus && _settings.TbShowGpu;
        bool showCompute = showCpu || showGpu;
        bool showRam = !netFocus && _settings.TbShowRam;
        bool showDiskFps = !netFocus && _settings.TbShowDiskOrFps;
        bool showExtra = showRam || showDiskFps;

        ColNet.Visibility = showNet ? Visibility.Visible : Visibility.Collapsed;
        RowCpu.Visibility = showCpu ? Visibility.Visible : Visibility.Collapsed;
        RowGpu.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
        ColCompute.Visibility = showCompute ? Visibility.Visible : Visibility.Collapsed;

        RowRam.Visibility = showRam ? Visibility.Visible : Visibility.Collapsed;
        RowDiskFps.Visibility = showDiskFps ? Visibility.Visible : Visibility.Collapsed;
        ColExtra.Visibility = showExtra ? Visibility.Visible : Visibility.Collapsed;

        var barVis = showBars ? Visibility.Visible : Visibility.Collapsed;
        BarCpuTrack.Visibility = barVis;
        BarGpuTrack.Visibility = barVis;
        BarRamTrack.Visibility = barVis;

        Sep1.Visibility = (showNet && (showCompute || showExtra)) ? Visibility.Visible : Visibility.Collapsed;
        Sep2.Visibility = (showCompute && showExtra) ? Visibility.Visible : Visibility.Collapsed;

        double totalW = 18; // Border padding (8+8) + border thickness (1+1)
        if (showNet) totalW += 132;
        if (showCompute) totalW += 74;
        if (showExtra) totalW += 74;
        if (Sep1.Visibility == Visibility.Visible) totalW += 13;
        if (Sep2.Visibility == Visibility.Visible) totalW += 13;

        DesiredWidthDip = Math.Max(84, totalW);
        Width = DesiredWidthDip;
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        TbDirectDownText.Text = Formatters.FormatSpeedCompact(snap.Network.DirectDownBps);
        TbDirectUpText.Text = Formatters.FormatSpeedCompact(snap.Network.DirectUpBps);
        TbProxyDownText.Text = Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps);
        TbProxyUpText.Text = Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps);

        DotDirect.Opacity = (snap.Network.DirectDownBps + snap.Network.DirectUpBps) > 512 ? 1.0 : 0.35;
        DotProxy.Opacity = (snap.Network.ProxyDownBps + snap.Network.ProxyUpBps) > 512 ? 1.0 : 0.35;

        double cpuPct = Math.Clamp(snap.Hardware.CpuUsagePercent, 0, 100);
        TbCpuLoadText.Text = $"{cpuPct:0}%";
        var cpuBrush = GetTaskbarLoadBrush(cpuPct, 70, 90);
        TbCpuLoadText.Foreground = cpuBrush;
        BarCpuFill.Width = 74.0 * (cpuPct / 100.0);
        BarCpuFill.Background = cpuPct >= 70 ? cpuBrush : ResolveBrush("CpuBrush");

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        double gpuPct = dGpu != null ? Math.Clamp(dGpu.UsagePercent, 0, 100) : 0;
        TbGpuLoadText.Text = dGpu != null ? $"{gpuPct:0}%" : "--%";
        var gpuBrush = GetTaskbarLoadBrush(gpuPct, 80, 95);
        TbGpuLoadText.Foreground = gpuBrush;
        BarGpuFill.Width = 74.0 * (gpuPct / 100.0);
        BarGpuFill.Background = gpuPct >= 80 ? gpuBrush : ResolveBrush("GpuBrush");

        double ramPct = Math.Clamp(snap.Hardware.RamUsagePercent, 0, 100);
        TbRamText.Text = $"{ramPct:0}%";
        var ramBrush = GetTaskbarLoadBrush(ramPct, 75, 90);
        TbRamText.Foreground = ramBrush;
        BarRamFill.Width = 74.0 * (ramPct / 100.0);
        BarRamFill.Background = ramPct >= 75 ? ramBrush : ResolveBrush("RamBrush");

        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            TbExtraLabel.Text = "FPS";
            TbExtraLabel.Foreground = ResolveBrush("FpsBrush");
            TbExtraText.Text = $"{snap.Fps.CurrentFps:0}";
            TbExtraText.Foreground = ResolveBrush("FpsBrush");
        }
        else
        {
            TbExtraLabel.Text = "IO";
            TbExtraLabel.Foreground = _mutedLabelBrush;
            TbExtraText.Text = Formatters.FormatSpeedCompact(snap.Hardware.TotalDiskReadBps + snap.Hardware.TotalDiskWriteBps);
            TbExtraText.Foreground = _defaultTextBrush;
        }

        UpdateRichTooltip(snap);
    }

    private void UpdateRichTooltip(TelemetrySnapshot snap)
    {
        TipHeaderTitle.Text = $"PrismMonitor {AppVersionInfo.DisplayVersion}";
        if (snap.Network.MihomoConnected)
        {
            TipClashState.Text = snap.Network.IsTunModeActive ? "TUN 已接管" : "代理已连接";
            TipClashState.Foreground = ResolveBrush("CpuBrush");
        }
        else
        {
            TipClashState.Text = "代理未连接";
            TipClashState.Foreground = ResolveBrush("TextMutedBrush");
        }

        long todayDirect = Math.Max(0, snap.Network.TodayDirectBytes);
        long todayProxy = Math.Max(0, snap.Network.TodayProxyBytes);
        TipTodayDirect.Text = $"直连 {Formatters.FormatBytes(todayDirect)}";
        TipTodayProxy.Text = $"梯子 {Formatters.FormatBytes(todayProxy)}";

        if (todayDirect + todayProxy > 0)
        {
            TipColDirect.Width = new GridLength(Math.Max(1, todayDirect), GridUnitType.Star);
            TipColProxy.Width = new GridLength(Math.Max(1, todayProxy), GridUnitType.Star);
        }
        else
        {
            TipColDirect.Width = new GridLength(1, GridUnitType.Star);
            TipColProxy.Width = new GridLength(1, GridUnitType.Star);
        }

        TipDiskLine.Text = $"磁盘：读 {Formatters.FormatSpeed(snap.Hardware.TotalDiskReadBps)} · 写 {Formatters.FormatSpeed(snap.Hardware.TotalDiskWriteBps)}";

        var metaParts = new List<string>();
        if (snap.Network.DirectPingMs.HasValue || snap.Network.ProxyPingMs.HasValue)
        {
            string d = snap.Network.DirectPingMs.HasValue ? $"{snap.Network.DirectPingMs}ms" : "--";
            string p = snap.Network.ProxyPingMs.HasValue ? $"{snap.Network.ProxyPingMs}ms" : "--";
            metaParts.Add($"延迟 {d}/{p}");
        }
        if (snap.Hardware.Battery.HasBattery)
        {
            metaParts.Add($"电池 {snap.Hardware.Battery.ChargePercent}%");
        }
        if (!string.IsNullOrEmpty(snap.Network.ActiveAdapterName))
        {
            metaParts.Add(snap.Network.ActiveAdapterName);
        }
        TipMetaLine.Text = metaParts.Count > 0 ? string.Join(" · ", metaParts) : "1 Hz 低功耗常驻采样";
    }

    private static MediaBrush ResolveBrush(string key)
    {
        if (System.Windows.Application.Current?.TryFindResource(key) is MediaBrush br)
            return br;
        return System.Windows.Media.Brushes.White;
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
        RootBorder.BorderBrush = _hoverBorderBrush;
    }

    private void Root_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RootBorder.Background = _idleBgBrush;
        RootBorder.BorderBrush = System.Windows.Media.Brushes.Transparent;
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

        var styleBars = new MenuItem
        {
            Header = "风格：现代微进度条（推荐）",
            IsCheckable = true,
            IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.ModernBars
        };
        var styleCompact = new MenuItem
        {
            Header = "风格：极简双行文字",
            IsCheckable = true,
            IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.CompactMinimal
        };
        var styleNet = new MenuItem
        {
            Header = "风格：纯净网速条",
            IsCheckable = true,
            IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.NetFocus
        };

        void SetStyle(TaskbarVisualStyle style)
        {
            _settings.TaskbarStyle = style;
            styleBars.IsChecked = style == TaskbarVisualStyle.ModernBars;
            styleCompact.IsChecked = style == TaskbarVisualStyle.CompactMinimal;
            styleNet.IsChecked = style == TaskbarVisualStyle.NetFocus;
            _saveSettings();
            _applySettings();
        }

        styleBars.Click += (_, _) => SetStyle(TaskbarVisualStyle.ModernBars);
        styleCompact.Click += (_, _) => SetStyle(TaskbarVisualStyle.CompactMinimal);
        styleNet.Click += (_, _) => SetStyle(TaskbarVisualStyle.NetFocus);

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

        menu.Opened += (_, _) =>
        {
            styleBars.IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.ModernBars;
            styleCompact.IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.CompactMinimal;
            styleNet.IsChecked = _settings.TaskbarStyle == TaskbarVisualStyle.NetFocus;
            alignTrayLeft.IsChecked = _settings.TaskbarAlignment == TaskbarAlignmentMode.TrayLeft;
            alignLeft.IsChecked = _settings.TaskbarAlignment == TaskbarAlignmentMode.TaskbarLeft;
        };

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(styleBars);
        menu.Items.Add(styleCompact);
        menu.Items.Add(styleNet);
        menu.Items.Add(new Separator());
        menu.Items.Add(alignTrayLeft);
        menu.Items.Add(alignLeft);
        menu.Items.Add(hideItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);

        ContextMenu = menu;
    }
}
