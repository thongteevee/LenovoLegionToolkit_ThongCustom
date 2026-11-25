using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;
using LenovoLegionToolkit.Plugins.BatteryGraphs.Resources;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

public partial class BatteryGraphsPage
{
    private readonly BatteryHistory? _data = BatteryGraphsProvider.History;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _sampling;

    public BatteryGraphsPage()
    {
        InitializeComponent();
        _range.SelectionChanged += (_, _) => UpdateHistory();
        UpdateHistory();
        _timer.Tick += SamplePower;
        Loaded += PageLoaded;
        Unloaded += PageUnloaded;
    }

    private void PageLoaded(object sender, RoutedEventArgs e)
    {
        if (_data is not null)
        {
            _data.Changed += HistoryChanged;
            _data.Interrupted += HistoryInterrupted;
            _ = _data.LoadWindowsReportAsync();
        }

        UpdateHistory();
        SamplePower(this, EventArgs.Empty);
    }

    private void PageUnloaded(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        if (_data is not null)
        {
            _data.Changed -= HistoryChanged;
            _data.Interrupted -= HistoryInterrupted;
        }

        _rate.AddSample(BatteryHistory.Now, null);
    }

    private void HistoryChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(UpdateHistory);

    private void HistoryInterrupted(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        _rate.AddSample(BatteryHistory.Now, null);
        UpdateHistory();
    });

    private void UpdateHistory()
    {
        var window = TimeSpan.FromHours(_range.SelectedIndex == 1 ? 1 : 24);
        var visibleReport = _history.SetSamples(_data?.GetSamples() ?? [], BatteryHistory.Now, window, _data?.GetWindowsReport());
        _reportLegend.Visibility = visibleReport ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void SamplePower(object? sender, EventArgs e)
    {
        if (_sampling)
            return;

        _sampling = true;
        _timer.Stop();
        try
        {
            var (timestamp, watts) = await Task.Run(() =>
            {
                var now = BatteryHistory.Now;
                double? value = BatteryReader.TryRead(out var battery) && battery.DischargeRate != int.MinValue
                    ? battery.DischargeRate / 1000.0
                    : null;
                return (now, value);
            });
            if (!IsLoaded)
                return;

            _rate.AddSample(timestamp, watts);
            _rateTitle.Text = watts switch { > 0 => Resource.Rate_Charging, < 0 => Resource.Rate_Discharging, _ => Resource.Rate_Default };
            _watts.Text = watts is { } value ? $"{value:+0.00;-0.00;0.00} {Resource.Watt}" : "—";
        }
        catch (Exception ex)
        {
            PluginLog.Trace(Resource.LiveRateError, ex);
            _rate.AddSample(BatteryHistory.Now, null);
            _rateTitle.Text = Resource.Rate_Default;
            _watts.Text = "—";
        }
        finally
        {
            _sampling = false;
            if (IsLoaded)
                _timer.Start();
        }
    }
}
