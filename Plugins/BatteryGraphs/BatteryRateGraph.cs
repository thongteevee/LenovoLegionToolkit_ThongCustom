using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using LenovoLegionToolkit.Plugins.BatteryGraphs.Resources;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

public sealed class BatteryRateGraph : FrameworkElement
{
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumSampleGap = TimeSpan.FromSeconds(5);

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(BatteryRateGraph), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AxisBrushProperty = DependencyProperty.Register(
        nameof(AxisBrush), typeof(Brush), typeof(BatteryRateGraph), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly Queue<(TimeSpan Timestamp, double Watts, bool StartsSegment)> _samples = new();
    private TimeSpan _now;
    private bool _startsSegment;

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush AxisBrush
    {
        get => (Brush)GetValue(AxisBrushProperty);
        set => SetValue(AxisBrushProperty, value);
    }

    internal void AddSample(TimeSpan timestamp, double? watts)
    {
        if (timestamp < _now)
            return;

        _now = timestamp;
        while (_samples.TryPeek(out var oldest) && timestamp - oldest.Timestamp > HistoryWindow)
            _samples.Dequeue();

        if (watts.HasValue)
            _samples.Enqueue((timestamp, watts.Value, _startsSegment));

        _startsSegment = !watts.HasValue;

        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var minimum = 0.0;
        var maximum = 0.0;
        foreach (var sample in _samples)
        {
            minimum = Math.Min(minimum, sample.Watts);
            maximum = Math.Max(maximum, sample.Watts);
        }

        minimum = Math.Floor(minimum / 5) * 5;
        maximum = Math.Ceiling(maximum / 5) * 5;
        if (maximum == minimum)
        {
            minimum = -5;
            maximum = 5;
        }

        var culture = Resource.Culture ?? CultureInfo.CurrentCulture;
        var top = MakeLabel(maximum, culture);
        var bottom = MakeLabel(minimum, culture);
        var labelWidth = Math.Max(top.Width, bottom.Width);
        var plot = new Rect(labelWidth + 8, top.Height / 2,
            Math.Max(0, ActualWidth - labelWidth - 12), Math.Max(0, ActualHeight - top.Height));
        if (plot.Width == 0 || plot.Height == 0)
            return;

        var axisPen = new Pen(AxisBrush, 1);
        var chargePen = new Pen(LineBrush, 2);
        var dischargePen = new Pen(Brushes.Chocolate, 2);
        var zeroY = plot.Top + maximum / (maximum - minimum) * plot.Height;
        drawingContext.DrawText(top, new Point(labelWidth - top.Width, 0));
        drawingContext.DrawText(bottom, new Point(labelWidth - bottom.Width, ActualHeight - bottom.Height));
        drawingContext.PushOpacity(0.3);
        DrawGridLine(plot.Top);
        DrawGridLine(plot.Bottom);
        if (minimum < 0 && maximum > 0)
            DrawGridLine(zeroY);
        drawingContext.Pop();

        Point? previous = null;
        var previousTime = TimeSpan.Zero;
        var previousWatts = 0.0;
        foreach (var sample in _samples)
        {
            var x = plot.Right - (_now - sample.Timestamp).TotalSeconds / HistoryWindow.TotalSeconds * plot.Width;
            var y = plot.Top + (maximum - sample.Watts) / (maximum - minimum) * plot.Height;
            var point = new Point(x, y);
            if (previous is { } start && !sample.StartsSegment && sample.Timestamp - previousTime <= MaximumSampleGap)
            {
                var crossesZero = (previousWatts < 0 && sample.Watts > 0) || (previousWatts > 0 && sample.Watts < 0);
                if (crossesZero)
                {
                    var fraction = previousWatts / (previousWatts - sample.Watts);
                    var crossing = new Point(start.X + (point.X - start.X) * fraction, zeroY);
                    drawingContext.DrawLine(previousWatts < 0 ? dischargePen : chargePen, start, crossing);
                    drawingContext.DrawLine(sample.Watts < 0 ? dischargePen : chargePen, crossing, point);
                }
                else
                {
                    drawingContext.DrawLine(previousWatts < 0 || sample.Watts < 0 ? dischargePen : chargePen, start, point);
                }
            }
            else
                drawingContext.DrawEllipse(sample.Watts < 0 ? dischargePen.Brush : chargePen.Brush, null, point, 2, 2);

            previous = point;
            previousTime = sample.Timestamp;
            previousWatts = sample.Watts;
        }

        void DrawGridLine(double y) => drawingContext.DrawLine(axisPen, new Point(plot.Left, y), new Point(plot.Right, y));
    }

    private FormattedText MakeLabel(double watts, CultureInfo culture) => new(
        $"{watts.ToString("+0;-0;0", culture)} {Resource.Watt}", culture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI"), 11, AxisBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
