using OdbDashboard.Vehicles;
using Shiny.Obd.Commands;

namespace OdbDashboard.Telemetry;

/// <summary>
/// Values the car does not report but that follow from what it does. Each one is computed only when
/// all of its inputs are present — a missing input yields a missing output, never a guess of zero.
/// </summary>
public static class DerivedMetrics
{
    const double UniversalGasConstant = 8.314;   // J/(mol·K)
    const double MolarMassAir = 28.97;           // g/mol

    /// <summary>Below this speed consumption per distance is meaningless (it tends to infinity at a stop).</summary>
    public const double MinimumSpeedForConsumptionKph = 3;

    /// <summary>Fallback average used for range before the trip computer has a figure of its own.</summary>
    public const double DefaultAverageConsumption = 6.5;

    public static void Apply(
        IDictionary<MetricId, double> values,
        VehicleProfile profile,
        VehicleCapabilities capabilities,
        FuelSystemState? fuelSystem,
        double? tripAverageConsumption)
    {
        Set(values, MetricId.FuelFlow, FuelFlowLitresPerHour(values, profile, fuelSystem));

        var flow = Get(values, MetricId.FuelFlow);
        var speed = Get(values, MetricId.VehicleSpeed);
        if (flow is { } f && speed is { } s && s >= MinimumSpeedForConsumptionKph)
        {
            var l100 = f / s * 100;
            Set(values, MetricId.InstantConsumption, l100);
            Set(values, MetricId.InstantEconomy, l100 > 0.01 ? 100 / l100 : null);
        }
        else
        {
            values.Remove(MetricId.InstantConsumption);
            values.Remove(MetricId.InstantEconomy);
        }

        var map = Get(values, MetricId.IntakeManifoldPressure);
        var baro = Get(values, MetricId.BarometricPressure);
        Set(values, MetricId.ManifoldVacuum, map is { } m && baro is { } b ? Math.Max(0, b - m) : null);

        Set(values, MetricId.DriveRatio, DriveRatio(Get(values, MetricId.EngineRpm), speed, profile.TyreRollingCircumferenceMetres));

        var torque = Get(values, MetricId.ActualEngineTorque);
        var rpm = Get(values, MetricId.EngineRpm);
        Set(values, MetricId.EnginePowerKw,
            torque is { } t && rpm is { } r && capabilities.ReferenceTorqueNm is { } reference
                ? Math.Max(0, EnginePower.Kilowatts((int)Math.Round(t), reference, (int)Math.Round(r)))
                : null);

        var level = Get(values, MetricId.FuelLevel);
        var average = tripAverageConsumption is > 1 and < 40 ? tripAverageConsumption.Value : DefaultAverageConsumption;
        Set(values, MetricId.EstimatedRange, level is { } lv ? lv / 100 * profile.FuelTankLitres / average * 100 : null);
    }

    /// <summary>
    /// Fuel flow in litres per hour, from the best source the car offers:
    /// 1. PID 5E (the ECU's own fuel rate), 2. MAF ÷ (AFR × λ), 3. speed-density from MAP, RPM and IAT.
    /// Deceleration fuel cut reads 0 regardless of source.
    /// </summary>
    public static double? FuelFlowLitresPerHour(IDictionary<MetricId, double> values, VehicleProfile profile, FuelSystemState? fuelSystem)
    {
        if (Get(values, MetricId.ReportedFuelRate) is { } reported)
            return reported;

        var rpm = Get(values, MetricId.EngineRpm);
        if (rpm is null or < 300)
            return rpm is null ? null : 0;   // engine off: no flow (but only if we know the engine is off)

        if (IsDecelerationFuelCut(values, profile, fuelSystem))
            return 0;

        var airGramsPerSecond = Get(values, MetricId.MassAirFlow) ?? SpeedDensityAirflow(values, profile);
        if (airGramsPerSecond is not { } air)
            return null;

        var lambda = Get(values, MetricId.CommandedLambda) is { } l and > 0.5 and < 2 ? l : 1.0;
        var fuelGramsPerSecond = air / (profile.StoichiometricAfr * lambda);
        return fuelGramsPerSecond * 3600 / profile.FuelDensityGramsPerLitre;
    }

    /// <summary>
    /// Ideal-gas estimate of air mass flow (g/s) for cars without a MAF sensor:
    /// ṁ = MAP × V<sub>d</sub> × VE × (rpm / 120) × M<sub>air</sub> / (R × IAT).
    /// </summary>
    public static double? SpeedDensityAirflow(IDictionary<MetricId, double> values, VehicleProfile profile)
    {
        if (Get(values, MetricId.IntakeManifoldPressure) is not { } mapKpa ||
            Get(values, MetricId.EngineRpm) is not { } rpm)
            return null;

        // Intake temperature moves the estimate ~3 % per 10 °C. If the car does not report it, outside
        // temperature is the next best thing, then a GCC-typical 30 °C — a fuel figure beats none.
        var iatC = Get(values, MetricId.IntakeAirTemperature) ?? Get(values, MetricId.AmbientAirTemperature) ?? 30;

        var iatKelvin = iatC + 273.15;
        var intakeStrokesPerSecond = rpm / 120.0;                          // four-stroke: one intake per 2 revs
        var litresPerSecond = profile.DisplacementLitres * profile.VolumetricEfficiency * intakeStrokesPerSecond;
        var molesPerSecond = mapKpa * litresPerSecond / (UniversalGasConstant * iatKelvin); // kPa·L = J
        return molesPerSecond * MolarMassAir;
    }

    /// <summary>Engine revolutions per wheel revolution (gearbox × final drive).</summary>
    public static double? DriveRatio(double? rpm, double? speedKph, double tyreCircumferenceMetres)
    {
        if (rpm is not { } r || speedKph is not { } s || s < 5 || r < 300 || tyreCircumferenceMetres <= 0)
            return null;

        var wheelRpm = s * 1000 / 60 / tyreCircumferenceMetres;
        return r / wheelRpm;
    }

    static bool IsDecelerationFuelCut(IDictionary<MetricId, double> values, VehicleProfile profile, FuelSystemState? fuelSystem)
    {
        if (fuelSystem != FuelSystemState.OpenLoopLoadOrDeceleration)
            return false;

        var pedal = Get(values, MetricId.AcceleratorPedal) ?? Get(values, MetricId.RelativeThrottle);
        var rpm = Get(values, MetricId.EngineRpm) ?? 0;
        return pedal is < 1.5 && rpm > profile.IdleRpm + 300;
    }

    static double? Get(IDictionary<MetricId, double> values, MetricId id) => values.TryGetValue(id, out var v) ? v : null;

    static void Set(IDictionary<MetricId, double> values, MetricId id, double? value)
    {
        if (value is { } v && double.IsFinite(v))
            values[id] = v;
        else
            values.Remove(id);
    }
}
