using Shiny.Obd;

namespace OdbDashboard.Telemetry;

/// <summary>
/// Mode 01 PID 3C–3F: catalyst temperature, °C = ((A × 256) + B) / 10 − 40.
/// Not in Shiny.Obd's StandardCommands, so it is defined here.
/// </summary>
public sealed class CatalystTemperatureCommand : ObdCommand<double>
{
    public CatalystTemperatureCommand(byte pid) : base(0x01, pid)
    {
        if (pid is < 0x3C or > 0x3F)
            throw new ArgumentOutOfRangeException(nameof(pid), "Catalyst temperature PIDs are 3C–3F");
    }

    /// <summary>Bank 1, sensor 1.</summary>
    public static CatalystTemperatureCommand Bank1Sensor1() => new(0x3C);

    protected override double ParseData(byte[] data)
    {
        if (data.Length < 2)
            throw new ObdException($"Catalyst temperature needs 2 bytes, got {data.Length}");
        return ((data[0] * 256) + data[1]) / 10.0 - 40;
    }
}
