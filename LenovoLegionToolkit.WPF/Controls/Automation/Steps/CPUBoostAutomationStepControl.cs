using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.Automation.Steps;

public class CPUBoostAutomationStepControl : AbstractComboBoxAutomationStepCardControl<CPUBoostState>
{
    public CPUBoostAutomationStepControl(IAutomationStep<CPUBoostState> step) : base(step)
    {
        Icon = SymbolRegular.Flash24;
        Title = Resource.CPUBoostAutomationStepControl_Title;
        Subtitle = Resource.CPUBoostAutomationStepControl_Message;
    }
}
