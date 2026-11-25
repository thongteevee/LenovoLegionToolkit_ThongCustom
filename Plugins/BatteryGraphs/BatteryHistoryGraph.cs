using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using LenovoLegionToolkit.Plugins.BatteryGraphs.Resources;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

public sealed class BatteryHistoryGraph : FrameworkElement
{
    public static readonly DependencyProperty AxisBrushProperty = RegisterBrush(nameof(AxisBrush), Brushes.Gray);
    public static readonly DependencyProperty LevelBrushProperty = RegisterBrush(nameof(LevelBrush), Brushes.DodgerBlue);
    public static readonly DependencyProperty ChargingBrushProperty = RegisterBrush(nameof(ChargingBrush), Brushes.ForestGreen);

    private BatteryHistorySample[] _samples = [];
    private WindowsBatteryReport? _report;
    private Reading?[] _bars = new Reading?[12];
    private TimeSpan _now;
    private TimeSpan _window = TimeSpan.FromHours(1);
    private DateTimeOffset _wallClockNow = DateTimeOffset.UtcNow;

    private readonly record struct Reading(TimeSpan Timestamp, int Level, bool FromReport);

    public Brush AxisBrush
    {
        get => (Brush)GetValue(AxisBrushProperty);
        set => SetValue(AxisBrushProperty, value);
    }

    public Brush LevelBrush
    {
        get => (Brush)GetValue(LevelBrushProperty);
        set => SetValue(LevelBrushProperty, value);
    }

    public Brush ChargingBrush
    {
        get => (Brush)GetValue(ChargingBrushProperty);
        set => SetValue(ChargingBrushProperty, value);
    }

    private static DependencyProperty RegisterBrush(string name, Brush fallback) => DependencyProperty.Register(
        name, typeof(Brush), typeof(BatteryHistoryGraph), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    internal bool SetSamples(BatteryHistorySample[] samples, TimeSpan now, TimeSpan window, WindowsBatteryReport? report)
    {
        _samples = samples;
        _now = now;
        _window = window;
        _wallClockNow = DateTimeOffset.UtcNow;
        _report = report?.InGaps(samples, now - window, now);
        _bars = new Reading?[window == TimeSpan.FromHours(24) ? 24 : 12];
        if (_report is { } visibleReport)
            foreach (var point in visibleReport.Points)
                AddReading(new Reading(point.Timestamp, point.Level, FromReport: true));
        foreach (var sample in samples)
            AddReading(new Reading(sample.Timestamp, sample.Level, FromReport: false));

        InvalidateVisual();
        return Array.Exists(_bars, reading => reading is { FromReport: true });
    }

    private void AddReading(Reading reading)
    {
        var offset = reading.Timestamp - (_now - _window);
        if (offset < TimeSpan.Zero || offset > _window)
            return;

        var index = Math.Min((int)(offset.Ticks * _bars.Length / _window.Ticks), _bars.Length - 1);
        if (_bars[index] is not { } previous || reading.Timestamp >= previous.Timestamp)
            _bars[index] = reading;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var culture = Resource.Culture ?? CultureInfo.CurrentCulture;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        const double activityHeight = 7;
        const double activityGap = 8;
        const double timeLabelGap = 5;
        var typeface = new Typeface("Segoe UI");
        FormattedText Label(string text) => new(text, culture, FlowDirection.LeftToRight, typeface, 11, AxisBrush, dpi);
        var labels = new FormattedText[3];
        for (var i = 0; i < labels.Length; i++)
        {
            var percentage = (100 - i * 50) / 100.0;
            labels[i] = Label(percentage.ToString("P0", culture));
        }

        var labelWidth = Math.Max(labels[0].Width, Math.Max(labels[1].Width, labels[2].Width));
        var top = labels[0].Height / 2;
        var reservedHeight = top + activityGap + activityHeight + timeLabelGap + labels[0].Height;
        var plot = new Rect(labelWidth + 8, top,
            Math.Max(0, ActualWidth - labelWidth - 12), Math.Max(0, ActualHeight - reservedHeight));
        if (plot.Width == 0 || plot.Height == 0)
            return;

        var axisPen = new Pen(AxisBrush, 1);
        for (var i = 0; i < labels.Length; i++)
        {
            var y = plot.Top + i * plot.Height / 2;
            drawingContext.DrawText(labels[i], new Point(labelWidth - labels[i].Width, y - labels[i].Height / 2));
            drawingContext.PushOpacity(0.3);
            drawingContext.DrawLine(axisPen, new Point(plot.Left, y), new Point(plot.Right, y));
            drawingContext.Pop();
        }

        var slotWidth = plot.Width / _bars.Length;
        var barWidth = Math.Min(32, slotWidth * 0.55);
        var radius = Math.Min(4, barWidth / 2);
        for (var i = 0; i < _bars.Length; i++)
        {
            if (_bars[i] is not { } reading)
                continue;

            var height = Math.Max(2, reading.Level / 100.0 * plot.Height);
            var left = plot.Left + (i + 0.5) * slotWidth - barWidth / 2;
            drawingContext.DrawRoundedRectangle(reading.FromReport ? AxisBrush : LevelBrush, null,
                new Rect(left, plot.Bottom - height, barWidth, height), radius, radius);
        }

        double X(TimeSpan timestamp) => plot.Right - (_now - timestamp) / _window * plot.Width;
        var activityTop = plot.Bottom + activityGap;
        void DrawActivity(Brush brush, double start, double end)
        {
            if (end > start)
                drawingContext.DrawRectangle(brush, null, new Rect(start, activityTop, end - start, activityHeight));
        }

        if (_report is { } report)
            foreach (var interval in report.Intervals)
                DrawActivity(interval.OnBattery ? LevelBrush : AxisBrush, X(interval.Start), X(interval.End));

        BatteryHistorySample? previous = null;
        foreach (var sample in _samples)
        {
            var age = _now - sample.Timestamp;
            if (age < TimeSpan.Zero || age > _window)
                continue;

            if (previous is { } earlier && !sample.StartsSegment && sample.Timestamp - earlier.Timestamp <= BatteryHistory.MaximumGap)
            {
                var brush = earlier.Activity switch
                {
                    BatteryActivity.Charging => ChargingBrush,
                    BatteryActivity.UsingBattery => LevelBrush,
                    _ => AxisBrush,
                };
                DrawActivity(brush, X(earlier.Timestamp), X(sample.Timestamp));
            }

            previous = sample;
        }

        var tickCount = plot.Width < 320 ? 2 : 4;
        for (var i = 0; i <= tickCount; i++)
        {
            var fraction = (double)i / tickCount;
            var label = i == tickCount
                ? Label(Resource.RateHistory_Now)
                : Label((_wallClockNow - _window * (1 - fraction)).ToLocalTime().ToString("t", culture));
            var x = Math.Clamp(plot.Left + fraction * plot.Width - label.Width / 2, 0, Math.Max(0, ActualWidth - label.Width));
            drawingContext.DrawText(label, new Point(x, activityTop + activityHeight + timeLabelGap));
        }
    }
}
