using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Controllers;
using Newtonsoft.Json;

namespace LenovoLegionToolkit.Lib.Automation.Steps;

[method: JsonConstructor]
public class RazerKeyboardBacklightAutomationStep(RazerKeyboardBacklightState state) : IAutomationStep
{
    private readonly RazerKeyboardBacklightController _controller = IoCContainer.Resolve<RazerKeyboardBacklightController>();

    public RazerKeyboardBacklightState State { get; } = state;

    public Task<bool> IsSupportedAsync() => _controller.IsSupportedAsync();

    public Task RunAsync(AutomationContext context, AutomationEnvironment environment, CancellationToken token)
    {
        // Applies to the settings of the current power source, so it survives resume; the idle timeout stays as set on the keyboard page.
        var onBattery = RazerKeyboardBacklightController.IsOnBattery;
        var current = _controller.GetState(onBattery);
        return _controller.SetStateAsync(onBattery, new(State.Effect, State.Color, State.Brightness, current.IdleTimeoutSeconds));
    }

    public IAutomationStep DeepCopy() => new RazerKeyboardBacklightAutomationStep(State);
}
