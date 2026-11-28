using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Plugins.BatterySaver.Resources;
using LenovoLegionToolkit.WPF.Controls.Automation;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

public sealed class WindowsEnergySaverStepControl : AbstractComboBoxAutomationStepCardControl<ToggleState>
{
    public WindowsEnergySaverStepControl(WindowsEnergySaverStep step) : base(step)
    {
        Title = Resource.Saver_WindowsEnergySaver;
        Icon = SymbolRegular.LeafOne24;
    }
}

public sealed class WindowsPowerModeStepControl : AbstractComboBoxAutomationStepCardControl<WindowsPowerMode>
{
    public WindowsPowerModeStepControl(WindowsPowerModeStep step) : base(step)
    {
        Title = Resource.WindowsPowerModeTitle;
        Subtitle = Resource.WindowsPowerModeDescription;
        Icon = SymbolRegular.Gauge24;
    }
}
