using System.Globalization;
using System.Windows;
using System.Windows.Media;

using CinemaAtlas.Core;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;
using WpfSize = System.Windows.Size;
using WpfPoint = System.Windows.Point;

namespace CinemaAtlas.App;

public sealed class PieChartSegment
{
    public PieChartSegment(string label, double value, MediaBrush brush)
    {
        Label = label;
        Value = Math.Max(0, value);
        Brush = brush;
    }

    public string Label { get; }
    public double Value { get; }
    public MediaBrush Brush { get; }
    public string ValueText => Value == 0 ? UiText.NoData : Value.ToString("0", CultureInfo.InvariantCulture);
}

public sealed class PieChartControl : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments),
        typeof(IReadOnlyList<PieChartSegment>),
        typeof(PieChartControl),
        new FrameworkPropertyMetadata(Array.Empty<PieChartSegment>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<PieChartSegment> Segments
    {
        get => (IReadOnlyList<PieChartSegment>)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 2 || height <= 2) return;

        var center = new WpfPoint(width / 2, height / 2);
        var radius = Math.Max(1, Math.Min(width, height) / 2 - 10);
        var values = Segments.Where(x => x.Value > 0).ToList();
        var total = values.Sum(x => x.Value);
        if (total <= 0)
        {
            drawingContext.DrawEllipse(new SolidColorBrush(MediaColor.FromRgb(231, 235, 245)), null, center, radius, radius);
            DrawCenterText(drawingContext, center, UiText.NoData);
            return;
        }

        if (values.Count == 1)
        {
            drawingContext.DrawEllipse(values[0].Brush, new MediaPen(MediaBrushes.White, 2), center, radius, radius);
            return;
        }

        var startAngle = -Math.PI / 2;
        foreach (var segment in values)
        {
            var sweep = Math.PI * 2 * segment.Value / total;
            var endAngle = startAngle + sweep;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                var start = PointOnCircle(center, radius, startAngle);
                var end = PointOnCircle(center, radius, endAngle);
                context.BeginFigure(center, true, true);
                context.LineTo(start, true, false);
                context.ArcTo(end, new WpfSize(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise, true, false);
                context.LineTo(center, true, false);
            }
            geometry.Freeze();
            drawingContext.DrawGeometry(segment.Brush, new MediaPen(MediaBrushes.White, 2), geometry);
            startAngle = endAngle;
        }
    }

    private static WpfPoint PointOnCircle(WpfPoint center, double radius, double angle) =>
        new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));

    private static void DrawCenterText(DrawingContext drawingContext, WpfPoint center, string text)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"),
            12,
            MediaBrushes.Gray,
            1.0);
        drawingContext.DrawText(formatted, new WpfPoint(center.X - formatted.Width / 2, center.Y - formatted.Height / 2));
    }
}
