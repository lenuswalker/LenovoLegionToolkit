using Newtonsoft.Json;

namespace LenovoLegionToolkit.Lib.Automation.Steps;

[method: JsonConstructor]
public class FanSpeedAutomationStep(FanSpeed state)
    : AbstractFeatureAutomationStep<FanSpeed>(state)
{
    public override IAutomationStep DeepCopy() => new FanSpeedAutomationStep(State);
}
