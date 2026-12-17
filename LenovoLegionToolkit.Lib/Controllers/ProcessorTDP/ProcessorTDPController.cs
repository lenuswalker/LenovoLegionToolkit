using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Utils;

namespace LenovoLegionToolkit.Lib.Controllers.ProcessorTDP;

/// <summary>
/// Sets processor power limits on any laptop: AMD APUs through the SMU, Intel through the package power limit registers.
/// </summary>
/// <remarks>
/// Hardware is touched only on demand. The optional maintain timer exists because firmware and vendor services can
/// silently reset the limits; while it runs it reads the limits first and writes only those that drifted.
/// </remarks>
public abstract class ProcessorTDPController
{
    private const int MINIMUM_MAINTAIN_INTERVAL_SECONDS = 5;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly Lock _timerLock = new();

    private bool? _isSupported;
    private Timer? _maintainTimer;
    private ProcessorTDPState _maintainState;
    private int _isMaintaining;

    protected readonly SemaphoreSlim IoLock = new(1, 1);

    public abstract bool SupportsStapm { get; }
    public abstract bool SupportsMSR { get; }

    public static ProcessorTDPController Create()
    {
        var vendor = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "VendorIdentifier", null) as string;
        return vendor == "AuthenticAMD"
            ? new AmdProcessorTDPController()
            : new IntelProcessorTDPController();
    }

    public async Task<bool> IsSupportedAsync()
    {
        if (_isSupported.HasValue)
            return _isSupported.Value;

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isSupported.HasValue)
                return _isSupported.Value;

            try
            {
                _isSupported = await InitializeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Instance.Trace($"Processor TDP initialization failed. [type={GetType().Name}]", ex);
                _isSupported = false;
            }

            Log.Instance.Trace($"Processor TDP control supported: {_isSupported}. [type={GetType().Name}]");

            return _isSupported.Value;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<IReadOnlyDictionary<ProcessorPowerLimit, int>> GetLimitsAsync()
    {
        if (!await IsSupportedAsync().ConfigureAwait(false))
            return new Dictionary<ProcessorPowerLimit, int>();

        await IoLock.WaitAsync().ConfigureAwait(false);
        try
        {
            return await ReadLimitsAsync().ConfigureAwait(false);
        }
        finally
        {
            IoLock.Release();
        }
    }

    /// <summary>
    /// Applies the limits now and starts or stops the maintain timer as the state asks.
    /// </summary>
    public async Task ApplyAsync(ProcessorTDPState state)
    {
        StopMaintaining();

        if (!await IsSupportedAsync().ConfigureAwait(false))
        {
            Log.Instance.Trace($"Processor TDP control is not supported.");
            return;
        }

        await ApplyLimitsAsync(state, onlyIfChanged: false).ConfigureAwait(false);

        if (state.MaintainTDP && state.Interval > 0)
            StartMaintaining(state);
    }

    public void StopMaintaining()
    {
        lock (_timerLock)
        {
            if (_maintainTimer is null)
                return;

            _maintainTimer.Dispose();
            _maintainTimer = null;
        }

        Log.Instance.Trace($"Stopped maintaining processor TDP limits.");
    }

    protected abstract Task<bool> InitializeAsync();

    /// <summary>
    /// Reads the limits currently in force, in watts. Called with <see cref="IoLock"/> held.
    /// </summary>
    protected abstract Task<Dictionary<ProcessorPowerLimit, int>> ReadLimitsAsync();

    /// <summary>
    /// Writes one limit, in watts. Called with <see cref="IoLock"/> held.
    /// </summary>
    protected abstract Task WriteLimitAsync(ProcessorPowerLimit limit, int watts);

    /// <summary>
    /// Writes both Intel limits to the MSR. Called with <see cref="IoLock"/> held.
    /// </summary>
    protected virtual Task WriteMSRLimitsAsync(int slow, int fast) => Task.CompletedTask;

    private void StartMaintaining(ProcessorTDPState state)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(state.Interval, MINIMUM_MAINTAIN_INTERVAL_SECONDS));

        lock (_timerLock)
        {
            _maintainState = state;
            _maintainTimer?.Dispose();
            _maintainTimer = new Timer(MaintainTimer_Callback, null, interval, interval);
        }

        Log.Instance.Trace($"Maintaining processor TDP limits. [interval={interval.TotalSeconds}s]");
    }

    private async void MaintainTimer_Callback(object? _)
    {
        if (Interlocked.Exchange(ref _isMaintaining, 1) != 0)
            return;

        try
        {
            ProcessorTDPState state;
            lock (_timerLock)
            {
                if (_maintainTimer is null)
                    return;

                state = _maintainState;
            }

            await ApplyLimitsAsync(state, onlyIfChanged: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"Failed to maintain processor TDP limits.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _isMaintaining, 0);
        }
    }

    private async Task ApplyLimitsAsync(ProcessorTDPState state, bool onlyIfChanged)
    {
        await IoLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (state.UseMSR && SupportsMSR)
            {
                // MSR writes set both limits at once and can't be read back through the same path, so rewrite them.
                if (state.Slow > 0 && state.Fast > 0)
                    await WriteMSRLimitsAsync(state.Slow, state.Fast).ConfigureAwait(false);

                return;
            }

            var targets = new Dictionary<ProcessorPowerLimit, int>(3);
            if (SupportsStapm && state.Stapm > 0)
                targets[ProcessorPowerLimit.Stapm] = state.Stapm;
            if (state.Fast > 0)
                targets[ProcessorPowerLimit.Fast] = state.Fast;
            if (state.Slow > 0)
                targets[ProcessorPowerLimit.Slow] = state.Slow;

            if (targets.Count == 0)
                return;

            var current = onlyIfChanged
                ? await ReadLimitsAsync().ConfigureAwait(false)
                : null;

            // Without a reading there is nothing to compare, so leave the limits alone rather than rewrite them blindly.
            if (current is { Count: 0 })
            {
                Log.Instance.Trace($"Couldn't read processor power limits, skipping maintenance.");
                return;
            }

            foreach (var (limit, watts) in targets)
            {
                if (current is not null && current.TryGetValue(limit, out var currentWatts) && currentWatts == watts)
                    continue;

                await WriteLimitAsync(limit, watts).ConfigureAwait(false);
            }
        }
        finally
        {
            IoLock.Release();
        }
    }
}
