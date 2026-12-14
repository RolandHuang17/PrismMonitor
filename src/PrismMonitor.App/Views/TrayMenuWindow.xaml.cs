using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PrismMonitor.App.Services;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;

namespace PrismMonitor.App.Views;

public partial class TrayMenuWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _openDashboard;
    private readonly Action _saveSettings;
    private readonly Action _applySettings;
    private readonly Action _toggleTheme;
    private readonly Action _cleanMemory;
    private readonly Action _quitApp;

    private bool _syncing;
    private DateTime _lastShownUtc = DateTime.MinValue;

    public TrayMenuWindow(
        AppSettings settings,
        Action openDashboard,
        Action saveSettings,
        Action applySettings,
        Action toggleTheme,
        Action cleanMemory,
        Action quitApp)
    {
        InitializeComponent();
        _settings = settings;
        _openDashboard = openDashboard;
        _saveSettings = saveSettings;
        _applySettings = applySettings;
        _toggleTheme = toggleTheme;
        _cleanMemory = cleanMemory;
        _quitApp = quitApp;

        TxtTrayVersion.Text = AppVersionInfo.DisplayVersion;

        Loaded += (_, _) => WindowInteropEx.ApplyWin11RoundedCorners(this);
        Deactivated += (_, _) =>
        {
            if ((DateTime.UtcNow - _lastShownUtc).TotalMilliseconds < 250) return;
            Hide();
        };
    }

    public void ShowAtScreenPoint(int screenX, int screenY, TelemetrySnapshot snap)
    {
        SyncFromSettings(snap);
        Show();

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double dipX = screenX / scaleX;
        double dipY = screenY / scaleY;
        double w = ActualWidth > 20 ? ActualWidth : Width;
        double h = ActualHeight > 20 ? ActualHeight : 360;

        var wa = SystemParameters.WorkArea;
        Left = Math.Clamp(dipX - w + 24, wa.Left + 6, wa.Right - w - 6);
        Top = Math.Clamp(dipY - h - 8, wa.Top + 6, wa.Bottom - h - 6);

        _lastShownUtc = DateTime.UtcNow;
        Activate();
    }

    public void SyncFromSettings(TelemetrySnapshot snap)
    {
        _syncing = true;
        try
        {
            ChkTrayTaskbar.IsChecked = _settings.ShowTaskbarWidget;
            ChkTrayPill.IsChecked = _settings.ShowFloatingPill;
            ChkTrayHud.IsChecked = _settings.ShowGameHud;

            TxtTrayTheme.Text = _settings.Theme.ToString();
            BtnDisableClickThrough.Visibility = _settings.PillClickThrough ? Visibility.Visible : Visibility.Collapsed;
            BtnElevate.Visibility = StartupTaskService.IsElevated() ? Visibility.Collapsed : Visibility.Visible;

            UpdateTelemetryReadout(snap);
        }
        finally
        {
            _syncing = false;
        }
    }

    public void UpdateTelemetryReadout(TelemetrySnapshot snap)
    {
        TxtTrayDirect.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.DirectDownBps)} ↑{Formatters.FormatSpeedCompact(snap.Network.DirectUpBps)}";
        TxtTrayProxy.Text = $"↓{Formatters.FormatSpeedCompact(snap.Network.ProxyDownBps)} ↑{Formatters.FormatSpeedCompact(snap.Network.ProxyUpBps)}";

        var dGpu = snap.Hardware.Gpus.FirstOrDefault(g => g.IsDedicated) ?? snap.Hardware.Gpus.FirstOrDefault();
        string gpuStr = dGpu != null ? $"{dGpu.UsagePercent:0}%" : "--%";
        TxtTrayCompute.Text = $"CPU {snap.Hardware.CpuUsagePercent:0}% · GPU {gpuStr}";
        TxtTrayRam.Text = $"RAM {snap.Hardware.RamUsagePercent:0}% ({Formatters.FormatBytes(snap.Hardware.RamUsedBytes)})";

        var dotBrushKey = snap.Network.MihomoConnected ? "CpuBrush" : "TextMutedBrush";
        if (System.Windows.Application.Current?.TryFindResource(dotBrushKey) is System.Windows.Media.Brush br)
            DotClashState.Fill = br;
    }

    private void ToggleTaskbar_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _settings.ShowTaskbarWidget = ChkTrayTaskbar.IsChecked == true;
        _saveSettings();
        _applySettings();
    }

    private void TogglePill_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _settings.ShowFloatingPill = ChkTrayPill.IsChecked == true;
        _saveSettings();
        _applySettings();
    }

    private void ToggleHud_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _settings.ShowGameHud = ChkTrayHud.IsChecked == true;
        _saveSettings();
        _applySettings();
    }

    private void BtnOpenDashboard_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _openDashboard();
    }

    private void BtnSwitchTheme_Click(object sender, RoutedEventArgs e)
    {
        _toggleTheme();
        TxtTrayTheme.Text = _settings.Theme.ToString();
    }

    private void BtnCleanMem_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _cleanMemory();
    }

    private void BtnDisableClickThrough_Click(object sender, RoutedEventArgs e)
    {
        _settings.PillClickThrough = false;
        _saveSettings();
        _applySettings();
        BtnDisableClickThrough.Visibility = Visibility.Collapsed;
    }

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        StartupTaskService.RelaunchAsAdmin();
    }

    private void BtnQuit_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _quitApp();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Hide();
    }
}
