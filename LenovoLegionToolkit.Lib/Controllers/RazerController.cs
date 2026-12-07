using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Extensions;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;
using Microsoft.Win32.SafeHandles;
using NeoSmart.AsyncLock;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace LenovoLegionToolkit.Lib.Controllers;

public class RazerCommandException(string message) : Exception(message);

/// <summary>
/// Talks to the embedded controller of Razer Blade laptops over the 90-byte Razer HID feature report protocol.
/// Protocol and per-model capabilities follow OpenBladeProject/openblade-core and jdsgnrinfo/blade-control.
/// The device is opened lazily on first use and only on machines whose vendor is Razer; nothing is polled.
/// </summary>
public class RazerController
{
    private readonly record struct RazerModel(
        ushort ProductId,
        string Name,
        byte? PerformanceMode = null,
        bool Silent = true,
        bool Custom = true,
        bool CPUBoost = false,
        bool StandardLighting = false);

    private static readonly RazerModel[] Models =
    [
        new(0x0234, "Blade Pro 17 (2019)", Silent: false),
        new(0x0245, "Blade 15 Advanced (Mid 2019)", Silent: false),
        new(0x0246, "Blade 15 Base (Mid 2019)", PerformanceMode: ModeGaming, Silent: false, Custom: false),
        new(0x024C, "Blade Pro 17 (Fall 2019)", Silent: false),
        new(0x0253, "Blade 15 Advanced (Early 2020)", Silent: false),
        new(0x0255, "Blade 15 Base (Early 2020)", PerformanceMode: ModeGaming),
        new(0x0268, "Blade 15 Base (Late 2020)", PerformanceMode: ModeGaming, Silent: false, Custom: false),
        new(0x026D, "Blade 15 Advanced (Early 2021)", Silent: false, CPUBoost: true),
        new(0x026E, "Blade 17 Pro (Early 2021)", Silent: false, CPUBoost: true),
        new(0x026F, "Blade 15 Base (Early 2021)", PerformanceMode: ModeGaming, Silent: false, Custom: false),
        new(0x0270, "Blade 14 (2021)", Silent: false, CPUBoost: true, StandardLighting: true),
        new(0x0276, "Blade 15 Advanced (Mid 2021)", Silent: false, CPUBoost: true),
        new(0x0279, "Blade 17 Pro (Mid 2021)", Silent: false, CPUBoost: true),
        new(0x027A, "Blade 15 Base (2022)", CPUBoost: true),
        new(0x028A, "Blade 15 (2022)", CPUBoost: true),
        new(0x028B, "Blade 17 (2022)", CPUBoost: true),
        new(0x028C, "Blade 14 (2022)", CPUBoost: true),
        new(0x029D, "Blade 14 (2023)"),
        new(0x029E, "Blade 15 (2023)"),
        new(0x029F, "Blade 16 (2023)", PerformanceMode: ModePerformance, CPUBoost: true),
        new(0x02A0, "Blade 18 (2023)", PerformanceMode: ModePerformance, CPUBoost: true),
        new(0x02B6, "Blade 14 (2024)", PerformanceMode: ModeGaming, CPUBoost: true),
        new(0x02B7, "Blade 16 (2024)", PerformanceMode: ModeGaming, CPUBoost: true),
        new(0x02B8, "Blade 18 (2024)", PerformanceMode: ModeGaming),
        new(0x02C5, "Blade 14 (2025)", PerformanceMode: ModePerformance),
        new(0x02C6, "Blade 16 (2025)"),
        new(0x02C7, "Blade 18 (2025)", PerformanceMode: ModePerformance),
        new(0x02E0, "Blade 16 (2026)"),
        new(0x02E1, "Blade 18 (2026)"),
    ];

    private const byte ModeBalanced = 0;
    private const byte ModeGaming = 1;
    private const byte ModePerformance = 2;
    private const byte ModeBatterySaver = 3;
    private const byte ModeCustom = 4;
    private const byte ModeSilent = 5;
    private const byte ModeBatteryBalanced = 6;

    private const byte ZoneCPU = 1;
    private const byte ZoneGPU = 2;

    private const byte StoreInLaptop = 0x01;
    private const byte KeyboardLed = 0x05;

