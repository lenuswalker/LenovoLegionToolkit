using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Controllers;

namespace LenovoLegionToolkit.Lib.Features;

public class GPUBoostFeature(RazerController razerController, PowerModeFeature powerModeFeature) : IFeature<GPUBoostState>
{
    public Task<bool> IsSupportedAsync() => razerController.IsSupportedAsync();

    public Task<GPUBoostState[]> GetAllStatesAsync() => razerController.GetGPUBoostStatesAsync();

    // Boost levels only apply in Custom mode; Balanced runs the GPU at medium.
    public async Task<GPUBoostState> GetStateAsync() => await powerModeFeature.GetStateAsync().ConfigureAwait(false) == PowerModeState.Balance
        ? GPUBoostState.Medium
        : await razerController.GetGPUBoostAsync().ConfigureAwait(false);

    public async Task SetStateAsync(GPUBoostState state)
    {
        // Boost levels only apply in Custom mode; switching through the power mode feature keeps the
        // battery restrictions, Windows power mode mapping and dashboard in sync.
        if (await powerModeFeature.GetStateAsync().ConfigureAwait(false) != PowerModeState.GodMode)
            await powerModeFeature.SetStateAsync(PowerModeState.GodMode).ConfigureAwait(false);

        await razerController.SetGPUBoostAsync(state).ConfigureAwait(false);
    }
}
