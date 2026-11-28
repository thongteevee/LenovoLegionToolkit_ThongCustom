using System;
using System.IO;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Station.Core;
using LenovoLegionToolkit.Lib.Station.Logging;
using LenovoLegionToolkit.Lib.Station.Services;
using LenovoLegionToolkit.Plugins.BatterySaver.Resources;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

public sealed class BatterySaverProvider : IExtensionProvider
{
    private const string PluginId = "BatterySaver";
    private static BatterySaverService? _saver;
    private static IExtensionLogger? _logger;

    internal static bool IsAvailable => _saver?.IsAvailable == true;

    public void Initialize(IExtensionContext context)
    {
        PluginLog.Logger = context.Logger;
        var storage = context.GetPluginStoragePath(PluginId);
        var saver = new BatterySaverService(IoCContainer.Resolve<PowerStateListener>(), Path.Combine(storage, "battery-saver.json"));
        _saver = saver;
        _logger = context.Logger;
        context.AutomationSteps.Register(new ExtensionAutomationStepInfo
        {
            StepType = typeof(BatterySaverStep),
            ControlType = typeof(BatterySaverStepControl),
            // The host only lists factories that return a step. Keep the editor for saved workflows.
            Factory = () => new object(),
        });
        context.AutomationSteps.Register(new ExtensionAutomationStepInfo
        {
            StepType = typeof(WindowsEnergySaverStep),
            ControlType = typeof(WindowsEnergySaverStepControl),
            Factory = () => new WindowsEnergySaverStep(ToggleState.On),
        });
        context.AutomationSteps.Register(new ExtensionAutomationStepInfo
        {
            StepType = typeof(WindowsPowerModeStep),
            ControlType = typeof(WindowsPowerModeStepControl),
            Factory = () => new WindowsPowerModeStep(WindowsPowerMode.BestPowerEfficiency),
        });
        context.Logger.Trace("Windows Energy saver and Windows Power Mode registered in Actions.");
        _ = saver.RestoreIfPluggedInAsync();
    }

    internal static BatterySaverService Saver => _saver ?? throw new InvalidOperationException(Resource.Saver_Error);

    // Throws when the run was refused or something failed, so the Actions page reports it instead of looking successful.
    internal static async Task RunAsync(BatterySaverCommand command, BatterySaverAction selection)
    {
        if (_saver is not { } saver)
            throw new InvalidOperationException(Resource.Saver_Error);

        var result = command switch
        {
            BatterySaverCommand.Enable => await saver.EnableAsync(selection).ConfigureAwait(false),
            BatterySaverCommand.Restore => await saver.DisableAsync().ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };

        if (!string.IsNullOrEmpty(result.Status))
            _logger?.Trace(result.Status);

        if (result.Failed)
            throw new InvalidOperationException(result.Status);
    }

    public Task ExecuteAsync(string action, params object[] args) => Task.CompletedTask;

    public object? GetData(string key) => key switch
    {
        nameof(ExtensionDataKey.Capability) => PluginId,
        nameof(ExtensionDataKey.Version) => typeof(BatterySaverProvider).Assembly.GetName().Version?.ToString(),
        _ => null,
    };

    public void SetData(string key, object? value) { }

    public async ValueTask DisposeAsync()
    {
        if (_saver is { } saver)
        {
            saver.Dispose();
            await saver.RestoreIfPluggedInAsync().ConfigureAwait(false);
        }

        _saver = null;
        _logger = null;
        PluginLog.Logger = null;
    }
}
