using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Controllers.ProcessorTDP;
using Newtonsoft.Json;

namespace LenovoLegionToolkit.Lib.Automation.Steps;

[method: JsonConstructor]
public class ProcessorTDPAutomationStep(ProcessorTDPState state) : IAutomationStep
{
    private readonly ProcessorTDPController _controller = IoCContainer.Resolve<ProcessorTDPController>();

    public ProcessorTDPState State { get; } = state;

    public Task<bool> IsSupportedAsync() => _controller.IsSupportedAsync();

    public Task RunAsync(AutomationContext context, AutomationEnvironment environment, CancellationToken token) => _controller.ApplyAsync(State);

    public IAutomationStep DeepCopy() => new ProcessorTDPAutomationStep(State);
}
