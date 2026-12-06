using LenovoLegionToolkit.Lib.Controllers;
using LenovoLegionToolkit.Lib.Controllers.GodMode;
using LenovoLegionToolkit.Lib.Listeners;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.System.Management;
using LenovoLegionToolkit.Lib.Utils;
using LenovoLegionToolkit.Lib.SoftwareDisabler;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using static LenovoLegionToolkit.Lib.Settings.GodModeSettings;

namespace LenovoLegionToolkit.Lib.Features;

public class PowerModeUnavailableWithoutACException(PowerModeState powerMode) : Exception
{
    public PowerModeState PowerMode { get; } = powerMode;
}

public class PowerModeFeature(
    GodModeController godModeController,
    WindowsPowerModeController windowsPowerModeController,
    WindowsPowerPlanController windowsPowerPlanController,
    RazerController razerController,
    ThermalModeListener thermalModeListener,
    PowerModeListener powerModeListener)
    : AbstractWmiFeature<PowerModeState>(WMI.LenovoGameZoneData.GetSmartFanModeAsync, WMI.LenovoGameZoneData.SetSmartFanModeAsync, WMI.LenovoGameZoneData.IsSupportSmartFanAsync, 1)
{
    public bool AllowAllPowerModesOnBattery { get; set; }
    public PowerModeState? LastPowerModeState { get; set; }

    private enum Backend
    {
        Lenovo,
        Razer,
        WindowsOverlay
    }

    private Backend? _backend;

    public override async Task<bool> IsSupportedAsync() => await GetBackendAsync().ConfigureAwait(false) switch
    {
        Backend.Razer or Backend.WindowsOverlay => true,
        _ => await base.IsSupportedAsync().ConfigureAwait(false)
    };

    public override async Task<PowerModeState> GetStateAsync() => await GetBackendAsync().ConfigureAwait(false) switch
    {
        Backend.Razer => await razerController.GetPowerModeAsync().ConfigureAwait(false),
        Backend.WindowsOverlay => WindowsPowerModeController.GetOverlayPowerModeState() ?? PowerModeState.Balance,
        _ => await base.GetStateAsync().ConfigureAwait(false)
    };

    public override async Task<PowerModeState[]> GetAllStatesAsync()
    {
        switch (await GetBackendAsync().ConfigureAwait(false))
        {
            case Backend.Razer:
                return await razerController.GetPowerModesAsync().ConfigureAwait(false);
            case Backend.WindowsOverlay:
                return [PowerModeState.Quiet, PowerModeState.Balance, PowerModeState.Performance];
        }

        var mi = await Compatibility.GetMachineInformationAsync().ConfigureAwait(false);

        var states = new List<PowerModeState>
        {
            PowerModeState.Quiet,
            PowerModeState.Balance,
            PowerModeState.Performance
        };

        if (mi.Properties.SupportsExtremeMode)
        {
            states.Add(PowerModeState.Extreme);
        }

        if (mi.Properties.SupportsGodMode)
        {
            states.Add(PowerModeState.GodMode);
        }

        return states.ToArray();
    }

    public override Task SetStateAsync(PowerModeState state) => SetStateAsync(state, applyGodModePreset: true);

    public async Task SetStateAsync(PowerModeState state, bool applyGodModePreset)
    {
        var allStates = await GetAllStatesAsync().ConfigureAwait(false);
        if (!allStates.Contains(state))
            throw new InvalidOperationException($"Unsupported power mode {state}");

        var backend = await GetBackendAsync().ConfigureAwait(false);
        if (backend is Backend.Razer or Backend.WindowsOverlay)
        {
            if (backend is Backend.Razer
                && state is PowerModeState.Performance or PowerModeState.GodMode
                && !AllowAllPowerModesOnBattery
                && !Power.IsPowerAdapterConnected())
                throw new PowerModeUnavailableWithoutACException(state);

            Log.Instance.Trace($"Switching power mode to {state}. [backend={backend}]");

            // The overlay is the Windows power mode itself, so mapping it again would undo the change.
            await powerModeListener.ChangeExternalAsync(state, backend is Backend.Razer
                    ? () => razerController.SetPowerModeAsync(state)
                    : () =>
                    {
                        windowsPowerModeController.SetOverlayPowerModeState(state);
                        return Task.CompletedTask;
                    },
                applyWindowsPowerSettings: backend is Backend.Razer).ConfigureAwait(false);
            return;
        }

        if (state is PowerModeState.Performance or PowerModeState.GodMode or PowerModeState.Extreme
            && !AllowAllPowerModesOnBattery
            && await Power.IsPowerAdapterConnectedAsync().ConfigureAwait(false) is PowerAdapterStatus.Disconnected)
            throw new PowerModeUnavailableWithoutACException(state);

        var currentState = await GetStateAsync().ConfigureAwait(false);

        Log.Instance.Trace($"Switching power mode: {currentState} -> {state}");

        var mi = await Compatibility.GetMachineInformationAsync().ConfigureAwait(false);

        if (mi.Properties.HasQuietToPerformanceModeSwitchingBug && currentState == PowerModeState.Quiet && state == PowerModeState.Performance)
        {
            Log.Instance.Trace($"Workaround: Quiet->Performance bug, routing via Balance");
            thermalModeListener.SuppressNext();
            await base.SetStateAsync(PowerModeState.Balance).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        }

        if (mi.Properties.HasGodModeToOtherModeSwitchingBug && currentState == PowerModeState.GodMode && state != PowerModeState.GodMode)
        {
            Log.Instance.Trace($"Workaround: GodMode->other bug, routing via {state} intermediate");
            thermalModeListener.SuppressNext();

            switch (state)
            {
                case PowerModeState.Quiet:
                    await base.SetStateAsync(PowerModeState.Performance).ConfigureAwait(false);
                    break;
                case PowerModeState.Balance:
                    await base.SetStateAsync(PowerModeState.Quiet).ConfigureAwait(false);
                    break;
                case PowerModeState.Performance:
                    await base.SetStateAsync(PowerModeState.Balance).ConfigureAwait(false);
                    break;
                case PowerModeState.Extreme:
                    await base.SetStateAsync(PowerModeState.Extreme).ConfigureAwait(false);
                    break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        }

        var sw = Stopwatch.StartNew();
        thermalModeListener.SuppressNext();
        Log.Instance.Trace($"Calling SetSmartFanModeAsync({(int)(object)state + 1})...");
        await powerModeListener.ChangeAsync(state, () => base.SetStateAsync(state), applyGodModePreset).ConfigureAwait(false);
        Log.Instance.Trace($"Power mode change completed [elapsed={sw.ElapsedMilliseconds}ms]");

        var thermalMode = await WMI.LenovoGameZoneData.GetThermalModeAsync().ConfigureAwait(false);
        Log.Instance.Trace($"Thermal Mode after switch: {(ThermalModeState)thermalMode} [expected={state}]");
    }

    public async Task SuspendMode(PowerModeState state)
    {
        LastPowerModeState = await GetStateAsync().ConfigureAwait(false);

        await SetStateAsync(state).ConfigureAwait(false);
    }

    public async Task EnsureCorrectWindowsPowerSettingsAreSetAsync(GodModeSettingsStore.Preset? preset = null, bool skipThrottle = false, SoftwareStatus? vantageStatus = null)
    {
        if (await GetBackendAsync().ConfigureAwait(false) is Backend.WindowsOverlay)
            return;

        var machineInfo = await Compatibility.GetMachineInformationAsync().ConfigureAwait(false);
        if (machineInfo.Properties.GodModePlatform == GodModePlatform.NonGaming)
        {
            var itsMode = await IoCContainer.Resolve<ITSModeFeature>().GetStateAsync().ConfigureAwait(false);
            await windowsPowerModeController.SetPowerModeAsync(itsMode, skipThrottle, preset).ConfigureAwait(false);
            await windowsPowerPlanController.SetPowerPlanAsync(itsMode, true, skipThrottle, preset, vantageStatus).ConfigureAwait(false);
            return;
        }

        var state = await GetStateAsync().ConfigureAwait(false);
        await windowsPowerModeController.SetPowerModeAsync(state, preset, skipThrottle).ConfigureAwait(false);
        await windowsPowerPlanController.SetPowerPlanAsync(state, true, preset, skipThrottle, vantageStatus).ConfigureAwait(false);
    }

    public async Task EnsureGodModeStateIsAppliedAsync(bool skipThrottle = false)
    {
        var state = await GetStateAsync().ConfigureAwait(false);
        if (state != PowerModeState.GodMode || await GetBackendAsync().ConfigureAwait(false) is Backend.Razer)
        {
            await EnsureCorrectWindowsPowerSettingsAreSetAsync(skipThrottle: skipThrottle).ConfigureAwait(false);
            return;
        }

        await godModeController.ApplyStateAsync().ConfigureAwait(false);
    }

    private async Task<Backend> GetBackendAsync()
    {
        if (_backend.HasValue)
            return _backend.Value;

        Backend backend;
        if (AppFlags.Instance.Debug || await Compatibility.IsLenovoAsync().ConfigureAwait(false))
            backend = Backend.Lenovo;
        else if (await razerController.IsSupportedAsync().ConfigureAwait(false))
            backend = Backend.Razer;
        else if (WindowsPowerModeController.IsOverlaySupported)
            backend = Backend.WindowsOverlay;
        else
            backend = Backend.Lenovo;

        Log.Instance.Trace($"Power mode backend: {backend}");

        return (_backend = backend).Value;
    }
}
