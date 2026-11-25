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
    private const string EnergySaverKey = "WindowsEnergySaver";
    private const string PowerEfficiencyKey = "WindowsPowerEfficiency";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;
    private readonly Func<Task<PowerAdapterStatus>> _getPower;
    private readonly Func<BatterySaverAction, Task<string?>> _getSetting;
    private readonly Func<string, Setting> _getOperation;
    private readonly SavedState _state;
    private readonly PowerStateListener? _powerStateListener;

    private sealed class SavedState
    {
        public BatterySaverAction Selection { get; set; } = BatterySaverAction.QuietMode | BatterySaverAction.RefreshRate | BatterySaverAction.Brightness | BatterySaverAction.Keyboard;
        public List<SavedChange> Changes { get; set; } = [];
        public bool WindowsEnergySaverChoiceSaved { get; set; }
        public bool WindowsPowerEfficiencyChoiceSaved { get; set; }
    }

    private sealed record SavedChange(string Setting, BatterySaverAction Action, JToken Original, JToken Applied);
    internal sealed record Setting(Func<Task<JToken?>> Read, Func<JToken, Task> Write, Func<JToken, Task<JToken?>> GetTarget);

    internal BatterySaverService(PowerStateListener powerStateListener, string path)
        : this(path, Power.IsPowerAdapterConnectedAsync, GetSettingAsync, GetOperation)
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
        if (!_state.WindowsEnergySaverChoiceSaved)
            _state.Selection |= BatterySaverAction.WindowsEnergySaver;
        if (!_state.WindowsPowerEfficiencyChoiceSaved)
            _state.Selection |= BatterySaverAction.WindowsPowerEfficiency;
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

    public event EventHandler? Changed;
    public bool IsAvailable { get; }
    public bool IsActive => IsAvailable && _state.Changes.Count > 0;
    public bool IsBusy { get; private set; }
    public BatterySaverAction Selection => _state.Selection;
    public string Status { get; private set; } = string.Empty;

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

    public Task SaveSelectionAsync(BatterySaverAction selection) => RunAsync(() =>
    {
        var previous = _state.Selection;
        var previousChoiceSaved = _state.WindowsEnergySaverChoiceSaved;
        var previousPowerEfficiencyChoiceSaved = _state.WindowsPowerEfficiencyChoiceSaved;
        _state.Selection = selection;
        _state.WindowsEnergySaverChoiceSaved = true;
        _state.WindowsPowerEfficiencyChoiceSaved = true;
        try
        {
            Save();
            Status = string.Empty;
        }
        catch
        {
            _state.Selection = previous;
            _state.WindowsEnergySaverChoiceSaved = previousChoiceSaved;
            _state.WindowsPowerEfficiencyChoiceSaved = previousPowerEfficiencyChoiceSaved;
            throw;
        }

        return Task.CompletedTask;
    });

    public Task ToggleAsync() => RunAsync(() => IsActive ? RestoreAsync() : ApplyAsync(Selection));

    public Task EnableAsync(BatterySaverAction selection) => RunAsync(() => IsActive ? Task.CompletedTask : ApplyAsync(selection));

    public Task DisableAsync() => RunAsync(() => IsActive ? RestoreAsync() : Task.CompletedTask);

    public Task RestoreIfPluggedInAsync() => RunAsync(async () =>
    {
        if (IsActive && await _getPower().ConfigureAwait(false) != PowerAdapterStatus.Disconnected)
            await RestoreAsync().ConfigureAwait(false);
    });

    private async Task RunAsync(Func<Task> action)
    {
        if (!IsAvailable)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            IsBusy = true;
            Changed?.Invoke(this, EventArgs.Empty);
            await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            PluginLog.Trace($"Battery Saver operation failed.", ex);
            Status = Resource.Saver_Error;
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ApplyAsync(BatterySaverAction selection)
    {
        if (await _getPower().ConfigureAwait(false) != PowerAdapterStatus.Disconnected)
        {
            Status = Resource.Saver_Unplug;
            return;
        }

        var failed = new List<string>();
        // Apply the configured power mode before Energy saver takes over the effective mode.
        var actions = Enum.GetValues<BatterySaverAction>()
            .Where(a => a != BatterySaverAction.None && selection.HasFlag(a))
            .OrderBy(a => a == BatterySaverAction.WindowsEnergySaver);
        foreach (var action in actions)
        {
            try
            {
                var key = await _getSetting(action).ConfigureAwait(false);
                if (key is null)
                    continue;

                var operation = _getOperation(key);
                var original = await operation.Read().ConfigureAwait(false);
                var target = original is null ? null : await operation.GetTarget(original).ConfigureAwait(false);
                if (original is null || target is null || JToken.DeepEquals(original, target))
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
                if (applied is null || JToken.DeepEquals(applied, original))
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
            catch (Exception ex)
            {
                PluginLog.Trace($"Could not apply Battery Saver action {action}.", ex);
                failed.Add(GetActionName(action));
            }
        }

        Status = FormatResults((Resource.Saver_ApplyFailed, failed));
    }

    private async Task RestoreAsync()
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

        Status = FormatResults(
            (Resource.Saver_Restored, restored),
            (Resource.Saver_Kept, unchanged),
            (Resource.Saver_RestoreFailed, failed));
    }

    private static string FormatResults(params (string Format, List<string> Items)[] lines) => string.Join(Environment.NewLine,
        lines.Where(line => line.Items.Count > 0).Select(line => string.Format(line.Format, string.Join(", ", line.Items))));

    private void Save()
    {
        var pending = _path + ".tmp";
        File.WriteAllText(pending, JsonConvert.SerializeObject(_state));
        File.Move(pending, _path, overwrite: true);
    }

    private static async Task<string?> GetSettingAsync(BatterySaverAction action) => action switch
    {
        BatterySaverAction.QuietMode => await IoCContainer.Resolve<PowerModeFeature>().IsSupportedAsync().ConfigureAwait(false) ? "Quiet" : null,
        BatterySaverAction.RefreshRate => "RefreshRate",
        BatterySaverAction.Brightness => "Brightness",
        BatterySaverAction.Keyboard => await GetKeyboardSettingAsync().ConfigureAwait(false),
        BatterySaverAction.WindowsEnergySaver => WindowsEnergySaver.IsSupported ? EnergySaverKey : null,
        BatterySaverAction.WindowsPowerEfficiency => WindowsBatteryPowerMode.IsSupported ? PowerEfficiencyKey : null,
        _ => null,
    };

    private static async Task<string?> GetKeyboardSettingAsync()
    {
        if (await IoCContainer.Resolve<SpectrumKeyboardBacklightController>().IsSupportedAsync().ConfigureAwait(false))
            return "Spectrum";
        if (await IoCContainer.Resolve<RGBKeyboardBacklightController>().IsSupportedAsync().ConfigureAwait(false))
            return "RGB";
        if (await IoCContainer.Resolve<WhiteKeyboardBacklightFeature>().IsSupportedAsync().ConfigureAwait(false))
            return "White";
        if (await IoCContainer.Resolve<OneLevelWhiteKeyboardBacklightFeature>().IsSupportedAsync().ConfigureAwait(false))
            return "WhiteToggle";

        return null;
    }

    private static Setting GetOperation(string key) => key switch
    {
        "Quiet" => FeatureSetting(IoCContainer.Resolve<PowerModeFeature>(), PowerModeState.Quiet),
        "RefreshRate" => RefreshRateSetting(),
        "Brightness" => MakeSetting<int>(
            () => Task.FromResult(WindowsBatteryBrightness.Read()),
            value =>
            {
                WindowsBatteryBrightness.Write(value);
                return Task.CompletedTask;
            },
            value => Task.FromResult<int?>(Math.Min(value, BrightnessLimit))),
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
