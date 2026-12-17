using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Utils;
using ZenStates.Core;

namespace LenovoLegionToolkit.Lib.Controllers.ProcessorTDP;

/// <summary>
/// STAPM, fast and slow PPT limits of AMD mobile APUs, sent to the SMU through PawnIO.
/// </summary>
public class AmdProcessorTDPController : ProcessorTDPController
{
    // Byte offsets 0x0, 0x8 and 0x10 of the APU PM table, the same layout on every APU family.
    private const int PM_TABLE_STAPM_LIMIT_INDEX = 0;
    private const int PM_TABLE_FAST_LIMIT_INDEX = 2;
    private const int PM_TABLE_SLOW_LIMIT_INDEX = 4;

    private Cpu? _cpu;

    public override bool SupportsStapm => true;
    public override bool SupportsMSR => false;

    protected override Task<bool> InitializeAsync() => Task.Run(() =>
    {
        if (PawnIOHelper.GetPawnIOState() != PawnIOState.Installed)
        {
            Log.Instance.Trace($"PawnIO is not ready, AMD power limits are unavailable.");
            return false;
        }

        // Only the SMU and PM table are needed. Leave out the other modules, and their one second refresh timers.
        var cpu = new Cpu(new CpuInitSettings
        {
            Timings = new() { Enabled = false, Autorefresh = false },
            Aod = new() { Enabled = false },
            Wmi = new() { Enabled = false },
            Sensors = new() { Enabled = true, Autorefresh = false },
        });

        if (cpu.smu.SMU_TYPE is not (SMU.SmuType.TYPE_APU0 or SMU.SmuType.TYPE_APU1 or SMU.SmuType.TYPE_APU2))
        {
            Log.Instance.Trace($"Not an AMD APU, power limits are unavailable. [codeName={cpu.info.codeName}, smuType={cpu.smu.SMU_TYPE}]");
            cpu.Dispose();
            return false;
        }

        // An SMU that does not answer still acknowledges commands, so writes would look successful while doing nothing.
        if (cpu.smu.Version == 0)
        {
            Log.Instance.Trace($"The SMU did not respond, power limits are unavailable. [codeName={cpu.info.codeName}]");
            cpu.Dispose();
            return false;
        }

        _cpu = cpu;

        Log.Instance.Trace($"AMD power limits initialized. [codeName={cpu.info.codeName}, smuVersion={cpu.smu.Version:X}]");

        return true;
    });

    protected override Task<Dictionary<ProcessorPowerLimit, int>> ReadLimitsAsync() => Task.Run(() =>
    {
        var limits = new Dictionary<ProcessorPowerLimit, int>(3);

        var cpu = _cpu;
        if (cpu is null)
            return limits;

        var status = cpu.RefreshPowerTable();
        var table = cpu.powerTable?.Table;
        if (status != SMU.Status.OK || table is null || table.Length <= PM_TABLE_SLOW_LIMIT_INDEX)
        {
            Log.Instance.Trace($"Couldn't read the PM table. [status={status}]");
            return limits;
        }

        AddIfValid(limits, ProcessorPowerLimit.Stapm, table[PM_TABLE_STAPM_LIMIT_INDEX]);
        AddIfValid(limits, ProcessorPowerLimit.Fast, table[PM_TABLE_FAST_LIMIT_INDEX]);
        AddIfValid(limits, ProcessorPowerLimit.Slow, table[PM_TABLE_SLOW_LIMIT_INDEX]);

        return limits;
    });

    protected override Task WriteLimitAsync(ProcessorPowerLimit limit, int watts) => Task.Run(() =>
    {
        var cpu = _cpu;
        if (cpu is null || watts <= 0)
            return;

        // ZenStates takes watts and converts them to the milliwatts the SMU expects; milliwatts here would be clamped to the maximum.
        var status = limit switch
        {
            ProcessorPowerLimit.Stapm => cpu.SetStapmLimit((uint)watts),
            ProcessorPowerLimit.Fast => cpu.SetFastLimit((uint)watts),
            ProcessorPowerLimit.Slow => cpu.SetSlowLimit((uint)watts),
            _ => SMU.Status.UNKNOWN_CMD
        };

        Log.Instance.Trace($"Set {limit} limit to {watts} W. [status={status}]");
    });

    private static void AddIfValid(Dictionary<ProcessorPowerLimit, int> limits, ProcessorPowerLimit limit, float value)
    {
        if (float.IsFinite(value) && value > 0)
            limits[limit] = (int)Math.Round(value);
    }
}
