using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Controllers;
using LenovoLegionToolkit.Lib.Features;
using LenovoLegionToolkit.Lib.Features.WhiteKeyboardBacklight;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Settings;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using LenovoLegionToolkit.Plugins.BatterySaver.Resources;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

[Flags]
internal enum BatterySaverAction
{
    None = 0,
    QuietMode = 1,
    RefreshRate = 2,
    Brightness = 4,
    Keyboard = 8,
    WindowsEnergySaver = 16,
    WindowsPowerEfficiency = 32,
}

internal sealed class BatterySaverService : IDisposable
{
    private const int BrightnessLimit = 35;
    private const string BrightnessKeyPrefix = "Brightness:";
    private const string EnergySaverKey = "WindowsEnergySaver";
    private const string PowerEfficiencyKey = "WindowsPowerEfficiency";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;
    private readonly Func<Task<PowerAdapterStatus>> _getPower;
    private readonly Func<BatterySaverAction, Task<string?>> _getSetting;
    private readonly Func<string, Setting> _getOperation;
    private readonly SavedState _state;
    private readonly PowerStateListener? _powerStateListener;

    // Older state files also carry Selection/ChoiceSaved fields from the in-app version; they are ignored.
    private sealed class SavedState
    {
        public List<SavedChange> Changes { get; set; } = [];
    }

    // Thrown by a setting lookup when the action deliberately is not applied on this system.
    internal sealed class SkippedException(string reason) : Exception(reason);

    private sealed record SavedChange(string Setting, BatterySaverAction Action, JToken Original, JToken Applied);
    internal sealed record Setting(Func<Task<JToken?>> Read, Func<JToken, Task> Write, Func<JToken, Task<JToken?>> GetTarget);
    internal readonly record struct RunResult(string? Status, bool Failed = false);

    internal BatterySaverService(PowerStateListener powerStateListener, string path)
        : this(path, Power.IsPowerAdapterConnectedAsync, action => Task.FromResult(GetSetting(action)), GetOperation)
    {
        _powerStateListener = powerStateListener;
        _powerStateListener.Changed += PowerStateChanged;
    }

    public void Dispose()
    {
        if (_powerStateListener is not null)
            _powerStateListener.Changed -= PowerStateChanged;
    }

    private async void PowerStateChanged(object? sender, PowerStateListener.ChangedEventArgs e)
    {
        if ((e.PowerAdapterStateChanged || e.PowerStateEvent == PowerStateEvent.Resume) && (IsActive || IsBusy))
            await RestoreIfPluggedInAsync().ConfigureAwait(false);
    }

    internal BatterySaverService(string path, Func<Task<PowerAdapterStatus>> getPower,
        Func<BatterySaverAction, Task<string?>> getSetting, Func<string, Setting> getOperation)
    {
        _path = path;
        _getPower = getPower;
        _getSetting = getSetting;
        _getOperation = getOperation;
        _state = Load(path, out var available);
        IsAvailable = available;
    }

    private static SavedState Load(string path, out bool available)
    {
        available = true;
        try
        {
            if (!File.Exists(path))
                return new SavedState();

            var state = JsonConvert.DeserializeObject<SavedState>(File.ReadAllText(path));
            if (state?.Changes is null || state.Changes.Any(change => change is null))
                throw new InvalidDataException("Battery Saver settings are incomplete.");

            return state;
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Could not read Battery Saver settings.", ex);
        }

        // Keep the unreadable file for troubleshooting and start over, instead of disabling Battery Saver for good.
        try
        {
            File.Move(path, $"{path}.{DateTime.Now:yyyyMMddHHmmss}.bad", overwrite: true);
            PluginLog.Trace($"Moved unreadable Battery Saver settings aside and reset them.");
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Could not move unreadable Battery Saver settings aside.", ex);
            available = false;
        }

        return new SavedState();
    }

    public bool IsAvailable { get; }
    public bool IsActive => IsAvailable && _state.Changes.Count > 0;
    public bool IsBusy { get; private set; }

