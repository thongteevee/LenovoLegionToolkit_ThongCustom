# Battery plugins for Lenovo Legion Toolkit

These two plugins use the Toolkit plugin API. The verification harness runs against Lenovo Legion Toolkit 2.36.0.0 assemblies and a stock host built from the v2.38.0.0 source. You can load either plugin independently.

| Plugin | Where it appears | What it does |
| --- | --- | --- |
| Battery Graphs | **Battery Graphs** in navigation | Shows live charging and discharging power and a 24-hour or one-hour battery history. Windows battery report readings fill gaps in local history. |
| Battery Saver | **Battery Saver** in the Actions step picker | Adds Windows Energy saver and a standalone Best Power Efficiency option for battery power. Windows Energy saver is selected by default where supported and uses an undocumented Windows interface. Choose **Restore** or reconnect AC to put back the settings the plugin still owns. |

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

Add **Battery Saver** to a Quick Action or an automation such as **When AC power adapter is disconnected**. Choose **Turn on** and select the Windows settings you want. Use Toolkit's existing steps for Quiet mode, refresh rate, brightness, keyboard lighting, and GPU settings. For manual restoration, create another Quick Action using **Restore**.

After updating, saved Battery Saver steps retain their Windows selections. If a saved step used the plugin's old hardware options, add the corresponding Toolkit steps to that Action. The plugin can still restore hardware settings it applied before the update.

If Toolkit maps its power modes to Windows power modes, Battery Saver doesn't apply **Best Power Efficiency**, because Toolkit would replace it moments later. The Action reports this instead.

If a very early plugin build changed brightness and you later switched power plans, switch back to the original plan before running **Restore**. Those older records omit the plan ID.

## Remove

Before removing a plugin, with Toolkit running:

1. Run a **Restore** Quick Action so Battery Saver puts back the settings it changed. Settings it still owns stay changed after the plugin is gone.
2. Delete every Quick Action and automation that uses the **Battery Saver** step. Toolkit saves each step's type, so if `automation.json` still refers to Battery Saver when the plugin is missing, Toolkit can't read the file. It then starts with no Actions and keeps the old file as `automation_backup_<time>.json` in `%LOCALAPPDATA%\LenovoLegionToolkit`.

Then close Toolkit and delete the plugin's folder from `%LOCALAPPDATA%\LenovoLegionToolkit\Plugins`.

## References

- [Official Toolkit plugin development guide](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins#developing-a-plugin) covers extension providers, navigation registration, logging, and DLL deployment.
- [Official CustomFanCurve provider](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins/blob/main/CustomFanCurve/CustomFanCurveProvider.cs) shows how an extension uses Toolkit's services and registers a page.
- [Toolkit automation step registry](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit/blob/v2.38.0.0/LenovoLegionToolkit.Lib/Station/Services/IAutomationStepRegistry.cs) defines how extensions supply steps and editors to Actions.
