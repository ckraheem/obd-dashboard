namespace OdbDashboard.Vehicles;

/// <summary>
/// Everything the dashboard needs to know about one car that the OBD-II bus will not tell it:
/// gauge ranges, the physical constants behind derived values (fuel flow, range, drive ratio),
/// and the bus protocol to pin so reconnects skip the ELM327 protocol search.
/// </summary>
/// <remarks>
/// A profile never decides which PIDs exist — the supported-PID bitmask read at connect time does.
/// The profile only says how to <em>present</em> and <em>derive</em> from whatever the car answers.
/// </remarks>
public sealed record VehicleProfile
{
    /// <summary>Stable key used for persistence (never shown).</summary>
    public required string Id { get; init; }

    public required string Make { get; init; }
    public required string Model { get; init; }
    public required int ModelYear { get; init; }
    public string? Trim { get; init; }
    public string? Market { get; init; }

    public string DisplayName => string.Join(' ', new[] { ModelYear > 0 ? ModelYear.ToString() : null, Make, Model, Trim, Market is null ? null : $"({Market})" }
        .Where(x => !string.IsNullOrWhiteSpace(x)));

    // ── Engine ────────────────────────────────────────────────────────────────
    public required string EngineCode { get; init; }
    public required double DisplacementLitres { get; init; }
    public required int Cylinders { get; init; }
    public bool IsTurbocharged { get; init; }
    public double? PeakPowerKw { get; init; }
    public int? PeakPowerRpm { get; init; }
    public double? PeakTorqueNm { get; init; }
    public int? PeakTorqueRpm { get; init; }

    /// <summary>Warm idle speed. Used to classify idle time on the trip computer.</summary>
    public int IdleRpm { get; init; } = 750;

    /// <summary>Start of the red band on the tachometer.</summary>
    public required int RedlineRpm { get; init; }

    /// <summary>Full-scale value of the tachometer.</summary>
    public int TachometerMaxRpm { get; init; } = 8000;

    /// <summary>Full-scale value of the speedometer, km/h.</summary>
    public int SpeedometerMaxKph { get; init; } = 220;

    // ── Fuel ─────────────────────────────────────────────────────────────────
    public required double FuelTankLitres { get; init; }

    /// <summary>Stoichiometric air/fuel ratio by mass. 14.7 for petrol (E0–E10 within a percent).</summary>
    public double StoichiometricAfr { get; init; } = 14.7;

    /// <summary>Fuel density, g/L. ~745 for RON 91–95 petrol.</summary>
    public double FuelDensityGramsPerLitre { get; init; } = 745;

    /// <summary>
    /// Volumetric efficiency used when the car reports neither fuel rate (015E) nor mass air flow (0110)
    /// and fuel flow has to be estimated from manifold pressure ("speed-density"). A naturally aspirated
    /// DOHC engine with variable valve timing sits around 0.80–0.90 across the useful rev range.
    /// </summary>
    public double VolumetricEfficiency { get; init; } = 0.85;

    // ── Driveline ────────────────────────────────────────────────────────────
    public required TransmissionKind Transmission { get; init; }

    /// <summary>Rolling circumference of the driven tyre, metres. Used for the overall drive ratio.</summary>
    public required double TyreRollingCircumferenceMetres { get; init; }

    public string? TyreSize { get; init; }

    // ── Bus ──────────────────────────────────────────────────────────────────
    /// <summary>
    /// ELM327 protocol number to pin with ATSP on first connect ("6" = ISO 15765-4 CAN 11-bit 500 kbaud).
    /// Null lets the adapter search. A wrong pin is safe: Shiny.Obd verifies it and falls back to a search.
    /// </summary>
    public string? ObdProtocol { get; init; }

    // ── Thresholds ───────────────────────────────────────────────────────────
    public double CoolantWarnCelsius { get; init; } = 105;
    public double CoolantDangerCelsius { get; init; } = 112;

    /// <summary>
    /// Fuel-trim magnitude (%) beyond which the dashboard flags the mixture. ±10 % sustained long-term trim
    /// is the usual "investigate" line; ±20 % is where most ECUs set P0171/P0172.
    /// </summary>
    public double FuelTrimWarnPercent { get; init; } = 10;
    public double FuelTrimDangerPercent { get; init; } = 20;

    public double LowFuelWarnPercent { get; init; } = 15;

    /// <summary>True for the catch-all profile whose tank, engine size and redline the driver enters.</summary>
    public bool IsGeneric { get; init; }

    /// <summary>Free-form notes shown on the vehicle info screen (sources, caveats).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public enum TransmissionKind
{
    Manual,
    Automatic,
    Cvt,
    DualClutch,
    SingleSpeedEv
}
