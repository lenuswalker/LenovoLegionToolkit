using Newtonsoft.Json;

namespace LenovoLegionToolkit.Lib.Automation.Steps;

[method: JsonConstructor]
public class CPUBoostAutomationStep(CPUBoostState state)
    : AbstractFeatureAutomationStep<CPUBoostState>(state)
{
    public override IAutomationStep DeepCopy() => new CPUBoostAutomationStep(State);
}
