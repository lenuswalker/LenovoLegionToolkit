using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Settings;
using LenovoLegionToolkit.Lib.Utils;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace LenovoLegionToolkit.Lib.Controllers;

/// <summary>
/// Swaps the primary layer of the Razer function row in software, the same way Synapse does on models
/// without a firmware key swap. Runs inside the existing low-level keyboard hook and does nothing unless enabled.
/// </summary>
/// <remarks>
/// Fn layer of the Blade function row as seen by Windows:
/// F1-F3 and F5-F7 arrive as media keys injected by the Razer service, F4 as Win+P and F12 as Print Screen
/// from the keyboard. F8-F11 (display and keyboard brightness) are handled by the firmware and never arrive.
/// </remarks>
public class RazerFnKeyController(RazerController razerController, DisplayBrightnessController displayBrightnessController, ApplicationSettings settings)
{
    // Marks input injected by this controller so the hook lets it through untouched.
    private const nuint InjectedMarker = 0x4C4C5446;

    private const int DisplayBrightnessStep = 10;
    private const int KeyboardBrightnessStep = 51;

    private bool _isSupported;
    private bool _isEnabled;

    private bool _winSwallowed;
    private bool _winPending;
    private bool _fnF4Down;

    public bool IsSupported => _isSupported;

    public bool MediaKeysPrimary => settings.Store.RazerMediaKeysPrimary;

