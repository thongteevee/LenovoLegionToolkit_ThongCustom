using System;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.System;

namespace LenovoLegionToolkit.Plugins.BatteryGraphs;

internal static class BatteryReader
{
    // Uses GetBatteryInformation, which every plugin-capable host exposes.
    // TryGetBatteryInformation only exists in newer hosts; calling it fails to bind on 2.36.
    public static bool TryRead(out BatteryInformation information)
    {
        try
        {
            information = Battery.GetBatteryInformation();
            return true;
        }
        catch (Exception ex) when (ex is not MissingMethodException and not TypeLoadException)
        {
            information = default;
            return false;
        }
    }
}
