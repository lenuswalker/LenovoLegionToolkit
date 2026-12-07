using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Controllers;

namespace LenovoLegionToolkit.Lib.Features;

public class CPUBoostFeature(RazerController razerController, PowerModeFeature powerModeFeature) : IFeature<CPUBoostState>
{
    public Task<bool> IsSupportedAsync() => razerController.IsSupportedAsync();

    public Task<CPUBoostState[]> GetAllStatesAsync() => razerController.GetCPUBoostStatesAsync();

    // Boost levels only apply in Custom mode; Balanced runs the CPU at medium.
    public async Task<CPUBoostState> GetStateAsync() => await powerModeFeature.GetStateAsync().ConfigureAwait(false) == PowerModeState.Balance
        ? CPUBoostState.Medium
        : await razerController.GetCPUBoostAsync().ConfigureAwait(false);

    public async Task SetStateAsync(CPUBoostState state)
    {
        // Boost levels only apply in Custom mode; switching through the power mode feature keeps the
        // battery restrictions, Windows power mode mapping and dashboard in sync.
        if (await powerModeFeature.GetStateAsync().ConfigureAwait(false) != PowerModeState.GodMode)
            await powerModeFeature.SetStateAsync(PowerModeState.GodMode).ConfigureAwait(false);

        await razerController.SetCPUBoostAsync(state).ConfigureAwait(false);
    }
}
