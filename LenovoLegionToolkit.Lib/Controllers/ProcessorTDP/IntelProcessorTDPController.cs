using System.Collections.Generic;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.System;
using LenovoLegionToolkit.Lib.Utils;

namespace LenovoLegionToolkit.Lib.Controllers.ProcessorTDP;

/// <summary>
/// PL1 (slow) and PL2 (fast) package power limits of Intel processors, written with the bundled KX utility.
/// </summary>
public class IntelProcessorTDPController : ProcessorTDPController
{
    private readonly KX _kx = new();

    public override bool SupportsStapm => false;
    public override bool SupportsMSR => true;

    protected override Task<bool> InitializeAsync() => _kx.InitAsync();

    protected override async Task<Dictionary<ProcessorPowerLimit, int>> ReadLimitsAsync()
    {
        var limits = new Dictionary<ProcessorPowerLimit, int>(2);

        var fast = await _kx.GetLimitAsync(ProcessorPowerLimit.Fast).ConfigureAwait(false);
        if (fast > 0)
            limits[ProcessorPowerLimit.Fast] = fast;

        var slow = await _kx.GetLimitAsync(ProcessorPowerLimit.Slow).ConfigureAwait(false);
        if (slow > 0)
            limits[ProcessorPowerLimit.Slow] = slow;

        return limits;
    }

    protected override async Task WriteLimitAsync(ProcessorPowerLimit limit, int watts)
    {
        if (watts <= 0 || limit == ProcessorPowerLimit.Stapm)
            return;

        var result = await _kx.SetLimitAsync(limit, watts).ConfigureAwait(false);

        Log.Instance.Trace($"Set {limit} limit to {watts} W. [result={result}]");
    }

    protected override async Task WriteMSRLimitsAsync(int slow, int fast)
    {
        var result = await _kx.SetMSRLimitsAsync(slow, fast).ConfigureAwait(false);

        Log.Instance.Trace($"Set MSR limits PL1={slow} W, PL2={fast} W. [result={result}]");
    }
}
