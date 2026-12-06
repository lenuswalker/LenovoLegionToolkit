using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.System.Management;

namespace LenovoLegionToolkit.Lib.Controllers;

public class DisplayBrightnessController
{
    public Task<int> GetBrightnessAsync() => WMI.WmiMonitorBrightness.GetCurrentBrightnessAsync();

    public Task SetBrightnessAsync(int brightness) => WMI.WmiMonitorBrightnessMethods.WmiSetBrightness(brightness, 1);
}
