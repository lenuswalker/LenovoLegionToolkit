using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.Lib.Extensions;
using LenovoLegionToolkit.WPF.Extensions;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace LenovoLegionToolkit.WPF.Controls.Automation.Steps;

public class RazerKeyboardBacklightAutomationStepControl : AbstractAutomationStepControl<RazerKeyboardBacklightAutomationStep>
{
    private readonly ComboBox _effect = new()
    {
        Width = 150,
        Margin = new(0, 0, 0, 4),
        HorizontalAlignment = HorizontalAlignment.Right
    };

    private readonly ColorPickerControl _color = new()
    {
        Margin = new(0, 0, 0, 4),
        HorizontalAlignment = HorizontalAlignment.Right
    };

    private readonly NumberBox _brightness = new()
    {
        Width = 150,
        ClearButtonEnabled = false,
        MaxDecimalPlaces = 0,
        Minimum = 0,
        Maximum = 100,
        SmallChange = 5,
        LargeChange = 5,
        PlaceholderText = Resource.RazerKeyboardBacklightControl_Brightness_Title,
        ToolTip = Resource.RazerKeyboardBacklightControl_Brightness_Title
    };

    private readonly StackPanel _stackPanel = new() { HorizontalAlignment = HorizontalAlignment.Right };

    public RazerKeyboardBacklightAutomationStepControl(RazerKeyboardBacklightAutomationStep step) : base(step)
    {
        Icon = SymbolRegular.Keyboard24;
        Title = Resource.RazerKeyboardBacklightAutomationStepControl_Title;
        Subtitle = Resource.RazerKeyboardBacklightAutomationStepControl_Message;
    }

    public override IAutomationStep CreateAutomationStep() => new RazerKeyboardBacklightAutomationStep(new RazerKeyboardBacklightState(
        _effect.TryGetSelectedItem(out RazerKeyboardBacklightEffect effect) ? effect : AutomationStep.State.Effect,
        _color.SelectedColor.ToRGBColor(),
        (int?)_brightness.Value ?? 0,
        0));

    protected override UIElement GetCustomControl()
    {
        _effect.SelectionChanged += (_, _) =>
        {
            UpdateColorVisibility();
            RaiseChangedIfDifferent();
        };
        _color.ColorChangedDelayed += (_, _) => RaiseChangedIfDifferent();
        _brightness.TextChanged += (_, _) => RaiseChangedIfDifferent();

        _stackPanel.Children.Add(_effect);
        _stackPanel.Children.Add(_color);
        _stackPanel.Children.Add(_brightness);
        return _stackPanel;
    }

    protected override void OnFinishedLoading() { }

    protected override Task RefreshAsync()
    {
        var state = AutomationStep.State;
        _effect.SetItems(Enum.GetValues<RazerKeyboardBacklightEffect>(), state.Effect, v => v.GetDisplayName());
        _color.SelectedColor = state.Color.ToColor();
        _brightness.Value = state.Brightness;
        UpdateColorVisibility();
        return Task.CompletedTask;
    }

    private void UpdateColorVisibility()
    {
        // Spectrum and Wave cycle through colors on their own, as on the keyboard page.
        _color.Visibility = _effect.TryGetSelectedItem(out RazerKeyboardBacklightEffect effect) && effect is RazerKeyboardBacklightEffect.Static or RazerKeyboardBacklightEffect.Breathing
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RaiseChangedIfDifferent()
    {
        if (!((RazerKeyboardBacklightAutomationStep)CreateAutomationStep()).State.Equals(AutomationStep.State))
            RaiseChanged();
    }
}
