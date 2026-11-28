using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Automation;
using LenovoLegionToolkit.Lib.Automation.Steps;
using Newtonsoft.Json;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

public enum BatterySaverCommand { Enable, Restore }

[method: JsonConstructor]
public sealed class BatterySaverStep(BatterySaverCommand command, int actions) : IAutomationStep
{
    internal const BatterySaverAction WindowsActions = BatterySaverAction.WindowsEnergySaver | BatterySaverAction.WindowsPowerEfficiency;
    internal static BatterySaverAction DefaultSelection => WindowsEnergySaver.IsSupported
        ? BatterySaverAction.WindowsEnergySaver
        : WindowsBatteryPowerMode.IsSupported ? BatterySaverAction.WindowsPowerEfficiency : BatterySaverAction.None;

    public BatterySaverCommand Command { get; } = command;
    public int Actions { get; } = actions;

    public Task<bool> IsSupportedAsync() => Task.FromResult(BatterySaverProvider.IsAvailable);

    public IAutomationStep DeepCopy() => new BatterySaverStep(Command, Actions);

    public Task RunAsync(AutomationContext context, AutomationEnvironment environment, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return BatterySaverProvider.RunAsync(Command, (BatterySaverAction)Actions);
    }
}