    private const byte EffectStatic = 0x01;
    private const byte EffectBreathing = 0x02;
    private const byte EffectSpectrum = 0x03;
    private const byte EffectWave = 0x04;

    // Standard matrix effects, used by models whose keyboard ignores the extended effect. These models have no effect
    // getter, as in Synapse, OpenRazer and OpenBlade, so the effect sent is not read back.
    private const byte StandardEffectWave = 0x01;
    private const byte StandardEffectBreathing = 0x03;
    private const byte StandardEffectSpectrum = 0x04;
    private const byte StandardEffectStatic = 0x06;

    private const byte StatusBusy = 0x01;
    private const byte StatusSuccess = 0x02;
    private const byte StatusNotSupported = 0x05;

    private const byte TransactionId = 0x1F;
    private const int ReportLength = 91;

    private const int MinimumFanRpm = 2000;
    private const int MaximumFanRpm = 5500;
    private const int DefaultMaximumFanRpm = 5000;
    private const int FanRpmStep = 500;

    private readonly AsyncLock _initLock = new();
    private readonly AsyncLock _ioLock = new();
    private readonly byte[] _buffer = new byte[ReportLength];

    private bool? _isSupported;
    private RazerModel _model;
    private SafeFileHandle? _deviceHandle;

    public async Task<bool> IsSupportedAsync()
    {
        using (await _initLock.LockAsync().ConfigureAwait(false))
            return _isSupported ??= await InitializeAsync().ConfigureAwait(false);
    }

    #region Power mode

