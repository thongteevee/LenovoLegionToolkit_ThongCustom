using System.Threading.Tasks;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Station.Core;
using LenovoLegionToolkit.Lib.Station.Services;
using LenovoLegionToolkit.Plugins.BatteryGraphs.Resources;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

public sealed class BatteryGraphsProvider : IExtensionProvider
{
    internal static BatteryHistory? History { get; private set; }

    public void Initialize(IExtensionContext context)
    {
        PluginLog.Logger = context.Logger;
        History = new BatteryHistory(IoCContainer.Resolve<PowerStateListener>());
        context.Navigation.Register(new ExtensionNavigationItem
        {
            Id = "battery-graphs",
            TitleGetter = () => Resource.Title,
            PageTag = "batteryGraphs",
            Icon = ExtensionIcon.Gauge,
            PageType = typeof(BatteryGraphsPage),
        });
        History.Start();
        context.Logger.Trace("Battery Graphs registered.");
    }

    public Task ExecuteAsync(string action, params object[] args) => Task.CompletedTask;

    public object? GetData(string key) => key switch
    {
        nameof(ExtensionDataKey.Capability) => "BatteryGraphs",
        nameof(ExtensionDataKey.Version) => typeof(BatteryGraphsProvider).Assembly.GetName().Version?.ToString(),
        _ => null,
    };

    public void SetData(string key, object? value) { }

    public ValueTask DisposeAsync()
    {
        History?.Dispose();
        History = null;
        PluginLog.Logger = null;
        return ValueTask.CompletedTask;
    }
}