    public async Task InitializeAsync()
    {
        try
        {
            _isSupported = await razerController.IsSupportedAsync().ConfigureAwait(false);
            _isEnabled = _isSupported && settings.Store.RazerMediaKeysPrimary;

            if (_isEnabled)
                await razerController.SetFnKeyStateAsync(true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to initialize Razer Fn key controller.", ex);
        }
    }

    public async Task SetMediaKeysPrimaryAsync(bool mediaKeysPrimary)
    {
        _isSupported = await razerController.IsSupportedAsync().ConfigureAwait(false);
        if (!_isSupported)
            throw new InvalidOperationException("Razer Fn key swap is not supported");

        settings.Store.RazerMediaKeysPrimary = mediaKeysPrimary;
        settings.SynchronizeStore();

        _isEnabled = mediaKeysPrimary;

        // Keep the firmware state in step so the function key lighting matches, as Synapse does.
        try
        {
            await razerController.SetFnKeyStateAsync(mediaKeysPrimary).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to set Razer Fn key state.", ex);
        }

        Log.Instance.Trace($"Razer media keys primary set. [mediaKeysPrimary={mediaKeysPrimary}]");
    }

    /// <summary>
    /// Called from the low-level keyboard hook. Returns true when the event was replaced and must be swallowed.
    /// </summary>
    public bool OnKeyboardEvent(nuint wParam, in KBDLLHOOKSTRUCT kbStruct)
    {
        if (!_isEnabled || kbStruct.dwExtraInfo == InjectedMarker)
            return false;

        var isDown = wParam is PInvoke.WM_KEYDOWN or PInvoke.WM_SYSKEYDOWN;
        var vk = (VIRTUAL_KEY)kbStruct.vkCode;

        if ((kbStruct.flags & KBDLLHOOKSTRUCT_FLAGS.LLKHF_INJECTED) != 0)
            return OnInjectedKey(vk, isDown);

        return OnWinPKey(vk, isDown, kbStruct) || OnPhysicalKey(vk, isDown);
    }

    private bool OnInjectedKey(VIRTUAL_KEY vk, bool isDown)
    {
        // Fn + F1-F3, F5-F7: the Razer service injects media keys, turn them back into F-keys.
        var functionKey = vk switch
        {
            VIRTUAL_KEY.VK_VOLUME_MUTE => VIRTUAL_KEY.VK_F1,
            VIRTUAL_KEY.VK_VOLUME_DOWN => VIRTUAL_KEY.VK_F2,
            VIRTUAL_KEY.VK_VOLUME_UP => VIRTUAL_KEY.VK_F3,
            VIRTUAL_KEY.VK_MEDIA_PREV_TRACK => VIRTUAL_KEY.VK_F5,
            VIRTUAL_KEY.VK_MEDIA_PLAY_PAUSE => VIRTUAL_KEY.VK_F6,
            VIRTUAL_KEY.VK_MEDIA_NEXT_TRACK => VIRTUAL_KEY.VK_F7,
            _ => default
        };

        if (functionKey == default)
            return false;

        SendKey(functionKey, isDown);
        return true;
    }

    private bool OnWinPKey(VIRTUAL_KEY vk, bool isDown, in KBDLLHOOKSTRUCT kbStruct)
    {
        // Fn + F4: the keyboard sends Right Win + P. Hold back Right Win until the next key shows what it is.
        if (vk == VIRTUAL_KEY.VK_RWIN)
        {
            if (isDown)
            {
                if (_winSwallowed)
                    return true;

                _winSwallowed = _winPending = true;
                return true;
            }

            if (!_winSwallowed)
                return false;

            // A lone Right Win press, replay it.
            if (_winPending)
            {
                SendKey(VIRTUAL_KEY.VK_RWIN, true, extended: true);
                SendKey(VIRTUAL_KEY.VK_RWIN, false, extended: true);
            }

            _winSwallowed = _winPending = false;
            return true;
        }

        if (vk == VIRTUAL_KEY.VK_P && (_winPending || _fnF4Down))
        {
            _winPending = false;
            _fnF4Down = isDown;
            SendKey(VIRTUAL_KEY.VK_F4, isDown);
            return true;
        }

        if (!_winPending)
            return false;

        // Right Win combined with another key, replay both in order.
        _winPending = _winSwallowed = false;
        SendKey(VIRTUAL_KEY.VK_RWIN, true, extended: true);
        SendKey(vk, isDown, (ushort)kbStruct.scanCode, (kbStruct.flags & KBDLLHOOKSTRUCT_FLAGS.LLKHF_EXTENDED) != 0);
        return true;
    }

    private bool OnPhysicalKey(VIRTUAL_KEY vk, bool isDown)
    {
        // Fn + F12: the keyboard sends Print Screen.
        if (vk == VIRTUAL_KEY.VK_SNAPSHOT)
        {
            SendKey(VIRTUAL_KEY.VK_F12, isDown);
            return true;
        }

        if (vk is < VIRTUAL_KEY.VK_F1 or > VIRTUAL_KEY.VK_F12 || IsSmartFnLockModifierPressed())
            return false;

        switch (vk)
        {
            case VIRTUAL_KEY.VK_F1:
                SendKey(VIRTUAL_KEY.VK_VOLUME_MUTE, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F2:
                SendKey(VIRTUAL_KEY.VK_VOLUME_DOWN, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F3:
                SendKey(VIRTUAL_KEY.VK_VOLUME_UP, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F4 when isDown:
                SendKey(VIRTUAL_KEY.VK_LWIN, true, extended: true);
                SendKey(VIRTUAL_KEY.VK_P, true);
                SendKey(VIRTUAL_KEY.VK_P, false);
                SendKey(VIRTUAL_KEY.VK_LWIN, false, extended: true);
                break;
            case VIRTUAL_KEY.VK_F5:
                SendKey(VIRTUAL_KEY.VK_MEDIA_PREV_TRACK, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F6:
                SendKey(VIRTUAL_KEY.VK_MEDIA_PLAY_PAUSE, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F7:
                SendKey(VIRTUAL_KEY.VK_MEDIA_NEXT_TRACK, isDown, extended: true);
                break;
            case VIRTUAL_KEY.VK_F8 when isDown:
                ChangeDisplayBrightness(-DisplayBrightnessStep);
                break;
            case VIRTUAL_KEY.VK_F9 when isDown:
                ChangeDisplayBrightness(DisplayBrightnessStep);
                break;
            case VIRTUAL_KEY.VK_F10 when isDown:
                ChangeKeyboardBrightness(-KeyboardBrightnessStep);
                break;
            case VIRTUAL_KEY.VK_F11 when isDown:
                ChangeKeyboardBrightness(KeyboardBrightnessStep);
                break;
            case VIRTUAL_KEY.VK_F12:
                SendKey(VIRTUAL_KEY.VK_SNAPSHOT, isDown, 0x37, true);
                break;
        }

        return true;
    }

    private bool IsSmartFnLockModifierPressed()
    {
        var flags = settings.Store.SmartFnLockFlags;
        if (flags == ModifierKey.None)
            return false;

        return (flags.HasFlag(ModifierKey.Ctrl) && IsKeyPressed(VIRTUAL_KEY.VK_CONTROL))
               || (flags.HasFlag(ModifierKey.Shift) && IsKeyPressed(VIRTUAL_KEY.VK_SHIFT))
               || (flags.HasFlag(ModifierKey.Alt) && IsKeyPressed(VIRTUAL_KEY.VK_MENU));

        static bool IsKeyPressed(VIRTUAL_KEY key) => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;
    }

    private void ChangeDisplayBrightness(int delta) => Task.Run(async () =>
    {
        try
        {
            var brightness = await displayBrightnessController.GetBrightnessAsync().ConfigureAwait(false);
            await displayBrightnessController.SetBrightnessAsync(Math.Clamp(brightness + delta, 0, 100)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to change display brightness.", ex);
        }
    });

    private void ChangeKeyboardBrightness(int delta) => Task.Run(async () =>
    {
        try
        {
            var brightness = await razerController.GetKeyboardBrightnessAsync().ConfigureAwait(false);
            await razerController.SetKeyboardBrightnessAsync(brightness + delta).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to change keyboard brightness.", ex);
        }
    });

    private static void SendKey(VIRTUAL_KEY vk, bool isDown, ushort scanCode = 0, bool extended = false)
    {
        if (scanCode == 0)
            scanCode = GetFunctionKeyScanCode(vk);

        var flags = isDown ? 0 : KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP;
        if (extended)
            flags |= KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY;

        Span<INPUT> input = stackalloc INPUT[1];
        input[0].type = INPUT_TYPE.INPUT_KEYBOARD;
        input[0].Anonymous.ki = new KEYBDINPUT
        {
            wVk = vk,
            wScan = scanCode,
            dwFlags = flags,
            dwExtraInfo = InjectedMarker
        };

        PInvoke.SendInput(input, Marshal.SizeOf<INPUT>());
    }

    private static ushort GetFunctionKeyScanCode(VIRTUAL_KEY vk) => vk switch
    {
        >= VIRTUAL_KEY.VK_F1 and <= VIRTUAL_KEY.VK_F10 => (ushort)(0x3B + (vk - VIRTUAL_KEY.VK_F1)),
        VIRTUAL_KEY.VK_F11 => 0x57,
        VIRTUAL_KEY.VK_F12 => 0x58,
        VIRTUAL_KEY.VK_P => 0x19,
        VIRTUAL_KEY.VK_LWIN => 0x5B,
        VIRTUAL_KEY.VK_RWIN => 0x5C,
        _ => 0
    };
}
