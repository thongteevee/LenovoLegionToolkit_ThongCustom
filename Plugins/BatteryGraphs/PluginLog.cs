using System;
using LenovoLegionToolkit.Lib.Station.Logging;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

// Routes plugin logging through the host-provided logger, which writes to plugin_{pluginId}.log.
internal static class PluginLog
{
    public static IExtensionLogger? Logger { get; set; }

    public static void Trace(string message, Exception? exception = null)
    {
        if (exception is null)
            Logger?.Trace(message);
        else
            Logger?.Error(message, exception);
    }
}
