using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

internal enum BatteryActivity { Charging, UsingBattery, PluggedIn }

internal readonly record struct BatteryHistorySample(TimeSpan Timestamp, int Level, BatteryActivity Activity, bool StartsSegment);

internal sealed class BatteryHistory : IDisposable
{
    public static readonly TimeSpan MaximumGap = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReportRefreshInterval = TimeSpan.FromMinutes(30);

    // On the Windows .NET 9 target, TickCount64 includes time spent asleep or hibernating.
    public static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    private readonly PowerStateListener? _powerStateListener;
    private readonly object _gate = new();
    private readonly Queue<BatteryHistorySample> _samples = new();
    private Timer? _timer;
    private bool _suspended;
    private bool _startsSegment = true;
    private int _sampling;
    private int _segmentVersion;
    private TimeSpan? _lastReportAttempt;
    private bool _reportLoading;
    private bool _manualReport;
    private WindowsBatteryReport? _windowsReport;

    public BatteryHistory(PowerStateListener powerStateListener)
    {
        _powerStateListener = powerStateListener;
        powerStateListener.Changed += PowerState_Changed;
    }

    internal BatteryHistory() { }

    public event EventHandler? Changed;
    public event EventHandler? Interrupted;

    public void Start()
    {
        lock (_gate)
        {
            if (_timer is not null)
                return;

            // An exception escaping a timer callback would take down the whole Toolkit, so contain everything here.
            _timer = new Timer(_ =>
            {
                try { Capture(); }
                catch (Exception ex) { PluginLog.Trace("Battery history sampling failed.", ex); }
            }, null, TimeSpan.Zero, SampleInterval);
        }

        // The Windows battery report (powercfg) is loaded only once the Battery Graphs page is opened.
    }

    public BatteryHistorySample[] GetSamples()
    {
        lock (_gate)
            return _samples.ToArray();
    }

    public WindowsBatteryReport? GetWindowsReport()
    {
        lock (_gate)
            return _windowsReport;
    }

    public async Task LoadWindowsReportAsync()
    {
        lock (_gate)
        {
            var now = Now;
            if (_reportLoading || _manualReport || (_lastReportAttempt is { } last && now - last < ReportRefreshInterval))
                return;

            _reportLoading = true;
            _lastReportAttempt = now;
        }

        try
        {
            var report = await WindowsBatteryReport.GenerateAsync().ConfigureAwait(false);
            if (report is null)
                return;

            lock (_gate)
            {
                if (_manualReport)
                    return;
                _windowsReport = report;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Could not load the Windows battery report.", ex);
        }
        finally
        {
            lock (_gate)
                _reportLoading = false;
        }
    }

    public async Task<bool> ImportWindowsReportAsync(string path)
    {
        try
        {
            var report = await Task.Run(() => WindowsBatteryReport.ReadFile(path)).ConfigureAwait(false);
            if (report.Points.Length == 0 && report.Intervals.Length == 0)
                return false;

            lock (_gate)
            {
                _manualReport = true;
                _windowsReport = report;
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Could not import the Windows battery report.", ex);
            return false;
        }
    }

    private void PowerState_Changed(object? sender, PowerStateListener.ChangedEventArgs e)
    {
        if (e.PowerStateEvent is PowerStateEvent.Suspend or PowerStateEvent.Resume)
        {
            Break(e.PowerStateEvent == PowerStateEvent.Suspend);
            bool reportInUse;
            lock (_gate)
                reportInUse = _lastReportAttempt is not null;
            // Refresh after resume only if the page has asked for the report before.
            if (e.PowerStateEvent == PowerStateEvent.Resume && reportInUse)
                _ = Task.Run(LoadWindowsReportAsync);
        }
        else if (e.PowerAdapterStateChanged)
        {
            lock (_gate)
            {
                if (!_suspended)
                    _timer?.Change(TimeSpan.Zero, SampleInterval);
            }
        }
    }

    internal void Break(bool suspended)
    {
        lock (_gate)
        {
            _suspended = suspended;
            _startsSegment = true;
            _segmentVersion++;
            _timer?.Change(suspended ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, SampleInterval);
        }

        Interrupted?.Invoke(this, EventArgs.Empty);
    }

    private void Capture()
    {
        if (Interlocked.Exchange(ref _sampling, 1) != 0)
            return;

        var segmentVersion = Volatile.Read(ref _segmentVersion);
        try
        {
            Record(Now, BatteryReader.TryRead(out var battery) ? battery : null, segmentVersion);
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Could not record battery history.", ex);
            Record(Now, null, segmentVersion);
        }
        finally
        {
            Volatile.Write(ref _sampling, 0);
        }
    }

    internal void Record(TimeSpan timestamp, BatteryInformation? reading, int? segmentVersion = null)
    {
        lock (_gate)
        {
            if (_suspended || (segmentVersion.HasValue && segmentVersion != _segmentVersion))
                return;

            while (_samples.TryPeek(out var oldest) && timestamp - oldest.Timestamp > HistoryWindow)
                _samples.Dequeue();

            if (reading is { BatteryPercentage: >= 0 and <= 100 } battery)
            {
                var activity = battery.IsCharging && battery.DischargeRate > 0
                    ? BatteryActivity.Charging
                    : !battery.IsCharging || battery.DischargeRate is < 0 and not int.MinValue
                        ? BatteryActivity.UsingBattery
                        : BatteryActivity.PluggedIn;
                _samples.Enqueue(new BatteryHistorySample(timestamp, battery.BatteryPercentage, activity, _startsSegment));
                _startsSegment = false;
            }
            else
            {
                _startsSegment = true;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_powerStateListener is not null)
            _powerStateListener.Changed -= PowerState_Changed;

        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
