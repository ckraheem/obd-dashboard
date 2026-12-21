using OdbDashboard.Vehicles;

namespace OdbDashboard.Telemetry;

/// <summary>
/// Labels, ranges and thresholds for every <see cref="MetricId"/>, scaled to one vehicle profile.
/// </summary>
public sealed class MetricCatalog
{
    readonly Dictionary<MetricId, MetricDefinition> definitions;

    public MetricCatalog(VehicleProfile profile)
    {
        Profile = profile;
        definitions = Build(profile).ToDictionary(x => x.Id);
    }

    public VehicleProfile Profile { get; }

    public MetricDefinition this[MetricId id] => definitions[id];

    public IEnumerable<MetricDefinition> All => definitions.Values;

    public IEnumerable<MetricDefinition> InTier(PollTier tier) => definitions.Values.Where(x => x.Tier == tier);

    static IEnumerable<MetricDefinition> Build(VehicleProfile p)
    {
        // ── Fast ─────────────────────────────────────────────────────────────
        yield return new()
        {
            Id = MetricId.EngineRpm, Label = "Engine speed", ShortLabel = "RPM", Unit = "rpm",
            Category = MetricCategory.Engine, Tier = PollTier.Fast, Pid = 0x0C,
            Minimum = 0, Maximum = p.TachometerMaxRpm, WarnHigh = p.RedlineRpm - 500, DangerHigh = p.RedlineRpm
        };
        yield return new()
        {
            Id = MetricId.VehicleSpeed, Label = "Vehicle speed", ShortLabel = "SPEED", Unit = "km/h",
            Category = MetricCategory.Motion, Tier = PollTier.Fast, Pid = 0x0D,
            Minimum = 0, Maximum = p.SpeedometerMaxKph, WarnHigh = 140, DangerHigh = 160,
            Description = "Speed as the engine ECU sees it. Amber from 140 km/h (the highest common GCC highway limit), red from 160."
        };
        yield return new()
        {
            Id = MetricId.RelativeThrottle, Label = "Throttle (relative)", ShortLabel = "THR", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Fast, Pid = 0x45,
            Minimum = 0, Maximum = 100,
            Description = "Throttle plate position referenced to its learned closed stop — reads 0 % at rest."
        };
        yield return new()
        {
            Id = MetricId.AbsoluteThrottle, Label = "Throttle (absolute)", ShortLabel = "THR ABS", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Fast, Pid = 0x11,
            Minimum = 0, Maximum = 100,
            Description = "Raw throttle plate position. Never reads 0 — a closed plate typically shows 12–18 %."
        };
        yield return new()
        {
            Id = MetricId.AcceleratorPedal, Label = "Accelerator pedal", ShortLabel = "PEDAL", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Fast, Pid = 0x5A,
            Minimum = 0, Maximum = 100,
            Description = "What your foot is asking for (the drive-by-wire input)."
        };
        yield return new()
        {
            Id = MetricId.EngineLoad, Label = "Calculated load", ShortLabel = "LOAD", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Fast, Pid = 0x04,
            Minimum = 0, Maximum = 100, WarnHigh = 90
        };
        yield return new()
        {
            Id = MetricId.IntakeManifoldPressure, Label = "Manifold pressure", ShortLabel = "MAP", Unit = "kPa",
            Category = MetricCategory.Air, Tier = PollTier.Fast, Pid = 0x0B,
            Minimum = 0, Maximum = p.IsTurbocharged ? 250 : 110
        };

        // ── Medium ───────────────────────────────────────────────────────────
        yield return new()
        {
            Id = MetricId.CoolantTemperature, Label = "Coolant temperature", ShortLabel = "COOLANT", Unit = "°C",
            Category = MetricCategory.Temperature, Tier = PollTier.Medium, Pid = 0x05,
            Minimum = 40, Maximum = 130, WarnLow = 60, WarnHigh = p.CoolantWarnCelsius, DangerHigh = p.CoolantDangerCelsius,
            Description = "Normal operating range is about 85–100 °C; the fan cycles around 95–100 °C."
        };
        yield return new()
        {
            Id = MetricId.IntakeAirTemperature, Label = "Intake air temperature", ShortLabel = "IAT", Unit = "°C",
            Category = MetricCategory.Temperature, Tier = PollTier.Medium, Pid = 0x0F,
            Minimum = 0, Maximum = 90, WarnHigh = 65, DangerHigh = 80,
            Description = "Air the engine is breathing, warmed by the engine bay. Higher IAT = less power; GCC summer heat-soak shows here."
        };
        yield return new()
        {
            Id = MetricId.TimingAdvance, Label = "Ignition timing", ShortLabel = "TIMING", Unit = "°",
            Category = MetricCategory.Engine, Tier = PollTier.Medium, Pid = 0x0E,
            Minimum = -10, Maximum = 50, Decimals = 1,
            Description = "Spark advance on cylinder 1, degrees before top dead centre. Sudden drops under load can mean knock retard (low-octane fuel)."
        };
        yield return new()
        {
            Id = MetricId.ShortTermFuelTrimBank1, Label = "Short-term fuel trim", ShortLabel = "STFT", Unit = "%",
            Category = MetricCategory.Fuel, Tier = PollTier.Medium, Pid = 0x06,
            Minimum = -25, Maximum = 25, Decimals = 1,
            WarnLow = -p.FuelTrimDangerPercent, WarnHigh = p.FuelTrimDangerPercent,
            Description = "Instant mixture correction. Swinging around 0 is healthy; positive = ECU adding fuel."
        };
        yield return new()
        {
            Id = MetricId.LongTermFuelTrimBank1, Label = "Long-term fuel trim", ShortLabel = "LTFT", Unit = "%",
            Category = MetricCategory.Fuel, Tier = PollTier.Medium, Pid = 0x07,
            Minimum = -25, Maximum = 25, Decimals = 1,
            WarnLow = -p.FuelTrimWarnPercent, WarnHigh = p.FuelTrimWarnPercent,
            DangerLow = -p.FuelTrimDangerPercent, DangerHigh = p.FuelTrimDangerPercent,
            Description = "Learned mixture correction. Beyond ±10 % points at a vacuum leak, dirty MAF/MAP or weak fuel pump."
        };
        yield return new()
        {
            Id = MetricId.MassAirFlow, Label = "Mass air flow", ShortLabel = "MAF", Unit = "g/s",
            Category = MetricCategory.Air, Tier = PollTier.Medium, Pid = 0x10,
            Minimum = 0, Maximum = Math.Round(p.DisplacementLitres * 50), Decimals = 1
        };
        yield return new()
        {
            Id = MetricId.CommandedLambda, Label = "Commanded lambda", ShortLabel = "λ CMD", Unit = "λ",
            Category = MetricCategory.Fuel, Tier = PollTier.Medium, Pid = 0x44,
            Minimum = 0.7, Maximum = 1.3, Decimals = 3,
            Description = "Mixture the ECU is targeting. 1.000 = stoichiometric; below 1 = enrichment (full throttle, protection)."
        };
        yield return new()
        {
            Id = MetricId.ControlModuleVoltage, Label = "System voltage", ShortLabel = "VOLTS", Unit = "V",
            Category = MetricCategory.Electrical, Tier = PollTier.Medium, Pid = 0x42,
            Minimum = 10, Maximum = 16, Decimals = 1,
            WarnLow = 12.2, WarnHigh = 14.9, DangerLow = 11.8, DangerHigh = 15.5,
            Description = "ECU supply voltage. Engine running: 13.5–14.7 V. Honda's smart charging can dip to ~12.5 V while cruising."
        };
        yield return new()
        {
            Id = MetricId.AbsoluteLoad, Label = "Absolute load", ShortLabel = "ABS LOAD", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Medium, Pid = 0x43,
            Minimum = 0, Maximum = p.IsTurbocharged ? 250 : 120,
            Description = "Air charge per stroke relative to a full cylinder. Not capped at 100 %."
        };
        yield return new()
        {
            Id = MetricId.ReportedFuelRate, Label = "Fuel rate (ECU)", ShortLabel = "FUEL RATE", Unit = "L/h",
            Category = MetricCategory.Fuel, Tier = PollTier.Medium, Pid = 0x5E,
            Minimum = 0, Maximum = 30, Decimals = 2
        };
        yield return new()
        {
            Id = MetricId.UpstreamLambda, Label = "Upstream A/F sensor", ShortLabel = "λ B1S1", Unit = "λ",
            Category = MetricCategory.Emissions, Tier = PollTier.Medium,
            Minimum = 0.7, Maximum = 1.3, Decimals = 3,
            Description = "Measured exhaust lambda before the catalyst. Should track commanded lambda closely."
        };
        yield return new()
        {
            Id = MetricId.DownstreamO2Voltage, Label = "Downstream O₂ sensor", ShortLabel = "O₂ B1S2", Unit = "V",
            Category = MetricCategory.Emissions, Tier = PollTier.Medium,
            Minimum = 0, Maximum = 1.1, Decimals = 3,
            Description = "After the catalyst. A healthy cat holds this steady around 0.6–0.7 V; mirroring the upstream swing means a tired catalyst."
        };
        yield return new()
        {
            Id = MetricId.CatalystTemperatureBank1, Label = "Catalyst temperature", ShortLabel = "CAT", Unit = "°C",
            Category = MetricCategory.Temperature, Tier = PollTier.Medium, Pid = 0x3C,
            Minimum = 0, Maximum = 1000, WarnHigh = 850, DangerHigh = 950,
            Description = "Modelled bank 1 sensor 1 catalyst temperature."
        };
        yield return new()
        {
            Id = MetricId.CommandedEvapPurge, Label = "EVAP purge", ShortLabel = "PURGE", Unit = "%",
            Category = MetricCategory.Emissions, Tier = PollTier.Medium, Pid = 0x2E,
            Minimum = 0, Maximum = 100
        };
        yield return new()
        {
            Id = MetricId.FuelSystemState, Label = "Fuel system loop", ShortLabel = "LOOP", Unit = "",
            Category = MetricCategory.Fuel, Tier = PollTier.Medium, Pid = 0x03,
            Minimum = 0, Maximum = 5,
            Description = "Open/closed-loop state as a J1979 enumeration — shown as text, not a number."
        };
        yield return new()
        {
            Id = MetricId.ActualEngineTorque, Label = "Actual torque", ShortLabel = "TORQUE", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Medium, Pid = 0x62,
            Minimum = -25, Maximum = 100
        };

        // ── Slow ─────────────────────────────────────────────────────────────
        yield return new()
        {
            Id = MetricId.FuelLevel, Label = "Fuel level", ShortLabel = "FUEL", Unit = "%",
            Category = MetricCategory.Fuel, Tier = PollTier.Slow, Pid = 0x2F,
            Minimum = 0, Maximum = 100, WarnLow = p.LowFuelWarnPercent, DangerLow = p.LowFuelWarnPercent / 2
        };
        yield return new()
        {
            Id = MetricId.BarometricPressure, Label = "Barometric pressure", ShortLabel = "BARO", Unit = "kPa",
            Category = MetricCategory.Air, Tier = PollTier.Slow, Pid = 0x33,
            Minimum = 70, Maximum = 110
        };
        yield return new()
        {
            Id = MetricId.AmbientAirTemperature, Label = "Outside temperature", ShortLabel = "OUTSIDE", Unit = "°C",
            Category = MetricCategory.Temperature, Tier = PollTier.Slow, Pid = 0x46,
            Minimum = -10, Maximum = 60, WarnHigh = 48
        };
        yield return new()
        {
            Id = MetricId.EngineOilTemperature, Label = "Oil temperature", ShortLabel = "OIL", Unit = "°C",
            Category = MetricCategory.Temperature, Tier = PollTier.Slow, Pid = 0x5C,
            Minimum = 40, Maximum = 150, WarnHigh = 125, DangerHigh = 135
        };
        yield return new()
        {
            Id = MetricId.RunTimeSinceStart, Label = "Run time since start", ShortLabel = "RUN", Unit = "s",
            Category = MetricCategory.Engine, Tier = PollTier.Slow, Pid = 0x1F,
            Minimum = 0, Maximum = 7200
        };
        yield return new()
        {
            Id = MetricId.DistanceSinceCodesCleared, Label = "Distance since codes cleared", ShortLabel = "SINCE CLR", Unit = "km",
            Category = MetricCategory.Distance, Tier = PollTier.Slow, Pid = 0x31,
            Minimum = 0, Maximum = 65535
        };
        yield return new()
        {
            Id = MetricId.WarmUpsSinceCodesCleared, Label = "Warm-ups since codes cleared", ShortLabel = "WARM-UPS", Unit = "",
            Category = MetricCategory.Distance, Tier = PollTier.Slow, Pid = 0x30,
            Minimum = 0, Maximum = 255
        };
        yield return new()
        {
            Id = MetricId.Odometer, Label = "Odometer", ShortLabel = "ODO", Unit = "km",
            Category = MetricCategory.Distance, Tier = PollTier.Slow, Pid = 0xA6,
            Minimum = 0, Maximum = 999999
        };

        // ── Honda modules (service 22): engine extras, brakes ───────────────────
        for (var cylinder = 1; cylinder <= 4; cylinder++)
        {
            yield return new()
            {
                Id = MetricId.MisfiresCylinder1 + (cylinder - 1), Label = $"Misfires, cylinder {cylinder}", ShortLabel = $"MISFIRE {cylinder}", Unit = "",
                Category = MetricCategory.Engine, Tier = PollTier.Slow,
                Minimum = 0, Maximum = 50, WarnHigh = 5, DangerHigh = 20,
                Description = "Misfires the engine counted on this cylinder (Honda engine ECU). Should stay at 0; a cylinder that keeps counting points to a plug, coil or injector."
            };
        }
        yield return new()
        {
            Id = MetricId.VtecEngaged, Label = "VTEC", ShortLabel = "VTEC", Unit = "",
            Category = MetricCategory.Engine, Tier = PollTier.Medium, States = ["OFF", "ON"],
            Minimum = 0, Maximum = 1,
            Description = "The VTEC solenoid: ON when the engine switches to the high-lift cam profile."
        };
        yield return new()
        {
            Id = MetricId.VtcDuty, Label = "Cam timing control (VTC)", ShortLabel = "VTC", Unit = "%",
            Category = MetricCategory.Engine, Tier = PollTier.Medium,
            Minimum = 0, Maximum = 100
        };
        yield return new()
        {
            Id = MetricId.AcCompressor, Label = "A/C compressor", ShortLabel = "A/C", Unit = "",
            Category = MetricCategory.Engine, Tier = PollTier.Medium, States = ["OFF", "ON"],
            Minimum = 0, Maximum = 1,
            Description = "The A/C compressor clutch. While it is engaged the engine burns noticeably more fuel at idle and in town."
        };
        yield return new()
        {
            Id = MetricId.BrakePressure, Label = "Brake pressure", ShortLabel = "BRAKE", Unit = "bar",
            Category = MetricCategory.Motion, Tier = PollTier.Medium,
            Minimum = 0, Maximum = 100,
            Description = "Brake line pressure from the VSA unit — how hard the pedal is pressed."
        };

        // ── Derived ──────────────────────────────────────────────────────────
        yield return new()
        {
            Id = MetricId.FuelFlow, Label = "Fuel flow", ShortLabel = "FLOW", Unit = "L/h",
            Category = MetricCategory.Fuel, Tier = PollTier.Derived,
            Minimum = 0, Maximum = Math.Round(p.DisplacementLitres * 12), Decimals = 2,
            Description = "From the ECU's fuel rate if it reports one, otherwise from mass air flow ÷ air/fuel ratio, otherwise estimated from manifold pressure."
        };
        yield return new()
        {
            Id = MetricId.InstantConsumption, Label = "Instant consumption", ShortLabel = "L/100", Unit = "L/100km",
            Category = MetricCategory.Fuel, Tier = PollTier.Derived,
            Minimum = 0, Maximum = 25, Decimals = 1, WarnHigh = 15
        };
        yield return new()
        {
            Id = MetricId.InstantEconomy, Label = "Instant economy", ShortLabel = "KM/L", Unit = "km/L",
            Category = MetricCategory.Fuel, Tier = PollTier.Derived,
            Minimum = 0, Maximum = 40, Decimals = 1
        };
        yield return new()
        {
            Id = MetricId.ManifoldVacuum, Label = "Manifold vacuum", ShortLabel = "VAC", Unit = "kPa",
            Category = MetricCategory.Air, Tier = PollTier.Derived,
            Minimum = 0, Maximum = 80,
            Description = "Barometric minus manifold pressure. High vacuum = light load; near zero = wide open throttle."
        };
        yield return new()
        {
            Id = MetricId.DriveRatio, Label = "Overall drive ratio", ShortLabel = "RATIO", Unit = ":1",
            Category = MetricCategory.Motion, Tier = PollTier.Derived,
            Minimum = 0, Maximum = 20, Decimals = 2,
            Description = p.Transmission == TransmissionKind.Cvt
                ? "Engine revs ÷ wheel revs — on a CVT this is the live pulley ratio times the final drive."
                : "Engine revs ÷ wheel revs — steps with each gear."
        };
        yield return new()
        {
            Id = MetricId.EnginePowerKw, Label = "Engine power", ShortLabel = "POWER", Unit = "kW",
            Category = MetricCategory.Engine, Tier = PollTier.Derived,
            Minimum = 0, Maximum = Math.Ceiling((p.PeakPowerKw ?? 100) * 1.1),
            Description = "Flywheel power from actual torque × reference torque × rpm. Not a wheel/dyno figure."
        };
        yield return new()
        {
            Id = MetricId.EstimatedRange, Label = "Estimated range", ShortLabel = "RANGE", Unit = "km",
            Category = MetricCategory.Distance, Tier = PollTier.Derived,
            Minimum = 0, Maximum = 900, WarnLow = 60, DangerLow = 30
        };
    }
}
