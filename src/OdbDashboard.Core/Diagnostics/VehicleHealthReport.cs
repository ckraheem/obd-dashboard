using Shiny.Obd.Commands;

namespace OdbDashboard.Diagnostics;

public sealed record TroubleCode(string Code, DtcKind Kind, string? Description)
{
    public string System => Code.Length > 0 ? Code[0] switch
    {
        'P' => "Powertrain",
        'C' => "Chassis",
        'B' => "Body",
        'U' => "Network",
        _ => "Unknown"
    } : "Unknown";

    /// <summary>P0xxx/P2xxx/P34xx are SAE-defined; P1xxx/P30xx-P33xx are manufacturer (Honda) specific.</summary>
    public bool IsManufacturerSpecific => Code.Length == 5 && (Code[1] == '1' || (Code[1] == '3' && Code[2] is '0' or '1' or '2' or '3'));
}

public enum DtcKind
{
    /// <summary>Mode 03 — confirmed; turns the check-engine lamp on.</summary>
    Stored,
    /// <summary>Mode 07 — seen once this or last drive cycle; not yet confirmed.</summary>
    Pending,
    /// <summary>Mode 0A — cannot be cleared by a scan tool; the ECU clears it after the fault is proven fixed.</summary>
    Permanent
}

public sealed record FreezeFrameSnapshot(
    string CausalCode,
    int? Rpm,
    int? SpeedKph,
    int? CoolantCelsius,
    double? EngineLoadPercent,
    double? ShortTermTrimPercent,
    double? LongTermTrimPercent,
    int? ManifoldPressureKpa);

/// <summary>Everything the diagnostics screen shows, read in one pass.</summary>
public sealed record VehicleHealthReport
{
    public DateTimeOffset ReadAt { get; init; }
    public string? Vin { get; init; }
    public IReadOnlyList<string> CalibrationIds { get; init; } = [];
    public IReadOnlyList<string> CalibrationVerificationNumbers { get; init; } = [];
    public string? EcuName { get; init; }
    public string? ObdStandard { get; init; }
    public string? FuelType { get; init; }
    public MonitorStatus? Monitors { get; init; }
    public IReadOnlyList<TroubleCode> TroubleCodes { get; init; } = [];
    public FreezeFrameSnapshot? FreezeFrame { get; init; }
    public TimeSpan? TimeSinceCodesCleared { get; init; }
    public int? DistanceSinceCodesClearedKm { get; init; }
    public int? WarmUpsSinceCodesCleared { get; init; }
    public int? DistanceWithMilOnKm { get; init; }

    /// <summary>Anything that could not be read, for an honest "partial report" banner.</summary>
    public IReadOnlyList<string> Unavailable { get; init; } = [];

    public bool MilOn => Monitors?.MilOn ?? false;

    /// <summary>
    /// Readiness is commonly incomplete for a few drive cycles after codes are cleared or the battery is
    /// disconnected; this flags that case so the UI does not call a healthy car faulty.
    /// </summary>
    public bool RecentlyCleared =>
        (WarmUpsSinceCodesCleared is < 5) ||
        (DistanceSinceCodesClearedKm is < 100) ||
        (TimeSinceCodesCleared is { } t && t < TimeSpan.FromHours(2));
}
