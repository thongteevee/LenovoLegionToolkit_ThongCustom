using System;
using System.Runtime.InteropServices;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

internal static partial class WindowsEnergySaver
{
    // Windows 11 24H2 and later use this notification for the Energy saver override.
    // It is a Windows implementation detail, so require the expected payload before writing.
    private static readonly ulong OverrideNotification = 0x41C6013DA3BC3075;
    public const int AlwaysOn = 1;
    public const int AlwaysOff = 2;

    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100);

    public static int? ReadOverride()
    {
        if (!IsSupported)
            return null;

        uint size = sizeof(int);
        var status = NtQueryWnfStateData(in OverrideNotification, 0, 0, out _, out var value, ref size);
        return status == 0 && size == sizeof(int) && value is >= 0 and <= 2 ? value : null;
    }

    public static void WriteOverride(int value)
    {
        if (value is < 0 or > 2 || ReadOverride() is null)
            throw new InvalidOperationException("The Windows Energy saver override is unavailable.");

        var status = RtlPublishWnfStateData(OverrideNotification, 0, in value, sizeof(int), 0);
        if (status != 0)
            throw new InvalidOperationException($"Windows rejected the Energy saver override (0x{status:X8}).");
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryWnfStateData(in ulong name, nint typeId, nint scope, out uint stamp, out int data, ref uint size);

    [LibraryImport("ntdll.dll")]
    private static partial int RtlPublishWnfStateData(ulong name, nint typeId, in int data, uint size, nint scope);
}
