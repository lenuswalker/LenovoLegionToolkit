using System;
using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.Settings;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;
using NeoSmart.AsyncLock;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace LenovoLegionToolkit.Lib.Controllers;

/// <summary>
/// Keyboard backlight of Razer Blade laptops, with separate settings on AC and on battery, and turning the
/// backlight off after a time without input, as Synapse does.
/// </summary>
/// <remarks>
/// Idle detection costs nothing while the user is active: a single one-shot timer is set to fire when the timeout
/// would be reached, using the time of the last input Windows keeps. Only while the backlight is off for idleness
/// is that time checked twice a second, so it lights up again on the first key press or touchpad move.
/// </remarks>
public class RazerKeyboardBacklightController
{
    private const int IdleWakePollMilliseconds = 500;
    private const int MinimumIdleCheckMilliseconds = 1_000;

    private readonly RazerController _razerController;
    private readonly RazerKeyboardSettings _settings;
    private readonly PowerStateListener _powerStateListener;

    private readonly AsyncLock _lock = new();
    private readonly Timer _idleTimer;

    private bool _isStarted;
    private bool _isIdleOff;
    private int _brightnessBeforeIdle;

    public RazerKeyboardBacklightController(RazerController razerController, RazerKeyboardSettings settings, PowerStateListener powerStateListener)
    {
        _razerController = razerController;
        _settings = settings;
        _powerStateListener = powerStateListener;

        _idleTimer = new Timer(IdleTimer_Callback);
    }

    public Task<bool> IsSupportedAsync() => _razerController.IsSupportedAsync();

    public static bool IsOnBattery => !Power.IsPowerAdapterConnected();

    public RazerKeyboardBacklightState GetState(bool onBattery) => onBattery ? _settings.Store.Battery : _settings.Store.AC;

    public async Task StartAsync()
    {
        if (_isStarted || !await IsSupportedAsync().ConfigureAwait(false))
            return;

        _isStarted = true;
        _powerStateListener.Changed += PowerStateListener_Changed;

        if (!_settings.Store.IsEnabled)
            return;

        try
        {
            await ApplyAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to restore Razer keyboard backlight.", ex);
        }
    }

    public async Task SetStateAsync(bool onBattery, RazerKeyboardBacklightState state)
    {
        if (onBattery)
            _settings.Store.Battery = state;
        else
            _settings.Store.AC = state;

        _settings.Store.IsEnabled = true;
        _settings.SynchronizeStore();

        if (onBattery == IsOnBattery)
            await ApplyAsync().ConfigureAwait(false);
    }

    private async void PowerStateListener_Changed(object? sender, PowerStateListener.ChangedEventArgs e)
    {
        if (!_settings.Store.IsEnabled)
            return;

        // The power source picks the settings; after resume the laptop may show its default lighting again.
        if (!e.PowerAdapterStateChanged && e.PowerStateEvent is not PowerStateEvent.Resume)
            return;

        try
        {
            await ApplyAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to apply Razer keyboard backlight after power state change.", ex);
        }
    }

    private async Task ApplyAsync()
    {
        using (await _lock.LockAsync().ConfigureAwait(false))
        {
            var state = GetState(IsOnBattery);

            _isIdleOff = false;

            // As OpenBlade does: brightness is only written when it changes, as the firmware may refuse a rewrite right after
            // an effect, and a lit keyboard gets it before the effect, while a dark one gets the effect first.
            var brightness = ToBrightnessValue(state.Brightness);
            var currentBrightness = await _razerController.GetKeyboardBrightnessAsync().ConfigureAwait(false);
            var brightnessFirst = currentBrightness > 0;

            if (brightnessFirst && currentBrightness != brightness)
                await _razerController.SetKeyboardBrightnessAsync(brightness).ConfigureAwait(false);

            await _razerController.SetKeyboardEffectAsync(state.Effect, state.Color).ConfigureAwait(false);

            if (!brightnessFirst && currentBrightness != brightness)
                await _razerController.SetKeyboardBrightnessAsync(brightness).ConfigureAwait(false);

            ScheduleIdleCheck(state);

            Log.Instance.Trace($"Razer keyboard backlight applied. [onBattery={IsOnBattery}, state={state}, previousBrightness={currentBrightness}]");
        }
    }

    private async void IdleTimer_Callback(object? _)
    {
        try
        {
            using (await _lock.LockAsync().ConfigureAwait(false))
            {
                var state = GetState(IsOnBattery);
                var timeout = state.IdleTimeoutSeconds * 1000L;
                var idle = GetIdleMilliseconds();

                if (!_isIdleOff && timeout > 0 && idle >= timeout)
                {
                    // Brightness may have been changed with Fn keys since it was applied, so restore what is shown now.
                    _brightnessBeforeIdle = await _razerController.GetKeyboardBrightnessAsync().ConfigureAwait(false);
                    if (_brightnessBeforeIdle > 0)
                        await _razerController.SetKeyboardBrightnessAsync(0).ConfigureAwait(false);

                    _isIdleOff = true;

                    Log.Instance.Trace($"Razer keyboard backlight turned off after idle. [idle={idle}ms]");
                }
                else if (_isIdleOff && (timeout <= 0 || idle < timeout))
                {
                    if (_brightnessBeforeIdle > 0)
                        await _razerController.SetKeyboardBrightnessAsync(_brightnessBeforeIdle).ConfigureAwait(false);

                    _isIdleOff = false;
                }

                ScheduleIdleCheck(state);
            }
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Razer keyboard backlight idle check failed.", ex);
        }
    }

    private void ScheduleIdleCheck(RazerKeyboardBacklightState state)
    {
        var timeout = state.IdleTimeoutSeconds * 1000L;

        if (_isIdleOff)
        {
            _idleTimer.Change(IdleWakePollMilliseconds, Timeout.Infinite);
            return;
        }

        if (timeout <= 0)
        {
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        var due = Math.Max(timeout - GetIdleMilliseconds(), MinimumIdleCheckMilliseconds);
        _idleTimer.Change(due, Timeout.Infinite);
    }

    private static unsafe long GetIdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)sizeof(LASTINPUTINFO) };
        if (!PInvoke.GetLastInputInfo(ref info))
            return 0;

        // Both counters wrap after 49.7 days; unsigned subtraction keeps the difference right.
        return unchecked((uint)Environment.TickCount - info.dwTime);
    }

    private static int ToBrightnessValue(int percent) => (int)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100.0, MidpointRounding.AwayFromZero);
}
