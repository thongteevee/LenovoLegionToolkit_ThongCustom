using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using LenovoLegionToolkit.Lib.Controllers;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

internal static partial class WindowsBatteryPowerMode
{
    public static bool IsSupported { get; } = HasPowerModeApi("DC");
    public static bool IsAcSupported { get; } = HasPowerModeApi("AC");

    private static bool HasPowerModeApi(string source)
    {
        if (!NativeLibrary.TryLoad("powrprof.dll", out var module))
            return false;

        try
        {
            return NativeLibrary.TryGetExport(module, $"PowerGetUserConfigured{source}PowerMode", out _)
                && NativeLibrary.TryGetExport(module, $"PowerSetUserConfigured{source}PowerMode", out _);
        }
        finally
        {
            NativeLibrary.Free(module);
        }
    }

    public static Guid? Read() => ReadForPowerSource(onBattery: true);

    public static Guid? ReadForPowerSource(bool onBattery)
    {
        if (!(onBattery ? IsSupported : IsAcSupported))
            return null;
        var result = onBattery ? PowerGetUserConfiguredDCPowerMode(out var mode) : PowerGetUserConfiguredACPowerMode(out mode);
        return result == 0 && WindowsPowerModeController.WindowsPowerModeNameFromGuid(mode) is not null ? mode : null;
    }

    public static void Write(Guid mode) => WriteForPowerSource(mode, onBattery: true);

    public static void WriteForPowerSource(Guid mode, bool onBattery)
    {
        if (!(onBattery ? IsSupported : IsAcSupported))
            throw new PlatformNotSupportedException();
        var result = onBattery ? PowerSetUserConfiguredDCPowerMode(in mode) : PowerSetUserConfiguredACPowerMode(in mode);
        if (result != 0)
            throw new Win32Exception((int)result);
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetUserConfiguredDCPowerMode(out Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetUserConfiguredDCPowerMode(in Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetUserConfiguredACPowerMode(out Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetUserConfiguredACPowerMode(in Guid mode);
}
