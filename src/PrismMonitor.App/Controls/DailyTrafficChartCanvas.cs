using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PrismMonitor.Core.Models;
using PrismMonitor.Core.Utils;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaPen = System.Windows.Media.Pen;

namespace PrismMonitor.App.Controls;

public sealed class DailyTrafficChartCanvas : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<DailyTrafficPoint>), typeof(DailyTrafficChartCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(MediaBrush), typeof(DailyTrafficChartCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(MediaBrush), typeof(DailyTrafficChartCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly MediaBrush DirectBrush = CreateFrozenBrush(56, 189, 248);
    private static readonly MediaBrush ProxyBrush = CreateFrozenBrush(192, 132, 252);
    private static readonly MediaBrush EmptyTrackBrush = CreateFrozenBrush(26, 148, 163, 184);
    private static readonly Typeface MonoTypeface = new("Cascadia Mono, Consolas");

    public IReadOnlyList<DailyTrafficPoint>? Points
    {
        get => (IReadOnlyList<DailyTrafficPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public MediaBrush? LabelBrush
    {
        get => (MediaBrush?)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public MediaBrush? GridBrush
    {
        get => (MediaBrush?)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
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
        var pts = Points;
        if (w <= 20 || h <= 24 || pts == null || pts.Count == 0) return;

        const double topPad = 14;
        const double bottomPad = 14;
        double chartH = Math.Max(10, h - topPad - bottomPad);

        long maxTotal = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            long t = pts[i].DirectBytes + pts[i].ProxyBytes;
            if (t > maxTotal) maxTotal = t;
        }
        if (maxTotal <= 0) maxTotal = 1;

        var gBrush = GridBrush ?? EmptyTrackBrush;
        var gridPen = new MediaPen(gBrush, 1);
        gridPen.Freeze();
        dc.DrawLine(gridPen, new System.Windows.Point(0, topPad + chartH), new System.Windows.Point(w, topPad + chartH));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var lBrush = LabelBrush ?? gBrush;
        var peakText = maxTotal > 1 ? $"峰值 {Formatters.FormatBytes(maxTotal)}" : "近7日流量趋势";
        var peakFt = new FormattedText(peakText, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, MonoTypeface, 9.5, lBrush, dpi);
        dc.DrawText(peakFt, new System.Windows.Point(0, 0));

        int n = pts.Count;
        double colSlot = w / n;
        double barW = Math.Clamp(colSlot * 0.56, 8, 26);

        for (int i = 0; i < n; i++)
        {
            double x = i * colSlot + (colSlot - barW) / 2.0;
            var p = pts[i];
            long total = p.DirectBytes + p.ProxyBytes;

            dc.DrawRoundedRectangle(EmptyTrackBrush, null, new Rect(x, topPad, barW, chartH), 2, 2);

            if (total > 0)
            {
                double totalH = Math.Max(2, chartH * (total / (double)maxTotal));
                double directH = totalH * (p.DirectBytes / (double)total);
                double proxyH = totalH - directH;

                double curY = topPad + chartH;
                if (directH > 0.5)
                {
                    dc.DrawRoundedRectangle(DirectBrush, null, new Rect(x, curY - directH, barW, directH), 2, 2);
                    curY -= directH;
                }
                if (proxyH > 0.5)
                {
                    dc.DrawRoundedRectangle(ProxyBrush, null, new Rect(x, curY - proxyH, barW, proxyH), 2, 2);
                }
            }

            string shortDate = p.DateKey.Length >= 10 ? p.DateKey[5..10] : p.DateKey;
            var dateFt = new FormattedText(shortDate, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, MonoTypeface, 9, lBrush, dpi);
            double labelX = Math.Clamp(i * colSlot + (colSlot - dateFt.Width) / 2.0, 0, Math.Max(0, w - dateFt.Width));
            dc.DrawText(dateFt, new System.Windows.Point(labelX, topPad + chartH + 2));
        }
    }
}
