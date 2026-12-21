namespace OdbDashboard.Telemetry;

/// <summary>Every value the dashboard can show — read from the bus or derived from other readings.</summary>
public enum MetricId
{
    // ── Read: fast tier (every cycle) ──────────────────────────────────────
    EngineRpm,
    VehicleSpeed,
    RelativeThrottle,
    AbsoluteThrottle,
    AcceleratorPedal,
    EngineLoad,
    IntakeManifoldPressure,

    // ── Read: medium tier ──────────────────────────────────────────────────
    CoolantTemperature,
    IntakeAirTemperature,
    TimingAdvance,
    ShortTermFuelTrimBank1,
    LongTermFuelTrimBank1,
    MassAirFlow,
    CommandedLambda,
    ControlModuleVoltage,
    AbsoluteLoad,
    ReportedFuelRate,
    UpstreamLambda,
    DownstreamO2Voltage,
    CatalystTemperatureBank1,
    CommandedEvapPurge,
    FuelSystemState,
    ActualEngineTorque,

    // ── Read: slow tier ────────────────────────────────────────────────────
    FuelLevel,
    BarometricPressure,
    AmbientAirTemperature,
    EngineOilTemperature,
    RunTimeSinceStart,
    DistanceSinceCodesCleared,
    WarmUpsSinceCodesCleared,
    Odometer,

    // ── Read from other Honda modules (service 22, see HondaDids) ──────────
    MisfiresCylinder1,
    MisfiresCylinder2,
    MisfiresCylinder3,
    MisfiresCylinder4,
    VtecEngaged,
    VtcDuty,
    AcCompressor,
    BrakePressure,

    // ── Derived ────────────────────────────────────────────────────────────
    FuelFlow,
    InstantConsumption,
    InstantEconomy,
    ManifoldVacuum,
    DriveRatio,
    EnginePowerKw,
    EstimatedRange,
}

public enum PollTier
{
    /// <summary>Every cycle — what the needles show.</summary>
    Fast,
    /// <summary>Every few cycles — temperatures, trims, sensors.</summary>
    Medium,
    /// <summary>Every ~15 cycles — values that change over minutes.</summary>
    Slow,
    /// <summary>Not read: computed from other metrics after each cycle.</summary>
    Derived
}

public enum MetricCategory
{
    Engine,
    Motion,
    Air,
    Fuel,
    Temperature,
    Electrical,
    Emissions,
    Distance
}

public enum MetricLevel
{
    Unknown,
    Normal,
    Warning,
    Danger
}