    public async Task<PowerModeState[]> GetPowerModesAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var modes = new List<PowerModeState>(4);
        if (_model.Silent)
            modes.Add(PowerModeState.Quiet);
        modes.Add(PowerModeState.Balance);
        if (_model.PerformanceMode.HasValue)
            modes.Add(PowerModeState.Performance);
        if (_model.Custom)
            modes.Add(PowerModeState.GodMode);
        return [.. modes];
    }

    public async Task<PowerModeState> GetPowerModeAsync()
    {
        var (mode, _) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);
        return mode switch
        {
            ModeSilent or ModeBatterySaver => PowerModeState.Quiet,
            ModeCustom => PowerModeState.GodMode,
            ModeGaming or ModePerformance when mode == _model.PerformanceMode => PowerModeState.Performance,
            _ => PowerModeState.Balance
        };
    }

    public async Task SetPowerModeAsync(PowerModeState state)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var mode = state switch
        {
            PowerModeState.Quiet when _model.Silent => ModeSilent,
            PowerModeState.Balance => ModeBalanced,
            PowerModeState.Performance when _model.PerformanceMode.HasValue => _model.PerformanceMode.Value,
            PowerModeState.GodMode when _model.Custom => ModeCustom,
            _ => throw new InvalidOperationException($"Unsupported power mode {state} on {_model.Name}")
        };

        // Keep manual fans manual across mode changes, like Synapse does, except in Balanced, which always runs them on auto.
        var (_, fanMode) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);
        if (mode == ModeBalanced)
            fanMode = 0;
        await SetModeAsync(mode, fanMode).ConfigureAwait(false);

        Log.Instance.Trace($"Razer power mode set. [state={state}, mode={mode}, fanMode={fanMode}]");
    }

    #endregion

    #region CPU/GPU boost

    public async Task<CPUBoostState[]> GetCPUBoostStatesAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        if (!_model.Custom)
            return [];

        return _model.CPUBoost
            ? [CPUBoostState.Low, CPUBoostState.Medium, CPUBoostState.High, CPUBoostState.Boost]
            : [CPUBoostState.Low, CPUBoostState.Medium, CPUBoostState.High];
    }

    public async Task<GPUBoostState[]> GetGPUBoostStatesAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        return _model.Custom
            ? [GPUBoostState.Low, GPUBoostState.Medium, GPUBoostState.High]
            : [];
    }

    public async Task<CPUBoostState> GetCPUBoostAsync() => (CPUBoostState)Math.Min(await GetBoostAsync(ZoneCPU).ConfigureAwait(false), (byte)CPUBoostState.Boost);

    public async Task<GPUBoostState> GetGPUBoostAsync() => (GPUBoostState)Math.Min(await GetBoostAsync(ZoneGPU).ConfigureAwait(false), (byte)GPUBoostState.High);

    public async Task SetCPUBoostAsync(CPUBoostState state)
    {
        if (!(await GetCPUBoostStatesAsync().ConfigureAwait(false)).Contains(state))
            throw new InvalidOperationException($"Unsupported CPU boost {state} on {_model.Name}");

        await SetBoostAsync(ZoneCPU, (byte)state).ConfigureAwait(false);
    }

    public async Task SetGPUBoostAsync(GPUBoostState state)
    {
        if (!(await GetGPUBoostStatesAsync().ConfigureAwait(false)).Contains(state))
            throw new InvalidOperationException($"Unsupported GPU boost {state} on {_model.Name}");

        await SetBoostAsync(ZoneGPU, (byte)state).ConfigureAwait(false);
    }

    private async Task<byte> GetBoostAsync(byte zone)
    {
        var response = await ExchangeAsync(0x0D, 0x87, [0x00, zone, 0x00]).ConfigureAwait(false);
        return response[2];
    }

    private async Task SetBoostAsync(byte zone, byte level)
    {
        // Boost levels only apply in Custom mode, so switch to it first while keeping the current fan mode.
        var (mode, fanMode) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);
        if (mode != ModeCustom)
            await SetModeAsync(ModeCustom, fanMode).ConfigureAwait(false);

        await ExchangeAsync(0x0D, 0x07, [0x01, zone, level]).ConfigureAwait(false);

        var actual = await GetBoostAsync(zone).ConfigureAwait(false);
        if (actual != level)
            throw new RazerCommandException($"Boost level was not applied. [zone={zone}, requested={level}, actual={actual}]");

        Log.Instance.Trace($"Razer boost set. [zone={zone}, level={level}]");
    }

    #endregion

    #region Fans

    public async Task<FanSpeed[]> GetFanSpeedsAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var (minimum, maximum) = await GetFanRangeAsync().ConfigureAwait(false);

        var speeds = new List<FanSpeed> { FanSpeed.Auto };
        var first = (minimum + FanRpmStep - 1) / FanRpmStep * FanRpmStep;
        if (first != minimum)
            speeds.Add(new(minimum));
        for (var rpm = first; rpm < maximum; rpm += FanRpmStep)
            speeds.Add(new(rpm));
        speeds.Add(new(maximum));

        // Keep a fixed speed set elsewhere (e.g. Synapse) selectable.
        var current = await GetFanSpeedAsync().ConfigureAwait(false);
        if (!speeds.Contains(current))
        {
            var index = speeds.FindIndex(1, s => s.Rpm > current.Rpm);
            speeds.Insert(index < 0 ? speeds.Count : index, current);
        }

        return [.. speeds];
    }

    public async Task<FanSpeed> GetFanSpeedAsync()
    {
        var (_, fanMode) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);
        if (fanMode == 0)
            return FanSpeed.Auto;

        var response = await ExchangeAsync(0x0D, 0x81, [0x00, ZoneCPU, 0x00]).ConfigureAwait(false);
        return new(response[2] * 100);
    }

    public async Task SetFanSpeedAsync(FanSpeed speed)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var (mode, _) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);

        if (speed.IsAuto)
        {
            await SetModeAsync(mode, 0).ConfigureAwait(false);

            Log.Instance.Trace($"Razer fans set to auto.");

            return;
        }

        var (minimum, maximum) = await GetFanRangeAsync().ConfigureAwait(false);
        var value = (byte)(Math.Clamp(speed.Rpm, minimum, maximum) / 100);

        await SetModeAsync(mode, 1).ConfigureAwait(false);
        await Task.Delay(200).ConfigureAwait(false);
        await ExchangeAsync(0x0D, 0x01, [0x01, ZoneCPU, value]).ConfigureAwait(false);
        await Task.Delay(60).ConfigureAwait(false);
        await ExchangeAsync(0x0D, 0x01, [0x01, ZoneGPU, value]).ConfigureAwait(false);

        Log.Instance.Trace($"Razer fans set to manual. [rpm={value * 100}]");
    }

    private async Task<(int minimum, int maximum)> GetFanRangeAsync()
    {
        try
        {
            // The EC reports the allowed range of the current mode in hundreds of RPM.
            var response = await ExchangeAsync(0x0D, 0x83, new byte[12]).ConfigureAwait(false);
            var minimum = Math.Max(response[6] * 100, MinimumFanRpm);
            var maximum = Math.Min(response[10] * 100, MaximumFanRpm);
            if (response[0] == 0 && response[6] != 0 && minimum < maximum)
                return (minimum, maximum);
        }
        catch (RazerCommandException) { }

        return (MinimumFanRpm, DefaultMaximumFanRpm);
    }

    #endregion

    #region Sensors

    public Task<int> GetCPUFanSpeedAsync() => GetActualFanSpeedAsync(ZoneCPU);

    public Task<int> GetGPUFanSpeedAsync() => GetActualFanSpeedAsync(ZoneGPU);

    public async Task<int> GetMaxFanSpeedAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var (_, maximum) = await GetFanRangeAsync().ConfigureAwait(false);
        return maximum;
    }

    /// <summary>
    /// The temperatures the EC reports, in whole degrees Celsius, or -1 when a sensor gives no believable value.
    /// The CPU value comes from a sensor near the CPU, not the die, so it trails the die temperature.
    /// </summary>
    public async Task<(int cpu, int gpu)> GetTemperaturesAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        // The reply is [2, cpu, gpu]; ask for all three bytes, or the EC leaves the temperatures out.
        var response = await ExchangeAsync(0x0D, 0x85, new byte[3]).ConfigureAwait(false);
        var temperatures = (ToCelsius(response[1]), ToCelsius(response[2]));

        if (temperatures.Item1 < 0 || temperatures.Item2 < 0)
            Log.Instance.Trace($"EC temperature reply out of range. [bytes={response[0]:X2} {response[1]:X2} {response[2]:X2}]");

        return temperatures;

        static int ToCelsius(byte value) => value is >= 10 and <= 125 ? value : -1;
    }

    private async Task<int> GetActualFanSpeedAsync(byte zone)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        // Measured speed, unlike 0x0D81 which returns the manual target.
        var response = await ExchangeAsync(0x0D, 0x88, [0x00, zone, 0x00]).ConfigureAwait(false);
        if (response[1] != zone)
            throw new RazerCommandException($"Unexpected fan zone in response. [requested={zone}, actual={response[1]}]");

        return response[2] * 100;
    }

    #endregion

    #region Keyboard

    /// <summary>
    /// Tells the firmware which layer of the function row is primary. On current models this only drives
    /// the function key lighting; the key swap itself is done in software by <see cref="RazerFnKeyController"/>.
    /// </summary>
    public async Task SetFnKeyStateAsync(bool mediaKeysPrimary)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        await ExchangeAsync(0x02, 0x06, [0x00, mediaKeysPrimary ? (byte)1 : (byte)0]).ConfigureAwait(false);
    }

    public async Task<int> GetKeyboardBrightnessAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        if (_model.StandardLighting)
            return (await ExchangeAsync(0x03, 0x83, [StoreInLaptop, KeyboardLed, 0x00]).ConfigureAwait(false))[2];

        var response = await ExchangeAsync(0x0E, 0x84, [0x01, 0x00]).ConfigureAwait(false);
        return response[1];
    }

    public async Task SetKeyboardBrightnessAsync(int brightness)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        var value = (byte)Math.Clamp(brightness, 0, 255);
        if (_model.StandardLighting)
            await ExchangeAsync(0x03, 0x03, [StoreInLaptop, KeyboardLed, value]).ConfigureAwait(false);
        else
            await ExchangeAsync(0x0E, 0x04, [0x01, value]).ConfigureAwait(false);

        Log.Instance.Trace($"Razer keyboard brightness set. [brightness={brightness}]");
    }

    /// <summary>
    /// The keyboard's effect and its color, or a null effect when it runs one set elsewhere (e.g. Synapse's reactive).
    /// </summary>
    public async Task<(RazerKeyboardBacklightEffect? effect, RGBColor color)> GetKeyboardEffectAsync()
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        // The reply is [storage, led, effect, ...]; static and breathing carry their color at 6..8.
        var response = await ExchangeAsync(0x0F, 0x82, [StoreInLaptop, KeyboardLed, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]).ConfigureAwait(false);
        if (response[1] != KeyboardLed)
            throw new RazerCommandException($"Unexpected LED in keyboard effect response. [led={response[1]}]");

        RazerKeyboardBacklightEffect? effect = response[2] switch
        {
            EffectStatic => RazerKeyboardBacklightEffect.Static,
            EffectBreathing => RazerKeyboardBacklightEffect.Breathing,
            EffectSpectrum => RazerKeyboardBacklightEffect.Spectrum,
            EffectWave => RazerKeyboardBacklightEffect.Wave,
            _ => null
        };

        return (effect, new(response[6], response[7], response[8]));
    }

    /// <summary>
    /// Sets the keyboard effect in the laptop's own storage, so it survives sleep. The device stays in its normal
    /// mode, so the Fn media keys keep working.
    /// </summary>
    public async Task SetKeyboardEffectAsync(RazerKeyboardBacklightEffect effect, RGBColor color)
    {
        await EnsureSupportedAsync().ConfigureAwait(false);

        if (_model.StandardLighting)
        {
            byte[] standardArgs = effect switch
            {
                RazerKeyboardBacklightEffect.Static => [StandardEffectStatic, color.R, color.G, color.B],
                RazerKeyboardBacklightEffect.Breathing => [StandardEffectBreathing, 0x01, color.R, color.G, color.B],
                RazerKeyboardBacklightEffect.Spectrum => [StandardEffectSpectrum],
                RazerKeyboardBacklightEffect.Wave => [StandardEffectWave, 0x01],
                _ => throw new ArgumentOutOfRangeException(nameof(effect), effect, null)
            };

            await ExchangeAsync(0x03, 0x0A, standardArgs).ConfigureAwait(false);

            Log.Instance.Trace($"Razer keyboard effect set. [effect={effect}, color={color}]");

            return;
        }

        byte[] args = effect switch
        {
            RazerKeyboardBacklightEffect.Static => [StoreInLaptop, KeyboardLed, EffectStatic, 0x00, 0x00, 0x01, color.R, color.G, color.B],
            RazerKeyboardBacklightEffect.Breathing => [StoreInLaptop, KeyboardLed, EffectBreathing, 0x01, 0x00, 0x01, color.R, color.G, color.B],
            RazerKeyboardBacklightEffect.Spectrum => [StoreInLaptop, KeyboardLed, EffectSpectrum],
            RazerKeyboardBacklightEffect.Wave => [StoreInLaptop, KeyboardLed, EffectWave, 0x01, 0x28],
            _ => throw new ArgumentOutOfRangeException(nameof(effect), effect, null)
        };

        await ExchangeAsync(0x0F, 0x02, args).ConfigureAwait(false);

        var (actual, _) = await GetKeyboardEffectAsync().ConfigureAwait(false);
        if (actual != effect)
            throw new RazerCommandException($"Keyboard effect was not applied. [requested={effect}, actual={actual}]");

        Log.Instance.Trace($"Razer keyboard effect set. [effect={effect}, color={color}]");
    }

    #endregion

    #region Modes

    private async Task<(byte mode, byte fanMode)> GetZoneModeAsync(byte zone)
    {
        var response = await ExchangeAsync(0x0D, 0x82, [0x00, zone, 0x00, 0x00]).ConfigureAwait(false);
        return (response[2], response[3]);
    }

    private async Task SetModeAsync(byte mode, byte fanMode)
    {
        // Both zones must always be written, CPU first.
        await ExchangeAsync(0x0D, 0x02, [0x01, ZoneCPU, mode, fanMode]).ConfigureAwait(false);
        await ExchangeAsync(0x0D, 0x02, [0x01, ZoneGPU, mode, fanMode]).ConfigureAwait(false);

        var (actualMode, actualFanMode) = await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);
        if (actualMode != mode && !(mode == ModeSilent && actualMode == ModeBatterySaver) && !(mode == ModeBalanced && actualMode == ModeBatteryBalanced))
            throw new RazerCommandException($"Mode was not applied. [requested={mode}, actual={actualMode}]");
        if (actualFanMode != fanMode)
            throw new RazerCommandException($"Fan mode was not applied. [requested={fanMode}, actual={actualFanMode}]");
    }

    #endregion

    #region Transport

    private async Task<bool> InitializeAsync()
    {
        try
        {
            var mi = await Compatibility.GetMachineInformationAsync().ConfigureAwait(false);
            if (!mi.Vendor.Contains("Razer", StringComparison.OrdinalIgnoreCase))
                return false;

            var handle = await Task.Run(() =>
            {
                var result = Devices.FindRazerLaptopControl(IsKnownProductId, out var productId);
                if (result is not null)
                    _model = Models.First(m => m.ProductId == productId);
                return result;
            }).ConfigureAwait(false);

            if (handle is null)
            {
                Log.Instance.Trace($"No supported Razer laptop control device found. [model={mi.Model}]");

                return false;
            }

            _deviceHandle = handle;

            // Probe the device to confirm it answers the protocol.
            await GetZoneModeAsync(ZoneCPU).ConfigureAwait(false);

            Log.Instance.Trace($"Razer laptop initialized. [model={_model.Name}, productId={_model.ProductId:X4}]");

            return true;
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to initialize Razer laptop control.", ex);

            _deviceHandle?.Dispose();
            _deviceHandle = null;
            return false;
        }
    }

    private async Task EnsureSupportedAsync()
    {
        if (!await IsSupportedAsync().ConfigureAwait(false))
            throw new InvalidOperationException("Razer laptop control is not supported");
    }

    private static bool IsKnownProductId(ushort productId) => Models.Any(m => m.ProductId == productId);

    private async Task<byte[]> ExchangeAsync(byte commandClass, byte commandId, byte[] args)
    {
        using (await _ioLock.LockAsync().ConfigureAwait(false))
        {
            var reopened = false;

            for (var attempt = 0; attempt < 5; attempt++)
            {
                var handle = _deviceHandle ?? throw new InvalidOperationException("Razer device is not open");

                if (!SetFeature(handle, commandClass, commandId, args))
                {
                    var error = Marshal.GetLastWin32Error();

                    // The HID handle can go stale, e.g. after resume from sleep. Re-open it once.
                    if (reopened || !await ReopenDeviceAsync().ConfigureAwait(false))
                        PInvokeExtensions.ThrowIfWin32Error(error, "HidD_SetFeature");

                    reopened = true;
                    continue;
                }

                await Task.Delay(attempt == 0 ? 10 : 30).ConfigureAwait(false);

                if (!GetFeature(handle))
                    PInvokeExtensions.ThrowIfWin32Error("HidD_GetFeature");

                // Buffer offsets are shifted by one because of the leading report ID.
                var status = _buffer[1];
                var matches = _buffer[2] == TransactionId && _buffer[7] == commandClass && _buffer[8] == commandId;

                if (status == StatusSuccess && matches)
                    return _buffer.AsSpan(9, 80).ToArray();

                if (status == StatusNotSupported && matches)
                    throw new RazerCommandException($"Command not supported. [class={commandClass:X2}, id={commandId:X2}]");

                await Task.Delay(status == StatusBusy ? 20 : 100).ConfigureAwait(false);
            }
        }

        throw new RazerCommandException($"No valid response. [class={commandClass:X2}, id={commandId:X2}]");
    }

    private async Task<bool> ReopenDeviceAsync()
    {
        Log.Instance.Trace($"Re-opening Razer laptop control device...");

        var productId = _model.ProductId;
        var handle = await Task.Run(() => Devices.FindRazerLaptopControl(pid => pid == productId, out _)).ConfigureAwait(false);
        if (handle is null)
            return false;

        _deviceHandle?.Dispose();
        _deviceHandle = handle;
        return true;
    }

    private unsafe bool SetFeature(SafeFileHandle handle, byte commandClass, byte commandId, byte[] args)
    {
        Array.Clear(_buffer);
        _buffer[2] = TransactionId;
        _buffer[6] = (byte)args.Length;
        _buffer[7] = commandClass;
        _buffer[8] = commandId;
        args.CopyTo(_buffer, 9);

        byte crc = 0;
        for (var i = 3; i < 89; i++)
            crc ^= _buffer[i];
        _buffer[89] = crc;

        fixed (byte* ptr = _buffer)
            return PInvoke.HidD_SetFeature((HANDLE)handle.DangerousGetHandle(), ptr, ReportLength);
    }

    private unsafe bool GetFeature(SafeFileHandle handle)
    {
        Array.Clear(_buffer);

        fixed (byte* ptr = _buffer)
            return PInvoke.HidD_GetFeature((HANDLE)handle.DangerousGetHandle(), ptr, ReportLength);
    }

    #endregion
}
