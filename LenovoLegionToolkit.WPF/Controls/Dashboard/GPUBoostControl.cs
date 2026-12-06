using System;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Utils;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.Dashboard;

public class GPUBoostControl : AbstractComboBoxFeatureCardControl<GPUBoostState>
{
    private readonly PowerModeListener _powerModeListener = IoCContainer.Resolve<PowerModeListener>();

    private readonly ThrottleLastDispatcher _throttleDispatcher = new(TimeSpan.FromMilliseconds(500), nameof(GPUBoostControl));

    public GPUBoostControl()
    {
        Icon = SymbolRegular.DeveloperBoard24;
        Title = Resource.GPUBoostControl_Title;
        Subtitle = Resource.GPUBoostControl_Message;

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
