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
    private Expander? _options;
    private Dictionary<BatterySaverAction, CheckBox>? _choices;

    public BatterySaverStepControl(BatterySaverStep step) : base(step)
    {
        Title = Resource.Title;
        Icon = SymbolRegular.Gauge24;
    }

    public override IAutomationStep CreateAutomationStep()
    {
        var selection = BatterySaverAction.None;
        foreach (var (action, checkBox) in _choices!)
            if (checkBox.IsChecked == true)
                selection |= action;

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
            if (action == BatterySaverAction.None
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

        _options = new Expander { Header = Resource.Options, Content = choices };
        _options.Visibility = _command.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        _command.SelectionChanged += (_, _) =>
        {
            _options.Visibility = _command.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            RaiseChanged();
        };
        return new StackPanel { Children = { _command, _options } };
    }

    protected override Task RefreshAsync() => Task.CompletedTask;

    protected override void OnFinishedLoading() { }
}
