using System;
using System.Threading.Tasks;
using System.Windows;
using Humanizer;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Controllers;
using LenovoLegionToolkit.Lib.Extensions;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Utils;
using LenovoLegionToolkit.WPF.Extensions;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;

namespace LenovoLegionToolkit.WPF.Controls.KeyboardBacklight.Razer;

public partial class RazerKeyboardBacklightControl
{
    private static readonly int[] IdleTimeouts = [0, 15, 30, 60, 120, 300, 600, 900];

    private readonly RazerKeyboardBacklightController _controller = IoCContainer.Resolve<RazerKeyboardBacklightController>();
    private readonly PowerStateListener _powerStateListener = IoCContainer.Resolve<PowerStateListener>();

    // Coalesces the burst of ValueChanged events fired while dragging into one write.
    private readonly ThrottleLastDispatcher _brightnessDispatcher = new(TimeSpan.FromMilliseconds(250), nameof(RazerKeyboardBacklightControl));

    private bool _editingBattery = RazerKeyboardBacklightController.IsOnBattery;

    protected override bool DisablesWhileRefreshing => false;

    public RazerKeyboardBacklightControl()
    {
        InitializeComponent();

        _powerStateListener.Changed += PowerStateListener_Changed;
    }

    private void PowerStateListener_Changed(object? sender, PowerStateListener.ChangedEventArgs e) => Dispatcher.Invoke(async () =>
    {
        if (!e.PowerAdapterStateChanged || !IsLoaded || !IsVisible)
            return;

        await RefreshAsync();
    });

    private async void PowerSourceButton_Click(object sender, RoutedEventArgs e)
    {
        var editingBattery = ReferenceEquals(sender, _batteryButton);
        if (editingBattery == _editingBattery)
            return;

        _editingBattery = editingBattery;
        await RefreshAsync();
    }

    private async void CardControl_Changed(object? sender, EventArgs e)
    {
        if (IsRefreshing)
            return;

        await SaveStateAsync();
        await RefreshAsync();
    }

    private async void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _brightnessText.Text = $"{(int)_brightnessSlider.Value}%";

        if (IsRefreshing)
            return;

        await _brightnessDispatcher.DispatchAsync(() => Dispatcher.InvokeAsync(SaveStateAsync).Task.Unwrap());
    }

    protected override async Task OnRefreshAsync()
    {
        if (!await _controller.IsSupportedAsync())
            throw new InvalidOperationException("Razer keyboard backlight does not seem to be supported");

        var onBattery = RazerKeyboardBacklightController.IsOnBattery;

        _acButton.Content = onBattery ? Resource.RazerKeyboardBacklightControl_AC : string.Format(Resource.RazerKeyboardBacklightControl_Active, Resource.RazerKeyboardBacklightControl_AC);
        _batteryButton.Content = onBattery ? string.Format(Resource.RazerKeyboardBacklightControl_Active, Resource.RazerKeyboardBacklightControl_Battery) : Resource.RazerKeyboardBacklightControl_Battery;
        _acButton.Appearance = _editingBattery ? ControlAppearance.Secondary : ControlAppearance.Primary;
        _batteryButton.Appearance = _editingBattery ? ControlAppearance.Primary : ControlAppearance.Secondary;

        var state = _controller.GetState(_editingBattery);

        _effectControl.SetItems(Enum.GetValues<RazerKeyboardBacklightEffect>(), state.Effect, v => v.GetDisplayName());
        _idleTimeoutControl.SetItems(IdleTimeouts, Array.IndexOf(IdleTimeouts, state.IdleTimeoutSeconds) < 0 ? 0 : state.IdleTimeoutSeconds, GetIdleTimeoutText);
        _brightnessSlider.Value = state.Brightness;
        _brightnessText.Text = $"{state.Brightness}%";

        var colorEnabled = state.Effect is RazerKeyboardBacklightEffect.Static or RazerKeyboardBacklightEffect.Breathing;
        _colorPicker.SelectedColor = state.Color.ToColor();
        _colorPicker.Visibility = colorEnabled ? Visibility.Visible : Visibility.Hidden;
        _colorCard.IsEnabled = colorEnabled;
    }

    protected override void OnFinishedLoading() { }

    private async Task SaveStateAsync()
    {
        var current = _controller.GetState(_editingBattery);

        var state = new RazerKeyboardBacklightState(_effectControl.SelectedItem,
            _colorPicker.SelectedColor.ToRGBColor(),
            (int)_brightnessSlider.Value,
            _idleTimeoutControl.SelectedItem);

        if (state == current)
            return;

        try
        {
            await _controller.SetStateAsync(_editingBattery, state);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to set Razer keyboard backlight. [state={state}]", ex);
        }
    }

    private static string GetIdleTimeoutText(int seconds) => seconds <= 0
        ? Resource.RazerKeyboardBacklightControl_IdleTimeout_Never
        : TimeSpan.FromSeconds(seconds).Humanize(culture: Resource.Culture);
}
