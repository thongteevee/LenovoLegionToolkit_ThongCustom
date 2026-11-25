using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using LenovoLegionToolkit.Lib.Controllers;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

internal static partial class WindowsBatteryPowerMode
{
    public static bool IsSupported { get; } = HasBatteryPowerModeApi();

    private static bool HasBatteryPowerModeApi()
    {
        if (!NativeLibrary.TryLoad("powrprof.dll", out var module))
            return false;

        try
        {
            return NativeLibrary.TryGetExport(module, "PowerGetUserConfiguredDCPowerMode", out _)
                && NativeLibrary.TryGetExport(module, "PowerSetUserConfiguredDCPowerMode", out _);
        }
        finally
        {
            NativeLibrary.Free(module);
        }
    }

    public static Guid? Read() =>
        IsSupported && PowerGetUserConfiguredDCPowerMode(out var mode) == 0
            && WindowsPowerModeController.WindowsPowerModeNameFromGuid(mode) is not null ? mode : null;

    public static void Write(Guid mode)
    {
        var result = PowerSetUserConfiguredDCPowerMode(in mode);
        if (result != 0)
            throw new Win32Exception((int)result);
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetUserConfiguredDCPowerMode(out Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetUserConfiguredDCPowerMode(in Guid mode);
}
