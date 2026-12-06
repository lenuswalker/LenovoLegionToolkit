using System;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Utils;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.Dashboard;

public class FanSpeedControl : AbstractComboBoxFeatureCardControl<FanSpeed>
{
    private readonly PowerModeListener _powerModeListener = IoCContainer.Resolve<PowerModeListener>();

    private readonly ThrottleLastDispatcher _throttleDispatcher = new(TimeSpan.FromMilliseconds(500), nameof(FanSpeedControl));

    public FanSpeedControl()
    {
        Icon = SymbolRegular.WeatherDuststorm24;
        Title = Resource.FanSpeedControl_Title;
        Subtitle = Resource.FanSpeedControl_Message;

        _powerModeListener.Changed += PowerModeListener_Changed;
    }

    private async void PowerModeListener_Changed(object? sender, PowerModeListener.ChangedEventArgs e) => await _throttleDispatcher.DispatchAsync(async () =>
    {
        await Dispatcher.InvokeAsync(async () =>
        {
            if (IsLoaded && IsVisible)
                await RefreshAsync();
        });
    });
}
