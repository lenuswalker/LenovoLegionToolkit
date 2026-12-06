using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Controllers;

namespace LenovoLegionToolkit.Lib.Features;

public class FanSpeedFeature(RazerController razerController) : IFeature<FanSpeed>
{
    public Task<bool> IsSupportedAsync() => razerController.IsSupportedAsync();

    public Task<FanSpeed[]> GetAllStatesAsync() => razerController.GetFanSpeedsAsync();

    public Task<FanSpeed> GetStateAsync() => razerController.GetFanSpeedAsync();

    public Task SetStateAsync(FanSpeed state) => razerController.SetFanSpeedAsync(state);
}
