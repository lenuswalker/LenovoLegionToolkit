using System;
using System.IO;
using System.Threading.Tasks;
using LenovoLegionToolkit.Lib.Utils;

namespace LenovoLegionToolkit.Lib.System;

/// <summary>
/// Reads and writes Intel package power limits with the bundled KX utility. KX is started on demand for each call
/// and exits right away, so nothing stays resident between calls.
/// </summary>
/// <remarks>
/// The limits live in PACKAGE_RAPL_LIMIT, mirrored in MCHBAR at offset 59A0h (PL1) and 59A4h (PL2) and in MSR 0x610.
/// Values are in the default RAPL unit of 1/8 W; bit 15 enables the limit.
/// </remarks>
public class KX
{
    private const string MCHBAR_LIMIT_OFFSET = "59";
    private const string PL1_REGISTER = "a0";
    private const string PL2_REGISTER = "a4";
    private const int LIMIT_ENABLE_BIT = 0x8000;
    private const int RAPL_UNITS_PER_WATT = 8;

    private static readonly string KxPath = Path.Combine(AppContext.BaseDirectory, "Intel", "KX.exe");

    private string? _mchbar;

    public async Task<bool> InitAsync()
    {
        if (!File.Exists(KxPath))
        {
            Log.Instance.Trace($"KX.exe is missing, Intel power limits are unavailable.");
            return false;
        }

        // Host bridge register 48h holds MCHBAR; its high word is the base the limit registers sit under, e.g. 0xFEDC.
        var value = await ReadReturnValueAsync("/RdPci32 0 0 0 0x48").ConfigureAwait(false);
        if (value is null or 0)
        {
            Log.Instance.Trace($"Couldn't read MCHBAR, Intel power limits are unavailable.");
            return false;
        }

        _mchbar = $"0x{(value.Value >> 16) & 0xFFFF:X4}";

        Log.Instance.Trace($"KX initialized. [mchbar={_mchbar}]");

        return true;
    }

    public async Task<int> GetLimitAsync(ProcessorPowerLimit limit)
    {
        var register = RegisterFor(limit);
        if (register is null || _mchbar is null)
            return -1;

        var value = await ReadReturnValueAsync($"/rdmem16 {_mchbar}{MCHBAR_LIMIT_OFFSET}{register}").ConfigureAwait(false);
        if (value is null)
            return -1;

        return (int)((value.Value & ~LIMIT_ENABLE_BIT & 0xFFFF) / RAPL_UNITS_PER_WATT);
    }

    public async Task<bool> SetLimitAsync(ProcessorPowerLimit limit, int watts)
    {
        var register = RegisterFor(limit);
        if (register is null || _mchbar is null)
            return false;

        var (exitCode, _) = await CMD.RunAsync(KxPath, $"/wrmem16 {_mchbar}{MCHBAR_LIMIT_OFFSET}{register} 0x{LIMIT_ENABLE_BIT | ToRaplUnits(watts):X4}").ConfigureAwait(false);
        return exitCode == 0;
    }

    /// <summary>
    /// Writes both limits to MSR 0x610, for machines where the firmware ignores the MCHBAR mirror.
    /// The high dword holds PL2 with a 2.44 ms window, the low dword PL1 with clamping and a 28 s window.
    /// </summary>
    public async Task<bool> SetMSRLimitsAsync(int pl1, int pl2)
    {
        if (_mchbar is null)
            return false;

        var (exitCode, _) = await CMD.RunAsync(KxPath, $"/wrmsr 0x610 0x00438{ToRaplUnits(pl2):X3} 00DD8{ToRaplUnits(pl1):X3}").ConfigureAwait(false);
        return exitCode == 0;
    }

    private static async Task<long?> ReadReturnValueAsync(string arguments)
    {
        try
        {
            var (_, output) = await CMD.RunAsync(KxPath, arguments).ConfigureAwait(false);

            foreach (var line in output.Split('\n'))
            {
                var index = line.IndexOf("Return ", StringComparison.Ordinal);
                if (index < 0)
                    continue;

                if (long.TryParse(line.AsSpan(index + "Return ".Length).Trim(), out var value))
                    return value;
            }
        }
        catch (Exception ex)
        {
            Log.Instance.Trace($"KX call failed. [arguments={arguments}]", ex);
        }

        return null;
    }

    private static string? RegisterFor(ProcessorPowerLimit limit) => limit switch
    {
        ProcessorPowerLimit.Slow => PL1_REGISTER,
        ProcessorPowerLimit.Fast => PL2_REGISTER,
        _ => null
    };

    private static int ToRaplUnits(int watts) => Math.Clamp(watts * RAPL_UNITS_PER_WATT, 0, 0xFFF);
}
