using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;

namespace PrismMonitor.App.Controls;

public sealed class CoreBarsCanvas : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(CoreBarsCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NormalBrushProperty = DependencyProperty.Register(
        nameof(NormalBrush), typeof(MediaBrush), typeof(CoreBarsCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(MediaBrush), typeof(CoreBarsCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly MediaBrush WarnBrush = CreateFrozenBrush(245, 158, 11);
    private static readonly MediaBrush CritBrush = CreateFrozenBrush(239, 68, 68);
    private static readonly MediaBrush DefaultNormalBrush = CreateFrozenBrush(52, 211, 153);
    private static readonly MediaBrush DefaultTrackBrush = CreateFrozenBrush(28, 148, 163, 184);

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public MediaBrush? NormalBrush
    {
        get => (MediaBrush?)GetValue(NormalBrushProperty);
        set => SetValue(NormalBrushProperty, value);
    }

    public MediaBrush? TrackBrush
    {
        get => (MediaBrush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    private static MediaBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static MediaBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        var vals = Values;
        if (w <= 4 || h <= 4 || vals == null || vals.Count == 0) return;

        int n = vals.Count;
        double gap = n > 20 ? 2.0 : 3.0;
        double barW = Math.Max(2.0, (w - gap * (n - 1)) / n);
        var track = TrackBrush ?? DefaultTrackBrush;
        var normal = NormalBrush ?? DefaultNormalBrush;

        for (int i = 0; i < n; i++)
        {
            double x = i * (barW + gap);
            if (x + barW > w + 0.5) break;

            dc.DrawRoundedRectangle(track, null, new Rect(x, 0, barW, h), 1.5, 1.5);

            double pct = Math.Clamp(vals[i], 0, 100);
            double fillH = Math.Max(2.0, h * (pct / 100.0));
            var brush = pct >= 90 ? CritBrush : pct >= 70 ? WarnBrush : normal;
            dc.DrawRoundedRectangle(brush, null, new Rect(x, h - fillH, barW, fillH), 1.5, 1.5);
        }
    }
}
