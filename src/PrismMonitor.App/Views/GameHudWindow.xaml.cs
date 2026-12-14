using System.Windows;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.Views;

public partial class GameHudWindow : Window
{
    private readonly AppSettings _settings;

    public GameHudWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = double.IsNaN(_settings.GameHudLeft) ? 18 : Math.Clamp(_settings.GameHudLeft, wa.Left + 4, wa.Right - 100);
            Top = double.IsNaN(_settings.GameHudTop) ? 18 : Math.Clamp(_settings.GameHudTop, wa.Top + 4, wa.Bottom - 50);
            WindowInteropEx.ConfigureOverlayWindow(this, clickThrough: true);
        };
    }

    public void UpdateSnapshot(TelemetrySnapshot snap)
    {
        if (snap.Fps.IsActive && snap.Fps.CurrentFps > 0)
        {
            HudFpsText.Text = $"{snap.Fps.CurrentFps:0}";
            HudLowText.Text = $"1%:{snap.Fps.OnePercentLowFps:0} ({snap.Fps.FrameTimeMs:0.0}ms)";
        }
        else
        {
            HudFpsText.Text = "--";
            HudLowText.Text = snap.Fps.IsEtwAvailable ? "静态" : "需提权";
        }

        HudCpuText.Text = $"{snap.Hardware.CpuUsagePercent:0}% {Formatters.FormatTemp(snap.Hardware.CpuTempC)}";

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        string vram = dGpu != null && dGpu.VramUsedBytes > 0 ? $" {Formatters.FormatBytes(dGpu.VramUsedBytes)}" : string.Empty;
        HudGpuText.Text = dGpu != null
            ? $"{dGpu.UsagePercent:0}% {Formatters.FormatTemp(dGpu.TempC)}{vram}"
            : "--%";

        HudNetText.Text = $"直↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)} 梯↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)}";
    }
}
