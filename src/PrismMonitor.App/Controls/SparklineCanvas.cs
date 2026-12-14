using System.Windows;
using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaPen = System.Windows.Media.Pen;

namespace PrismMonitor.App.Controls;

public sealed class SparklineCanvas : FrameworkElement
{
    public static readonly DependencyProperty PrimaryValuesProperty = DependencyProperty.Register(
        nameof(PrimaryValues), typeof(IReadOnlyList<double>), typeof(SparklineCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryValuesProperty = DependencyProperty.Register(
        nameof(SecondaryValues), typeof(IReadOnlyList<double>), typeof(SparklineCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PrimaryColorProperty = DependencyProperty.Register(
        nameof(PrimaryColor), typeof(MediaColor), typeof(SparklineCanvas),
        new FrameworkPropertyMetadata(MediaColor.FromRgb(56, 189, 248), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryColorProperty = DependencyProperty.Register(
        nameof(SecondaryColor), typeof(MediaColor), typeof(SparklineCanvas),
        new FrameworkPropertyMetadata(MediaColor.FromRgb(192, 132, 252), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FixedMaxProperty = DependencyProperty.Register(
        nameof(FixedMax), typeof(double?), typeof(SparklineCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? PrimaryValues
    {
        get => (IReadOnlyList<double>?)GetValue(PrimaryValuesProperty);
        set => SetValue(PrimaryValuesProperty, value);
    }

    public IReadOnlyList<double>? SecondaryValues
    {
        get => (IReadOnlyList<double>?)GetValue(SecondaryValuesProperty);
        set => SetValue(SecondaryValuesProperty, value);
    }

    public MediaColor PrimaryColor
    {
        get => (MediaColor)GetValue(PrimaryColorProperty);
        set => SetValue(PrimaryColorProperty, value);
    }

    public MediaColor SecondaryColor
    {
        get => (MediaColor)GetValue(SecondaryColorProperty);
        set => SetValue(SecondaryColorProperty, value);
    }

    public double? FixedMax
    {
        get => (double?)GetValue(FixedMaxProperty);
        set => SetValue(FixedMaxProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        var p1 = PrimaryValues;
        var p2 = SecondaryValues;

        double maxVal = FixedMax ?? 0;
        if (!FixedMax.HasValue)
        {
            if (p1 != null)
            {
                for (int i = 0; i < p1.Count; i++)
                    if (p1[i] > maxVal) maxVal = p1[i];
            }
            if (p2 != null)
            {
                for (int i = 0; i < p2.Count; i++)
                    if (p2[i] > maxVal) maxVal = p2[i];
            }
            if (maxVal <= 0) maxVal = 1;
            maxVal *= 1.12;
        }

        // Subtle baseline grid
        var gridPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(22, 255, 255, 255)), 1);
        gridPen.Freeze();
        dc.DrawLine(gridPen, new System.Windows.Point(0, h * 0.5), new System.Windows.Point(w, h * 0.5));

        if (p1 != null && p1.Count >= 2)
            DrawSeries(dc, p1, w, h, maxVal, PrimaryColor);

        if (p2 != null && p2.Count >= 2)
            DrawSeries(dc, p2, w, h, maxVal, SecondaryColor);
    }

    private static void DrawSeries(DrawingContext dc, IReadOnlyList<double> values, double w, double h, double maxVal, MediaColor color)
    {
        int count = values.Count;
        double stepX = w / Math.Max(1, count - 1);

        var lineGeo = new StreamGeometry();
        var areaGeo = new StreamGeometry();

        using (var lg = lineGeo.Open())
        using (var ag = areaGeo.Open())
        {
            for (int i = 0; i < count; i++)
            {
                double x = i * stepX;
                double norm = Math.Clamp(values[i] / maxVal, 0, 1);
                double y = h - norm * (h - 4) - 2;
                var pt = new System.Windows.Point(x, y);

                if (i == 0)
                {
                    lg.BeginFigure(pt, false, false);
                    ag.BeginFigure(new System.Windows.Point(x, h), true, true);
                    ag.LineTo(pt, true, false);
                }
                else
                {
                    lg.LineTo(pt, true, true);
                    ag.LineTo(pt, true, false);
                }

                if (i == count - 1)
                {
                    ag.LineTo(new System.Windows.Point(x, h), true, false);
                }
            }
        }

        lineGeo.Freeze();
        areaGeo.Freeze();

        MediaBrush fill = new LinearGradientBrush(
            MediaColor.FromArgb(65, color.R, color.G, color.B),
            MediaColor.FromArgb(4, color.R, color.G, color.B),
            new System.Windows.Point(0, 0),
            new System.Windows.Point(0, 1));
        fill.Freeze();

        var stroke = new MediaPen(new SolidColorBrush(color), 1.6);
        stroke.Freeze();

        dc.DrawGeometry(fill, null, areaGeo);
        dc.DrawGeometry(null, stroke, lineGeo);
    }
}
