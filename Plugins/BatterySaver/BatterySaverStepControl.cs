using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.WPF.Controls.Automation;
using Wpf.Ui.Common;
using LenovoLegionToolkit.Plugins.BatterySaver.Resources;

namespace LenovoLegionToolkit.Plugins.BatterySaver;

public sealed class BatterySaverStepControl : AbstractAutomationStepControl<BatterySaverStep>
{
    private ComboBox? _command;
    private Dictionary<BatterySaverAction, CheckBox>? _choices;

    public BatterySaverStepControl(BatterySaverStep step) : base(step)
    {
        Title = Resource.Title;
        Icon = SymbolRegular.Gauge24;
    }

    public override IAutomationStep CreateAutomationStep()
    {
        // Keep saved Windows selections even if this PC cannot display the corresponding option.
        var selection = (BatterySaverAction)AutomationStep.Actions & BatterySaverStep.WindowsActions;
        foreach (var (action, checkBox) in _choices!)
            selection = checkBox.IsChecked == true ? selection | action : selection & ~action;

        return new BatterySaverStep((BatterySaverCommand)_command!.SelectedIndex, (int)selection);
    }

    protected override UIElement GetCustomControl()
    {
        _command = new ComboBox { MinWidth = 112 };
        _command.Items.Add(Resource.Command_Enable);
        _command.Items.Add(Resource.Command_Restore);
        _command.SelectedIndex = (int)AutomationStep.Command;

        var choices = new StackPanel();
        _choices = [];
        foreach (var action in Enum.GetValues<BatterySaverAction>())
        {
            if ((BatterySaverStep.WindowsActions & action) == 0
                || (action == BatterySaverAction.WindowsPowerEfficiency && !WindowsBatteryPowerMode.IsSupported)
                || (action == BatterySaverAction.WindowsEnergySaver && !WindowsEnergySaver.IsSupported))
                continue;

            var checkBox = new CheckBox
            {
                Content = BatterySaverService.GetActionName(action),
                IsChecked = ((BatterySaverAction)AutomationStep.Actions).HasFlag(action),
                Margin = new Thickness(0, 4, 0, 0),
            };
            checkBox.Click += (_, _) => RaiseChanged();
            _choices.Add(action, checkBox);
            choices.Children.Add(checkBox);
        }

        choices.Visibility = _command.SelectedIndex == (int)BatterySaverCommand.Enable ? Visibility.Visible : Visibility.Collapsed;
        _command.SelectionChanged += (_, _) =>
        {
            choices.Visibility = _command.SelectedIndex == (int)BatterySaverCommand.Enable ? Visibility.Visible : Visibility.Collapsed;
            RaiseChanged();
        };
        return new StackPanel { Children = { _command, choices } };
    }

    protected override Task RefreshAsync() => Task.CompletedTask;

    protected override void OnFinishedLoading() { }
}
