# Battery plugins for Lenovo Legion Toolkit

These two plugins use the Toolkit plugin API. The verification harness runs against Lenovo Legion Toolkit 2.36.0.0 assemblies and a stock host built from the v2.38.0.0 source. You can load either plugin independently.

| Plugin | Where it appears | What it does |
| --- | --- | --- |
| Battery Graphs | **Battery Graphs** in navigation | Shows live charging and discharging power and a 24-hour or one-hour battery history. Windows battery report readings fill gaps in local history. |
| Battery Saver | **Battery Saver** in the Actions step picker | Turns on the selected battery-saving settings while unplugged. Running **Turn on** again adds options that aren't on yet. The **Restore** command or reconnecting AC restores settings the plugin still owns; a setting you changed yourself in the meantime is kept. If the step can't do something (for example, the charger is connected), the Action reports an error with the reason. Quiet mode and Best Power Efficiency are selected by default. Windows Energy saver is optional and uses an undocumented Windows interface. |

## Build

Each plugin is a standalone class library, following the [official plugin development guide](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins#developing-a-plugin). Each one keeps its own code, strings (`Resources/Resource.resx`) and state. Nothing in the Toolkit app itself needs changing.

Use the .NET 9 SDK and set `LLT_SOURCE` to a checkout of the Toolkit source that matches the host version. Without it, the build uses this repository.

```powershell
$env:LLT_SOURCE = 'C:\path\to\LenovoLegionToolkit'
dotnet build Plugins/BatteryGraphs/BatteryGraphs.csproj -c Release -p:Platform=x64
dotnet build Plugins/BatterySaver/BatterySaver.csproj -c Release -p:Platform=x64
```

Look for the plugin DLLs under `BuildLLT\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64`. Deploy only `BatteryGraphs.dll` and `BatterySaver.dll`. Everything else in that folder belongs to the host.

Host assemblies are referenced with `Private=false` and `ExcludeAssets=runtime`, so they never ship with a plugin. One exception: Battery Saver also references the app project, because Actions step editors must derive from the host's `AbstractAutomationStepControl`. That reference uses `Private=false` only. Adding `ExcludeAssets=runtime` there breaks NuGet restore on the app's Humanizer language packages.

Only call Toolkit APIs that exist in every host version you support. For example, `Battery.TryGetBatteryInformation` is missing in 2.36, so the plugins use `Battery.GetBatteryInformation()`. A missing method makes a plugin fail at runtime even though it compiled.

The guide's optional `AssemblyVersionPatcher` step isn't included. Without it, a plugin built against one Toolkit version relies on the host's assembly resolver when it loads in another version.

## Load

With Toolkit closed, place each desired DLL inside a folder that matches its filename under `%LOCALAPPDATA%\LenovoLegionToolkit\Plugins`. Start Toolkit to discover the plugins.

```text
Plugins/
  BatteryGraphs/BatteryGraphs.dll
  BatterySaver/BatterySaver.dll
```

To use Battery Saver, create a Quick Action in **Actions**, add the **Battery Saver** step, choose **Turn on** and select the options you want. For manual restoration, create another Quick Action using **Restore**.

If Toolkit maps its power modes to Windows power modes, Battery Saver doesn't apply **Best Power Efficiency**, because Toolkit would replace it moments later. The Action reports this instead.

New brightness restore records identify the power plan that Battery Saver changed. If you have an active brightness change from an earlier plugin build and have switched power plans, switch back to the original plan before running **Restore**. Earlier records have no plan ID.

## Remove

Before removing a plugin, with Toolkit running:

1. Run a **Restore** Quick Action so Battery Saver puts back the settings it changed. Settings it still owns stay changed after the plugin is gone.
2. Delete every Quick Action and automation that uses the **Battery Saver** step. Toolkit saves each step's type, so if `automation.json` still refers to Battery Saver when the plugin is missing, Toolkit can't read the file. It then starts with no Actions and keeps the old file as `automation_backup_<time>.json` in `%LOCALAPPDATA%\LenovoLegionToolkit`.

Then close Toolkit and delete the plugin's folder from `%LOCALAPPDATA%\LenovoLegionToolkit\Plugins`.

## References

- [Official Toolkit plugin development guide](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins#developing-a-plugin) covers extension providers, navigation registration, logging, and DLL deployment.
- [Official CustomFanCurve provider](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins/blob/main/CustomFanCurve/CustomFanCurveProvider.cs) shows how an extension uses Toolkit's services and registers a page.
- [Toolkit automation step registry](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit/blob/v2.38.0.0/LenovoLegionToolkit.Lib/Station/Services/IAutomationStepRegistry.cs) defines how extensions supply steps and editors to Actions.
