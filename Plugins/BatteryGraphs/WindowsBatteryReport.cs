using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

internal sealed record WindowsBatteryReport(WindowsBatteryReport.Point[] Points, WindowsBatteryReport.Interval[] Intervals)
{
    internal readonly record struct Point(TimeSpan Timestamp, int Level);
    internal readonly record struct Interval(TimeSpan Start, TimeSpan End, bool OnBattery);

    public WindowsBatteryReport InGaps(BatteryHistorySample[] live, TimeSpan start, TimeSpan end)
    {
        var covered = new List<(TimeSpan Start, TimeSpan End)>();
        foreach (var sample in live)
        {
            if (covered.Count > 0 && !sample.StartsSegment && sample.Timestamp - covered[^1].End <= BatteryHistory.MaximumGap)
                covered[^1] = (covered[^1].Start, sample.Timestamp);
            else
                covered.Add((sample.Timestamp, sample.Timestamp));
        }

        var points = Points.Where(point => point.Timestamp >= start && point.Timestamp <= end
            && !covered.Any(span => point.Timestamp >= span.Start && point.Timestamp <= span.End)).ToArray();
        var intervals = new List<Interval>();
        foreach (var interval in Intervals)
        {
            var from = interval.Start > start ? interval.Start : start;
            var to = interval.End < end ? interval.End : end;
            if (from >= to)
                continue;

            foreach (var span in covered)
            {
                if (span.End <= from)
                    continue;
                if (span.Start >= to)
                    break;
                if (span.Start > from)
                    intervals.Add(new Interval(from, span.Start, interval.OnBattery));
                from = span.End;
                if (from >= to)
                    break;
            }

            if (from < to)
                intervals.Add(new Interval(from, to, interval.OnBattery));
        }

        return new WindowsBatteryReport(points, intervals.ToArray());
    }

    public static async Task<WindowsBatteryReport?> GenerateAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"llt-battery-report-{Guid.NewGuid():N}.xml");
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "/batteryreport", "/xml", "/duration", "2", "/output", path })
            startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return null;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill();
                await process.WaitForExitAsync().ConfigureAwait(false);
                return null;
            }

            return process.ExitCode == 0 && File.Exists(path) ? ReadFile(path) : null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static WindowsBatteryReport ReadFile(string path)
    {
        using var file = File.OpenRead(path);
        return Read(file, DateTimeOffset.UtcNow, BatteryHistory.Now);
    }

    internal static WindowsBatteryReport Read(Stream stream, DateTimeOffset utcNow, TimeSpan now)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 4_000_000,
        });
        var root = XDocument.Load(reader).Root;
        XNamespace ns = "http://schemas.microsoft.com/battery/2012";
        var usage = root is not null && root.Name == ns + "BatteryReport" ? root.Element(ns + "RecentUsage") : null;
        if (usage is null)
            throw new InvalidDataException("The XML file does not contain Windows battery usage history.");

        var start = utcNow.AddHours(-24);
        var entries = usage.Elements(ns + "UsageEntry")
            .Select(entry => (Entry: entry, Timestamp: ReadTimestamp(entry)))
            .Where(row => row.Timestamp.HasValue && row.Timestamp.Value <= utcNow)
            .OrderBy(row => row.Timestamp).ToArray();

        var points = new List<Point>();
        var intervals = new List<Interval>();
        for (var i = 0; i < entries.Length; i++)
        {
            var (entry, rawTimestamp) = entries[i];
            var timestamp = rawTimestamp!.Value;
            if (timestamp >= start && ReadLevel(entry) is { } level)
                points.Add(new Point(now + (timestamp - utcNow), level));

            var ac = (string?)entry.Attribute("Ac");
            if ((string?)entry.Attribute("EntryType") != "Active" || ac is not ("0" or "1")
                || !long.TryParse((string?)entry.Attribute("Duration"), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
                continue;

            var boundary = i + 1 < entries.Length ? entries[i + 1].Timestamp!.Value : utcNow;
            var end = timestamp.AddTicks(Math.Min(ticks, (boundary - timestamp).Ticks));
            var clippedStart = timestamp < start ? start : timestamp;
            if (end > clippedStart)
                intervals.Add(new Interval(now + (clippedStart - utcNow), now + (end - utcNow), ac == "0"));
        }

        return new WindowsBatteryReport(points.ToArray(), intervals.ToArray());
    }

    private static DateTimeOffset? ReadTimestamp(XElement entry) => DateTimeOffset.TryParse(
        (string?)entry.Attribute("Timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value : null;

    private static int? ReadLevel(XElement entry)
    {
        if (!int.TryParse((string?)entry.Attribute("ChargeCapacity"), NumberStyles.None, CultureInfo.InvariantCulture, out var capacity)
            || !int.TryParse((string?)entry.Attribute("FullChargeCapacity"), NumberStyles.None, CultureInfo.InvariantCulture, out var fullCapacity)
            || fullCapacity <= 0)
            return null;

        return (int)Math.Min(100, Math.Round(capacity * 100.0 / fullCapacity));
    }
}
