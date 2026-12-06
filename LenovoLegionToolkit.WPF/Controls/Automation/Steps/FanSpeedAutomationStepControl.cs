using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.Automation.Steps;

public class FanSpeedAutomationStepControl : AbstractComboBoxAutomationStepCardControl<FanSpeed>
{
    public FanSpeedAutomationStepControl(IAutomationStep<FanSpeed> step) : base(step)
    {
        Icon = SymbolRegular.WeatherDuststorm24;
        Title = Resource.FanSpeedAutomationStepControl_Title;
        Subtitle = Resource.FanSpeedAutomationStepControl_Message;
    }
}
