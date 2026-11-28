# Windows power actions for Lenovo Legion Toolkit

The Battery Saver plugin adds two steps to Toolkit Actions.

| Plugin | Where it appears | What it does |
| --- | --- | --- |
| Battery Saver | **Windows Energy saver** and **Windows Power Mode** in the Actions step picker | Each step has its own dropdown. Choose **On** or **Off** for Energy saver, or **Best Power Efficiency**, **Balanced**, or **Best Performance** for Windows Power Mode. The Power Mode step updates the setting for the power source in use when it runs. Energy saver uses an undocumented Windows interface. |

## Build

The plugin is a standalone class library and follows the [official plugin development guide](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins#developing-a-plugin).

Use the .NET 9 SDK and set `LLT_SOURCE` to a checkout of the Toolkit source that matches the host version. Without it, the build uses this repository.

```powershell
$env:LLT_SOURCE = 'C:\path\to\LenovoLegionToolkit'
dotnet build Plugins/BatterySaver/BatterySaver.csproj -c Release -p:Platform=x64
```

Look for the built DLL under `BuildLLT\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64`. Deploy `BatterySaver.dll`. Everything else in that folder belongs to the host.

Host assemblies are referenced with `Private=false` and `ExcludeAssets=runtime`, so they never ship with a plugin. One exception: Battery Saver also references the app project, because Actions step editors must derive from the host's `AbstractAutomationStepControl`. That reference uses `Private=false` only. Adding `ExcludeAssets=runtime` there breaks NuGet restore on the app's Humanizer language packages.

The guide's optional `AssemblyVersionPatcher` step isn't included. Without it, a plugin built against one Toolkit version relies on the host's assembly resolver when it loads in another version.

## Load

With Toolkit closed, copy the DLL to the path shown below under `%LOCALAPPDATA%\LenovoLegionToolkit` and then start Toolkit.

```text
Plugins/
  BatterySaver/BatterySaver.dll
```

Add either step to a Quick Action or automation. For example, set **Windows Energy saver** to **On** in **When AC power adapter is disconnected** and add a separate step set to **Off** in **When AC power adapter is connected**. Use Toolkit's existing steps for Quiet mode, refresh rate, brightness, keyboard lighting, and GPU settings.

Existing **Battery Saver** steps remain editable and retain their behavior, including automatic restoration. To switch an existing automation to the independent steps, replace its **Battery Saver** step in Actions.

If Toolkit maps its power modes to Windows power modes, the **Windows Power Mode** step reports the conflict. Windows can also override the effective power mode while Energy saver is on.

If a very early plugin build changed brightness and you later switched power plans, switch back to the original plan before running **Restore**. Those older records omit the plan ID.

## Remove

Before removing Battery Saver, do the following in Toolkit.

1. If an older **Battery Saver** step has active changes, run its **Restore** command to put them back.
2. Remove the plugin's steps from your Quick Actions and automations. Toolkit saves each step's type, so if `automation.json` still refers to a step from the missing plugin, Toolkit can't read the file. It then starts with no Actions and keeps the old file as `automation_backup_<time>.json` in `%LOCALAPPDATA%\LenovoLegionToolkit`.

Then close Toolkit and delete the plugin's folder from `%LOCALAPPDATA%\LenovoLegionToolkit\Plugins`.

## References

- [Official Toolkit plugin development guide](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit-Plugins#developing-a-plugin) covers extension providers, navigation registration, logging, and DLL deployment.
- [Toolkit automation step registry](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit/blob/v2.38.0.0/LenovoLegionToolkit.Lib/Station/Services/IAutomationStepRegistry.cs) defines how extensions supply steps and editors to Actions.
