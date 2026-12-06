using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.Automation.Steps;

public class GPUBoostAutomationStepControl : AbstractComboBoxAutomationStepCardControl<GPUBoostState>
{
    public GPUBoostAutomationStepControl(IAutomationStep<GPUBoostState> step) : base(step)
    {
        Icon = SymbolRegular.DeveloperBoard24;
        Title = Resource.GPUBoostAutomationStepControl_Title;
        Subtitle = Resource.GPUBoostAutomationStepControl_Message;
    }
}
