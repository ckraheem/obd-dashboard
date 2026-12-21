using Shiny.Obd;
using Shiny.Obd.Commands;

namespace OdbDashboard.Telemetry;

/// <summary>Reads one metric from the bus.</summary>
public sealed record MetricReader(MetricId Id, PollTier Tier, byte Pid, Func<IObdConnection, CancellationToken, Task<double>> Read);

/// <summary>
/// Maps each readable <see cref="MetricId"/> onto a Shiny.Obd command, keeping only those the car
/// says it supports. Where two PIDs measure the same thing, the better one wins and the other is
/// not polled at all (every PID costs a full adapter round trip).
/// </summary>
public static class MetricReaders
{
    public static IReadOnlyList<MetricReader> For(VehicleCapabilities caps)
    {
        var list = new List<MetricReader>();

        void Add(MetricId id, PollTier tier, byte pid, Func<IObdConnection, CancellationToken, Task<double>> read)
        {
            if (caps.Supports(pid))
                list.Add(new MetricReader(id, tier, pid, read));
        }

        // Fast
        Add(MetricId.EngineRpm, PollTier.Fast, 0x0C, async (c, ct) => await c.Execute(StandardCommands.EngineRpm, ct));
        Add(MetricId.VehicleSpeed, PollTier.Fast, 0x0D, async (c, ct) => await c.Execute(StandardCommands.VehicleSpeed, ct));
        if (caps.Supports(0x45))
            Add(MetricId.RelativeThrottle, PollTier.Fast, 0x45, (c, ct) => c.Execute(StandardCommands.RelativeThrottlePosition, ct));
        else
            Add(MetricId.AbsoluteThrottle, PollTier.Fast, 0x11, (c, ct) => c.Execute(StandardCommands.ThrottlePosition, ct));

        if (caps.Supports(0x5A))
            Add(MetricId.AcceleratorPedal, PollTier.Fast, 0x5A, (c, ct) => c.Execute(StandardCommands.RelativeAcceleratorPedalPosition, ct));
        else
            Add(MetricId.AcceleratorPedal, PollTier.Fast, 0x49, (c, ct) => c.Execute(AcceleratorPedalPositionCommand.D(), ct));

        Add(MetricId.EngineLoad, PollTier.Fast, 0x04, (c, ct) => c.Execute(StandardCommands.CalculatedEngineLoad, ct));
        Add(MetricId.IntakeManifoldPressure, PollTier.Fast, 0x0B, async (c, ct) => await c.Execute(StandardCommands.IntakeManifoldPressure, ct));

        // Medium
        // Classic PIDs first; the multi-sensor PIDs 66/67/68 are what the 2025 City's engine answers instead.
        if (caps.Supports(0x05))
            Add(MetricId.CoolantTemperature, PollTier.Medium, 0x05, async (c, ct) => await c.Execute(StandardCommands.CoolantTemperature, ct));
        else
            Add(MetricId.CoolantTemperature, PollTier.Medium, 0x67, (c, ct) => c.Execute(MultiSensorCommands.CoolantTemperature, ct));
        if (caps.Supports(0x0F))
            Add(MetricId.IntakeAirTemperature, PollTier.Medium, 0x0F, async (c, ct) => await c.Execute(StandardCommands.IntakeAirTemperature, ct));
        else
            Add(MetricId.IntakeAirTemperature, PollTier.Medium, 0x68, (c, ct) => c.Execute(MultiSensorCommands.IntakeAirTemperature, ct));
        Add(MetricId.TimingAdvance, PollTier.Medium, 0x0E, (c, ct) => c.Execute(StandardCommands.TimingAdvance, ct));
        Add(MetricId.ShortTermFuelTrimBank1, PollTier.Medium, 0x06, (c, ct) => c.Execute(FuelTrimCommand.ShortTermBank1(), ct));
        Add(MetricId.LongTermFuelTrimBank1, PollTier.Medium, 0x07, (c, ct) => c.Execute(FuelTrimCommand.LongTermBank1(), ct));
        if (caps.Supports(0x10))
            Add(MetricId.MassAirFlow, PollTier.Medium, 0x10, (c, ct) => c.Execute(StandardCommands.MassAirFlow, ct));
        else
            Add(MetricId.MassAirFlow, PollTier.Medium, 0x66, (c, ct) => c.Execute(MultiSensorCommands.MassAirFlow, ct));
        Add(MetricId.CommandedLambda, PollTier.Medium, 0x44, (c, ct) => c.Execute(StandardCommands.CommandedAirFuelRatio, ct));
        Add(MetricId.ControlModuleVoltage, PollTier.Medium, 0x42, (c, ct) => c.Execute(StandardCommands.ControlModuleVoltage, ct));
        Add(MetricId.AbsoluteLoad, PollTier.Medium, 0x43, (c, ct) => c.Execute(StandardCommands.AbsoluteLoadValue, ct));
        Add(MetricId.ReportedFuelRate, PollTier.Medium, 0x5E, (c, ct) => c.Execute(StandardCommands.EngineFuelRate, ct));
        Add(MetricId.CatalystTemperatureBank1, PollTier.Medium, 0x3C, (c, ct) => c.Execute(CatalystTemperatureCommand.Bank1Sensor1(), ct));
        Add(MetricId.CommandedEvapPurge, PollTier.Medium, 0x2E, (c, ct) => c.Execute(StandardCommands.CommandedEvaporativePurge, ct));
        Add(MetricId.FuelSystemState, PollTier.Medium, 0x03, async (c, ct) =>
        {
            var status = await c.Execute(StandardCommands.FuelSystemStatus, ct);
            return status.System1 is { } s ? (double)(int)s : double.NaN;
        });
        if (caps.ReferenceTorqueNm is not null)
            Add(MetricId.ActualEngineTorque, PollTier.Medium, 0x62, async (c, ct) => await c.Execute(StandardCommands.ActualEngineTorque, ct));

        if (caps.UpstreamLambdaPid is { } lambdaPid && caps.UpstreamSensorIndex is { } upIndex)
        {
            var command = lambdaPid >= 0x34
                ? OxygenSensorLambdaCommand.WithCurrent(upIndex)
                : OxygenSensorLambdaCommand.WithVoltage(upIndex);
            Add(MetricId.UpstreamLambda, PollTier.Medium, lambdaPid, async (c, ct) => (await c.Execute(command, ct)).Lambda);
        }
        if (caps.DownstreamSensorIndex is { } downIndex)
        {
            var command = OxygenSensorVoltageCommand.Sensor(downIndex);
            Add(MetricId.DownstreamO2Voltage, PollTier.Medium, (byte)(0x13 + downIndex), async (c, ct) => (await c.Execute(command, ct)).Volts);
        }

        // Slow
        Add(MetricId.FuelLevel, PollTier.Slow, 0x2F, (c, ct) => c.Execute(StandardCommands.FuelLevel, ct));
        Add(MetricId.BarometricPressure, PollTier.Slow, 0x33, async (c, ct) => await c.Execute(StandardCommands.BarometricPressure, ct));
        Add(MetricId.AmbientAirTemperature, PollTier.Slow, 0x46, async (c, ct) => await c.Execute(StandardCommands.AmbientAirTemperature, ct));
        Add(MetricId.EngineOilTemperature, PollTier.Slow, 0x5C, async (c, ct) => await c.Execute(StandardCommands.EngineOilTemperature, ct));
        Add(MetricId.RunTimeSinceStart, PollTier.Slow, 0x1F, async (c, ct) => (await c.Execute(StandardCommands.RuntimeSinceStart, ct)).TotalSeconds);
        Add(MetricId.DistanceSinceCodesCleared, PollTier.Slow, 0x31, async (c, ct) => await c.Execute(StandardCommands.DistanceSinceCodesCleared, ct));
        Add(MetricId.WarmUpsSinceCodesCleared, PollTier.Slow, 0x30, async (c, ct) => await c.Execute(StandardCommands.WarmUpsSinceCodesCleared, ct));
        Add(MetricId.Odometer, PollTier.Slow, 0xA6, (c, ct) => c.Execute(StandardCommands.Odometer, ct));

        return list;
    }
}
