using System.Windows;
using System.Windows.Input;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;

namespace PrismMonitor.App.Views;

public partial class GameHudWindow : Window
{
    private static readonly MediaBrush NormalTextBrush = CreateBrush(248, 250, 252);
    private static readonly MediaBrush WarnTextBrush = CreateBrush(245, 158, 11);
    private static readonly MediaBrush CritTextBrush = CreateBrush(239, 68, 68);
    private static readonly MediaBrush LockedBorderBrush = CreateBrush(46, 255, 255, 255);
    private static readonly MediaBrush DragBorderBrush = CreateBrush(200, 56, 189, 248);

    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private bool _dragUnlocked;

    public bool IsDragUnlocked => _dragUnlocked;

    public GameHudWindow(AppSettings settings, Action saveSettings)
    {
        InitializeComponent();
        _settings = settings;
        _saveSettings = saveSettings;

        Loaded += (_, _) => ApplyHudConfig();
        SizeChanged += (_, _) =>
        {
            if (_settings.GameHudCorner != GameHudCornerMode.Custom)
                ApplyCornerPosition();
        };
    }

    private static MediaBrush CreateBrush(byte r, byte g, byte b)
    {
        var br = new System.Windows.Media.SolidColorBrush(MediaColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static MediaBrush CreateBrush(byte a, byte r, byte g, byte b)
    {
        var br = new System.Windows.Media.SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public void SetDragUnlocked(bool unlocked)
    {
        _dragUnlocked = unlocked;
        ApplyHudConfig();
    }

    public void ApplyHudConfig()
    {
        HudBorder.Opacity = _settings.GameHudOpacity;
        HudFrameTimeSparkline.Visibility = _settings.GameHudShowGraph ? Visibility.Visible : Visibility.Collapsed;
        HudBorder.BorderBrush = _dragUnlocked ? DragBorderBrush : LockedBorderBrush;
        Cursor = _dragUnlocked ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
        IsHitTestVisible = _dragUnlocked;
        WindowInteropEx.ConfigureOverlayWindow(this, clickThrough: !_dragUnlocked);
        ApplyCornerPosition();
    }

    private void ApplyCornerPosition()
    {
        var wa = SystemParameters.WorkArea;
        double w = ActualWidth > 20 ? ActualWidth : 480;
        double h = ActualHeight > 10 ? ActualHeight : 36;
        const double pad = 16;

        switch (_settings.GameHudCorner)
        {
            case GameHudCornerMode.TopLeft:
                Left = wa.Left + pad;
                Top = wa.Top + pad;
                break;
            case GameHudCornerMode.TopRight:
                Left = Math.Max(wa.Left + pad, wa.Right - w - pad);
                Top = wa.Top + pad;
                break;
            case GameHudCornerMode.BottomLeft:
                Left = wa.Left + pad;
                Top = Math.Max(wa.Top + pad, wa.Bottom - h - pad);
                break;
            case GameHudCornerMode.BottomRight:
                Left = Math.Max(wa.Left + pad, wa.Right - w - pad);
                Top = Math.Max(wa.Top + pad, wa.Bottom - h - pad);
                break;
            case GameHudCornerMode.Custom:
                Left = double.IsNaN(_settings.GameHudLeft) ? wa.Left + pad : Math.Clamp(_settings.GameHudLeft, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - 100));
                Top = double.IsNaN(_settings.GameHudTop) ? wa.Top + pad : Math.Clamp(_settings.GameHudTop, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - 50));
                break;
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_dragUnlocked) return;
        try
        {
            DragMove();
            _settings.GameHudCorner = GameHudCornerMode.Custom;
            _settings.GameHudLeft = Left;
            _settings.GameHudTop = Top;
            _saveSettings();
        }
        catch
        {
            // Ignore drag interruptions
        }
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            HudFpsText.Text = $"{snap.Fps.CurrentFps:0}";
            HudLowText.Text = $"1%:{snap.Fps.OnePercentLowFps:0} 0.1%:{snap.Fps.ZeroPointOnePercentLowFps:0} ({snap.Fps.FrameTimeMs:0.0}ms)";
        }
        else
        {
            HudFpsText.Text = "--";
            HudLowText.Text = snap.Fps.IsEtwAvailable ? "静态" : "需提权";
        }

        if (_settings.GameHudShowGraph)
            HudFrameTimeSparkline.PrimaryValues = snap.History.FrameTimeSeries;

        HudCpuText.Text = $"{snap.Hardware.CpuUsagePercent:0}% {Formatters.FormatTemp(snap.Hardware.CpuTempC)}";
        HudCpuText.Foreground = GetHudTempBrush(snap.Hardware.CpuTempC);

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        string vram = dGpu != null && dGpu.VramUsedBytes > 0 ? $" {Formatters.FormatBytes(dGpu.VramUsedBytes)}" : string.Empty;
        HudGpuText.Text = dGpu != null
            ? $"{dGpu.UsagePercent:0}% {Formatters.FormatTemp(dGpu.TempC)}{vram}"
            : "--%";
        HudGpuText.Foreground = GetHudTempBrush(dGpu?.TempC);

        HudNetText.Text = $"直↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)} 梯↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)}";
    }

    private static MediaBrush GetHudTempBrush(double? tempC)
    {
        if (tempC.HasValue && tempC.Value >= 88.0) return CritTextBrush;
        if (tempC.HasValue && tempC.Value >= 75.0) return WarnTextBrush;
        return NormalTextBrush;
    }
}
