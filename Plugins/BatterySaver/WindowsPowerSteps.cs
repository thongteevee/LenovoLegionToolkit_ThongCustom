using System;
using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.Lib.Controllers;
using LenovoLegionToolkit.Lib.Settings;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Plugins.BatterySaver.Resources;
using Newtonsoft.Json;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

[method: JsonConstructor]
public sealed class WindowsEnergySaverStep(ToggleState state) : IAutomationStep<ToggleState>
{
    public ToggleState State { get; } = state;

    public Task<bool> IsSupportedAsync() => Task.FromResult(WindowsEnergySaver.IsSupported);
    public Task<ToggleState[]> GetAllStatesAsync() => Task.FromResult<ToggleState[]>([ToggleState.Off, ToggleState.On]);
    public IAutomationStep DeepCopy() => new WindowsEnergySaverStep(State);

    public Task RunAsync(AutomationContext context, AutomationEnvironment environment, CancellationToken token)
    {
        var target = State switch
        {
            ToggleState.On => WindowsEnergySaver.AlwaysOn,
            ToggleState.Off => WindowsEnergySaver.AlwaysOff,
            _ => throw new ArgumentOutOfRangeException(nameof(State)),
        };

        return BatterySaverProvider.Saver.SetWindowsSettingAsync(BatterySaverAction.WindowsEnergySaver, () =>
        {
            var current = WindowsEnergySaver.ReadOverride();
            if (current != target)
                WindowsEnergySaver.WriteOverride(target);
            if (WindowsEnergySaver.ReadOverride() != target)
                throw new InvalidOperationException(Resource.WindowsSettingNotApplied);
            return Task.CompletedTask;
        }, token);
    }
}

[method: JsonConstructor]
public sealed class WindowsPowerModeStep(WindowsPowerMode state) : IAutomationStep<WindowsPowerMode>
{
    public WindowsPowerMode State { get; } = state;

    public Task<bool> IsSupportedAsync() => Task.FromResult(WindowsBatteryPowerMode.IsSupported && WindowsBatteryPowerMode.IsAcSupported);
    public Task<WindowsPowerMode[]> GetAllStatesAsync() => Task.FromResult(Enum.GetValues<WindowsPowerMode>());
    public IAutomationStep DeepCopy() => new WindowsPowerModeStep(State);

    public async Task RunAsync(AutomationContext context, AutomationEnvironment environment, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IoCContainer.Resolve<ApplicationSettings>().Store.PowerModeMappingMode == PowerModeMappingMode.WindowsPowerMode)
            throw new InvalidOperationException(Resource.WindowsPowerModeMappingEnabled);

        var onBattery = await Power.IsPowerAdapterConnectedAsync().ConfigureAwait(false) == PowerAdapterStatus.Disconnected;
        var target = WindowsPowerModeController.GuidForWindowsPowerMode(State);
        await BatterySaverProvider.Saver.SetWindowsSettingAsync(
            onBattery ? BatterySaverAction.WindowsPowerEfficiency : BatterySaverAction.None, () =>
            {
                if (WindowsBatteryPowerMode.ReadForPowerSource(onBattery) != target)
                    WindowsBatteryPowerMode.WriteForPowerSource(target, onBattery);
                if (WindowsBatteryPowerMode.ReadForPowerSource(onBattery) != target)
                    throw new InvalidOperationException(Resource.WindowsSettingNotApplied);
                return Task.CompletedTask;
            }, token).ConfigureAwait(false);
    }
}
