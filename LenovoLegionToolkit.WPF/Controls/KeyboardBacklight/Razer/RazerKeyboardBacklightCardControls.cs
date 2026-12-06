using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.WPF.Controls.KeyboardBacklight.RGB;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.KeyboardBacklight.Razer;

public class RazerKeyboardBacklightEffectCardControl : AbstractComboBoxRGBKeyboardCardControl<RazerKeyboardBacklightEffect>
{
    public RazerKeyboardBacklightEffectCardControl()
    {
        Icon = SymbolRegular.Keyboard24;
        Title = Resource.RGBKeyboardBacklightEffectCardControl_Title;
    }
}

public class RazerKeyboardBacklightIdleTimeoutCardControl : AbstractComboBoxRGBKeyboardCardControl<int>
{
    public RazerKeyboardBacklightIdleTimeoutCardControl()
    {
        Icon = SymbolRegular.Timer24;
        Title = Resource.RazerKeyboardBacklightControl_IdleTimeout_Title;
        Subtitle = Resource.RazerKeyboardBacklightControl_IdleTimeout_Message;
    }
}
