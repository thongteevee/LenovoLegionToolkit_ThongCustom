using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

// Reads and writes the active power plan's on-battery display brightness.
// Unlike the live WMI brightness, this value is not replaced by the AC brightness when the charger is connected,
// so Battery Saver can still recognise and restore its own change after the adapter is plugged in.
internal static partial class WindowsBatteryBrightness
{
    private static readonly Guid VideoSubgroup = new("7516b95f-f776-4464-8c53-06167f40cc99");
    private static readonly Guid BrightnessSetting = new("aded5e82-b909-4619-9949-f5d71dac0bcb");

    public static int? Read()
    {
        var scheme = GetActiveScheme();
        return PowerReadDCValueIndex(0, in scheme, in VideoSubgroup, in BrightnessSetting, out var value) == 0 && value <= 100
            ? (int)value
            : null;
    }

    public static void Write(int brightness)
    {
        if (brightness is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(brightness));

        var scheme = GetActiveScheme();
        ThrowIfFailed(PowerWriteDCValueIndex(0, in scheme, in VideoSubgroup, in BrightnessSetting, (uint)brightness));
        // Re-activating the scheme applies the new value immediately while on battery.
        ThrowIfFailed(PowerSetActiveScheme(0, in scheme));
    }

    private static Guid GetActiveScheme()
    {
        ThrowIfFailed(PowerGetActiveScheme(0, out var pointer));
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static void ThrowIfFailed(uint result)
    {
        if (result != 0)
            throw new Win32Exception((int)result);
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(nint userRootPowerKey, in Guid schemeGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadDCValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, out uint acValueIndex);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteDCValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, uint dcValueIndex);
}
