using Shiny.Obd;

namespace OdbDashboard.Telemetry;

/// <summary>
/// The newer "multi-sensor" PIDs (SAE J1979 2010+): byte A is a bitmask of which sensors are fitted,
/// followed by one reading per sensor slot. Some ECUs — the 2025 Honda City's among them — report
/// coolant, intake air and MAF only this way and do not answer the classic PIDs 05 / 0F / 10.
/// Not in Shiny.Obd's StandardCommands, so they are defined here. Each returns the first fitted sensor.
/// </summary>
public static class MultiSensorCommands
{
    /// <summary>PID 67: engine coolant temperature, sensors 1–2, °C = byte − 40.</summary>
    public static ObdCommand<double> CoolantTemperature { get; } = new ByteTemperatureCommand(0x67, sensors: 2);

    /// <summary>PID 68: intake air temperature, up to six sensors (bank 1 sensors 1–3, bank 2 sensors 1–3), °C = byte − 40.</summary>
    public static ObdCommand<double> IntakeAirTemperature { get; } = new ByteTemperatureCommand(0x68, sensors: 6);

    /// <summary>PID 66: mass air flow sensors A and B, g/s = ((B × 256) + C) / 32.</summary>
    public static ObdCommand<double> MassAirFlow { get; } = new MassAirFlowCommand();

    sealed class ByteTemperatureCommand(byte pid, int sensors) : ObdCommand<double>(0x01, pid)
    {
        protected override double ParseData(byte[] data)
        {
            if (data.Length < 2)
                throw new ObdException($"PID {pid:X2} needs at least 2 bytes, got {data.Length}");
            var mask = data[0];
            for (var i = 0; i < sensors && i + 1 < data.Length; i++)
            {
                if ((mask & (1 << i)) != 0)
                    return data[i + 1] - 40;
            }
            // No bit set (seen on some ECUs): the first slot is still the fitted sensor.
            return data[1] - 40;
        }
    }

    sealed class MassAirFlowCommand() : ObdCommand<double>(0x01, 0x66)
    {
        protected override double ParseData(byte[] data)
        {
            if (data.Length < 3)
                throw new ObdException($"PID 66 needs at least 3 bytes, got {data.Length}");
            var useB = (data[0] & 0b01) == 0 && (data[0] & 0b10) != 0 && data.Length >= 5;
            var offset = useB ? 3 : 1;
            return ((data[offset] * 256) + data[offset + 1]) / 32.0;
        }
    }
}
