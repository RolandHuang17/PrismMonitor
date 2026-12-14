using MediaBrush = System.Windows.Media.Brush;

namespace PrismMonitor.App.Services;

public static class MetricColors
{
    public static MediaBrush GetTempBrush(double? tempC, string normalBrushKey)
    {
        var app = System.Windows.Application.Current;
        if (app == null) return System.Windows.Media.Brushes.White;

        if (tempC.HasValue && tempC.Value >= 88.0)
            return (MediaBrush)(app.TryFindResource("CritBrush") ?? System.Windows.Media.Brushes.Red);
        if (tempC.HasValue && tempC.Value >= 75.0)
            return (MediaBrush)(app.TryFindResource("WarnBrush") ?? System.Windows.Media.Brushes.Orange);

        return (MediaBrush)(app.TryFindResource(normalBrushKey) ?? System.Windows.Media.Brushes.White);
    }

    public static MediaBrush GetLoadBrush(double percent, double warnThreshold, double critThreshold, string normalBrushKey)
    {
        var app = System.Windows.Application.Current;
        if (app == null) return System.Windows.Media.Brushes.White;

        if (percent >= critThreshold)
            return (MediaBrush)(app.TryFindResource("CritBrush") ?? System.Windows.Media.Brushes.Red);
        if (percent >= warnThreshold)
            return (MediaBrush)(app.TryFindResource("WarnBrush") ?? System.Windows.Media.Brushes.Orange);

        return (MediaBrush)(app.TryFindResource(normalBrushKey) ?? System.Windows.Media.Brushes.White);
    }
}
