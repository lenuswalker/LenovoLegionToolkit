using Newtonsoft.Json;

namespace LenovoLegionToolkit.Lib.Automation.Steps;

[method: JsonConstructor]
public class GPUBoostAutomationStep(GPUBoostState state)
    : AbstractFeatureAutomationStep<GPUBoostState>(state)
{
    public override IAutomationStep DeepCopy() => new GPUBoostAutomationStep(State);
}