    public static string GetActionName(BatterySaverAction action) => action switch
    {
        BatterySaverAction.QuietMode => Resource.Saver_Quiet,
        BatterySaverAction.RefreshRate => Resource.Saver_RefreshRate,
        BatterySaverAction.Brightness => Resource.Saver_Brightness,
        BatterySaverAction.Keyboard => Resource.Saver_Keyboard,
        BatterySaverAction.WindowsEnergySaver => Resource.Saver_WindowsEnergySaver,
        BatterySaverAction.WindowsPowerEfficiency => LenovoLegionToolkit.Lib.Resources.Resource.BestPowerEfficiency,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    // Applies the selected actions that are not already active, so a second "Turn on" can add options.
    public Task<RunResult> EnableAsync(BatterySaverAction selection) => RunAsync(() => ApplyAsync(selection));

    public Task<RunResult> DisableAsync() => RunAsync(() => IsActive ? RestoreAsync() : Task.FromResult(default(RunResult)));

    // Explicit automation writes take ownership from any earlier, temporary Battery Saver change.
    internal async Task SetWindowsSettingAsync(BatterySaverAction action, Func<Task> write, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await write().ConfigureAwait(false);

            var changeIndex = _state.Changes.FindIndex(change => change.Action == action);
            if (changeIndex < 0)
                return;

            var change = _state.Changes[changeIndex];
            _state.Changes.RemoveAt(changeIndex);
            try { Save(); }
            catch
            {
                _state.Changes.Insert(changeIndex, change);
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RestoreIfPluggedInAsync() => RunAsync(async () =>
        IsActive && await _getPower().ConfigureAwait(false) != PowerAdapterStatus.Disconnected
            ? await RestoreAsync().ConfigureAwait(false) : default);

    private async Task<RunResult> RunAsync(Func<Task<RunResult>> action)
    {
        if (!IsAvailable)
            return new RunResult(Resource.Saver_Error, Failed: true);

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            IsBusy = true;
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Battery Saver operation failed.", ex);
            return new RunResult(Resource.Saver_Error, Failed: true);
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    private async Task<RunResult> ApplyAsync(BatterySaverAction selection)
    {
        selection &= BatterySaverStep.WindowsActions;
        if (selection == BatterySaverAction.None)
            return default; // Older steps may have selected only built-in Toolkit actions.

        if (await _getPower().ConfigureAwait(false) != PowerAdapterStatus.Disconnected)
            return new RunResult(Resource.Saver_Unplug, Failed: true);

        var failed = new List<string>();
        var skipped = new List<string>();
        // Apply the configured power mode before Energy saver takes over the effective mode.
        var actions = Enum.GetValues<BatterySaverAction>()
            .Where(a => a != BatterySaverAction.None && selection.HasFlag(a) && !_state.Changes.Any(change => change.Action == a))
            .OrderBy(a => a == BatterySaverAction.WindowsEnergySaver);
        foreach (var action in actions)
        {
            try
            {
                var key = await _getSetting(action).ConfigureAwait(false);
                if (key is null)
                    throw new InvalidOperationException("This Windows setting is unavailable.");

                var operation = _getOperation(key);
                var original = await operation.Read().ConfigureAwait(false);
                var target = original is null ? null : await operation.GetTarget(original).ConfigureAwait(false);
                if (original is null || target is null)
                    throw new InvalidOperationException("This Windows setting is unavailable.");
                if (JToken.DeepEquals(original, target))
                    continue;

                var change = new SavedChange(key, action, original, target);
                _state.Changes.Add(change);
                try { Save(); }
                catch
                {
                    _state.Changes.Remove(change);
                    throw;
                }

                await operation.Write(target).ConfigureAwait(false);

                // Hardware can round or adjust the requested value, so remember what the setting actually became.
                // Restore compares against this value; a stale target would make it look like a manual change.
                var applied = await operation.Read().ConfigureAwait(false);
                if (applied is null)
                    throw new InvalidOperationException("The new Battery Saver setting could not be verified.");

                if (JToken.DeepEquals(applied, original))
                {
                    _state.Changes.Remove(change);
                    Save();
                    throw new InvalidOperationException("The Battery Saver setting did not change.");
                }

                if (!JToken.DeepEquals(applied, target))
                {
                    var index = _state.Changes.IndexOf(change);
                    _state.Changes[index] = change with { Applied = applied };
                    try { Save(); }
                    catch
                    {
                        _state.Changes[index] = change;
                        throw;
                    }
                }
            }
            catch (SkippedException ex)
            {
                PluginLog.Trace($"Skipped Battery Saver action {action}: {ex.Message}");
                skipped.Add(GetActionName(action));
            }
            catch (Exception ex)
            {
                PluginLog.Trace($"Could not apply Battery Saver action {action}.", ex);
                failed.Add(GetActionName(action));
            }
        }

        return new RunResult(FormatResults((Resource.Saver_ApplyFailed, failed), (Resource.Saver_SkippedPowerMode, skipped)),
            failed.Count > 0 || skipped.Count > 0);
    }

    private async Task<RunResult> RestoreAsync()
    {
        var restored = new List<string>();
        var unchanged = new List<string>();
        var failed = new List<string>();
        foreach (var change in _state.Changes.AsEnumerable().Reverse().ToArray())
        {
            var name = GetActionName(change.Action);
            try
            {
                var operation = _getOperation(change.Setting);
                var current = await operation.Read().ConfigureAwait(false) ?? throw new InvalidOperationException("The current setting is unavailable.");
                if (JToken.DeepEquals(current, change.Applied))
                {
                    await operation.Write(change.Original).ConfigureAwait(false);
                    if (!JToken.DeepEquals(await operation.Read().ConfigureAwait(false), change.Original))
                        throw new InvalidOperationException("The original setting could not be verified.");

                    restored.Add(name);
                }
                else
                {
                    unchanged.Add(name);
                }

                _state.Changes.Remove(change);
                try { Save(); }
                catch
                {
                    _state.Changes.Add(change);
                    throw;
                }
            }
            catch (Exception ex)
            {
                PluginLog.Trace($"Could not restore Battery Saver action {change.Action}.", ex);
                failed.Add(name);
            }
        }

        return new RunResult(FormatResults(
            (Resource.Saver_Restored, restored),
            (Resource.Saver_Kept, unchanged),
            (Resource.Saver_RestoreFailed, failed)), failed.Count > 0);
    }

    private static string FormatResults(params (string Format, List<string> Items)[] lines) => string.Join(Environment.NewLine,
        lines.Where(line => line.Items.Count > 0).Select(line => string.Format(line.Format, string.Join(", ", line.Items))));

    private void Save()
    {
        var pending = _path + ".tmp";
        File.WriteAllText(pending, JsonConvert.SerializeObject(_state));
        File.Move(pending, _path, overwrite: true);
    }

    private static string? GetSetting(BatterySaverAction action) => action switch
    {
        BatterySaverAction.WindowsEnergySaver => WindowsEnergySaver.IsSupported ? EnergySaverKey : null,
        BatterySaverAction.WindowsPowerEfficiency => GetPowerEfficiencySetting(),
        _ => null,
    };

    private static string? GetPowerEfficiencySetting()
    {
        if (!WindowsBatteryPowerMode.IsSupported)
            return null;

        // When Toolkit maps its power modes to Windows power modes, it re-applies its own mode a moment after
        // Quiet mode changes, which would silently replace this setting. Don't fight it; report it instead.
        if (IoCContainer.Resolve<ApplicationSettings>().Store.PowerModeMappingMode == PowerModeMappingMode.WindowsPowerMode)
            throw new SkippedException("Toolkit is managing the Windows power mode.");

        return PowerEfficiencyKey;
    }

    // Keep the legacy setting keys readable so outstanding changes can still be restored after an upgrade.
    private static Setting GetOperation(string key) => key switch
    {
        "Quiet" => FeatureSetting(IoCContainer.Resolve<PowerModeFeature>(), PowerModeState.Quiet),
        "RefreshRate" => RefreshRateSetting(),
        "Brightness" => BrightnessSetting(WindowsBatteryBrightness.GetActiveScheme()), // Earlier journals recorded the active plan implicitly.
        _ when key.StartsWith(BrightnessKeyPrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(key.AsSpan(BrightnessKeyPrefix.Length), "D", out var plan) => BrightnessSetting(plan),
        "Spectrum" => SpectrumSetting(IoCContainer.Resolve<SpectrumKeyboardBacklightController>()),
        "RGB" => RgbSetting(IoCContainer.Resolve<RGBKeyboardBacklightController>()),
        "White" => FeatureSetting(IoCContainer.Resolve<WhiteKeyboardBacklightFeature>(), WhiteKeyboardBacklightState.Off),
        "WhiteToggle" => FeatureSetting(IoCContainer.Resolve<OneLevelWhiteKeyboardBacklightFeature>(), OneLevelWhiteKeyboardBacklightState.Off),
        EnergySaverKey => MakeSetting<int>(
            () => Task.FromResult(WindowsEnergySaver.ReadOverride()),
            value =>
            {
                WindowsEnergySaver.WriteOverride(value);
                return Task.CompletedTask;
            },
            _ => Task.FromResult<int?>(WindowsEnergySaver.AlwaysOn)),
        PowerEfficiencyKey => MakeSetting<Guid>(
            () => Task.FromResult(WindowsBatteryPowerMode.Read()),
            mode =>
            {
                WindowsBatteryPowerMode.Write(mode);
                return Task.CompletedTask;
            },
            _ => Task.FromResult<Guid?>(WindowsPowerModeController.GuidForWindowsPowerMode(WindowsPowerMode.BestPowerEfficiency))),
        _ => throw new InvalidDataException("Unknown Battery Saver setting."),
    };

    private static Setting BrightnessSetting(Guid plan) => MakeSetting<int>(
        () => Task.FromResult(WindowsBatteryBrightness.Read(plan)),
        value =>
        {
            WindowsBatteryBrightness.Write(plan, value);
            return Task.CompletedTask;
        },
        value => Task.FromResult<int?>(Math.Min(value, BrightnessLimit)));

    private static Setting FeatureSetting<T>(IFeature<T> feature, T target) where T : struct =>
        MakeSetting<T>(async () => await feature.GetStateAsync().ConfigureAwait(false), feature.SetStateAsync, _ => Task.FromResult<T?>(target));

    private static Setting SpectrumSetting(SpectrumKeyboardBacklightController controller) =>
        MakeSetting<int>(async () => await controller.GetBrightnessAsync().ConfigureAwait(false), controller.SetBrightnessAsync, _ => Task.FromResult<int?>(0));

    private static Setting RgbSetting(RGBKeyboardBacklightController controller) =>
        MakeSetting<RGBKeyboardBacklightPreset>(async () => (await controller.GetStateAsync().ConfigureAwait(false)).SelectedPreset,
            controller.SetPresetAsync, _ => Task.FromResult<RGBKeyboardBacklightPreset?>(RGBKeyboardBacklightPreset.Off));

    private static Setting RefreshRateSetting()
    {
        var feature = IoCContainer.Resolve<RefreshRateFeature>();
        return MakeSetting<RefreshRate>(async () =>
        {
            var current = await feature.GetStateAsync().ConfigureAwait(false);
            return current.Frequency > 0 ? current : null;
        }, feature.SetStateAsync, async current =>
        {
            var candidates = (await feature.GetAllStatesAsync().ConfigureAwait(false))
                .Where(rate => !rate.IsDynamic && rate.Frequency > 0 && rate.Frequency <= current.Frequency)
                .OrderBy(rate => Math.Abs(rate.Frequency - 60)).ThenBy(rate => rate.Frequency).ToArray();
            return candidates.Length == 0 ? null : candidates[0];
        });
    }

    private static Setting MakeSetting<T>(Func<Task<T?>> read, Func<T, Task> write, Func<T, Task<T?>> getTarget) where T : struct => new(
        async () => (await read().ConfigureAwait(false)) is { } value ? JToken.FromObject(value) : null,
        token => write(token.ToObject<T>()),
        async token => (await getTarget(token.ToObject<T>()).ConfigureAwait(false)) is { } target ? JToken.FromObject(target) : null);
}
