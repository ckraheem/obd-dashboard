using System.Text.Json;
using System.Text.Json.Serialization;
using OdbDashboard.Telemetry;
using Shiny.Obd.Commands;

namespace OdbDashboard.Graphics;

/// <summary>
/// One dashboard update as sent to a second screen (another phone showing the same dashboard).
/// Carries the readings and the status, not pixels: the display draws everything itself, so it
/// looks the same and costs a kilobyte a frame. One JSON object per line.
/// </summary>
public sealed record DashboardFrame
{
    /// <summary>Protocol version; a display ignores frames of a version it does not know.</summary>
    public int Version { get; init; } = 1;

    public DateTimeOffset Time { get; init; }
    public long Cycle { get; init; }
    public string? VehicleId { get; init; }

    /// <summary>Readings by <see cref="MetricId"/> name (names survive enum reordering between versions).</summary>
    public Dictionary<string, double> Values { get; init; } = [];

    public int? FuelSystem { get; init; }

    public double TripKm { get; init; }
    public double TripFuelLitres { get; init; }
    public double TripSeconds { get; init; }
    public double TripMovingSeconds { get; init; }
    public double TripIdleSeconds { get; init; }
    public double TripMaxSpeed { get; init; }
    public double TripMaxRpm { get; init; }
    public double TripMaxCoolant { get; init; }
    public double? TripBestZeroToHundred { get; init; }

    public LinkState Link { get; init; }
    public string? AdapterName { get; init; }
    public string? ProtocolLabel { get; init; }
    public bool MilOn { get; init; }
    public int TroubleCodeCount { get; init; }
    public double? OdometerKm { get; init; }
    public bool FuelEstimated { get; init; }
    public bool GpsMode { get; init; }
    public bool GpsHasFix { get; init; }

    public string? AlertTitle { get; init; }
    public string? AlertDetail { get; init; }

    public string? MediaTitle { get; init; }
    public string? MediaArtist { get; init; }
    public string? MediaSource { get; init; }
    public bool MediaPlaying { get; init; }

    public static DashboardFrame From(DashboardState s, string? vehicleId) => new()
    {
        Time = s.Snapshot.Timestamp == DateTimeOffset.MinValue ? s.Clock : s.Snapshot.Timestamp,
        Cycle = s.Snapshot.Cycle,
        VehicleId = vehicleId,
        Values = s.Snapshot.Values.Where(v => double.IsFinite(v.Value)).ToDictionary(v => v.Key.ToString(), v => Math.Round(v.Value, 4)),
        FuelSystem = s.Snapshot.FuelSystemState is { } f ? (int)f : null,
        TripKm = s.Snapshot.Trip.DistanceKm,
        TripFuelLitres = s.Snapshot.Trip.FuelUsedLitres,
        TripSeconds = s.Snapshot.Trip.Duration.TotalSeconds,
        TripMovingSeconds = s.Snapshot.Trip.MovingTime.TotalSeconds,
        TripIdleSeconds = s.Snapshot.Trip.IdleTime.TotalSeconds,
        TripMaxSpeed = s.Snapshot.Trip.MaxSpeedKph,
        TripMaxRpm = s.Snapshot.Trip.MaxRpm,
        TripMaxCoolant = s.Snapshot.Trip.MaxCoolantCelsius,
        TripBestZeroToHundred = s.Snapshot.Trip.BestZeroToHundred?.TotalSeconds,
        Link = s.Link,
        AdapterName = s.AdapterName,
        ProtocolLabel = s.ProtocolLabel,
        MilOn = s.MilOn,
        TroubleCodeCount = s.TroubleCodeCount,
        OdometerKm = s.OdometerKm,
        FuelEstimated = s.FuelEstimated,
        GpsMode = s.GpsMode,
        GpsHasFix = s.GpsHasFix,
        AlertTitle = s.Alert?.Title,
        AlertDetail = s.Alert?.Detail,
        MediaTitle = s.NowPlaying?.Title,
        MediaArtist = s.NowPlaying?.Artist,
        MediaSource = s.NowPlaying?.Source,
        MediaPlaying = s.NowPlaying?.IsPlaying ?? false
    };

    /// <summary>The snapshot this frame describes (unknown metric names are skipped).</summary>
    public TelemetrySnapshot ToSnapshot()
    {
        var values = new Dictionary<MetricId, double>();
        foreach (var (name, value) in Values)
            if (Enum.TryParse<MetricId>(name, out var id) && double.IsFinite(value))
                values[id] = value;
        var trip = new TripSummary
        {
            DistanceKm = TripKm,
            FuelUsedLitres = TripFuelLitres,
            Duration = TimeSpan.FromSeconds(TripSeconds),
            MovingTime = TimeSpan.FromSeconds(TripMovingSeconds),
            IdleTime = TimeSpan.FromSeconds(TripIdleSeconds),
            MaxSpeedKph = TripMaxSpeed,
            MaxRpm = TripMaxRpm,
            MaxCoolantCelsius = TripMaxCoolant,
            BestZeroToHundred = TripBestZeroToHundred is { } b ? TimeSpan.FromSeconds(b) : null
        };
        return new TelemetrySnapshot(Time, Cycle, values, trip, FuelSystem is { } f ? (FuelSystemState)f : null);
    }

    /// <summary>The dashboard state to draw on the display, with its own catalog and history.</summary>
    public DashboardState ToState(MetricCatalog catalog, MetricHistory? history, TelemetrySnapshot snapshot) => new()
    {
        Catalog = catalog,
        Snapshot = snapshot,
        History = history,
        Link = Link,
        AdapterName = AdapterName,
        ProtocolLabel = ProtocolLabel,
        MilOn = MilOn,
        TroubleCodeCount = TroubleCodeCount,
        OdometerKm = OdometerKm,
        FuelEstimated = FuelEstimated,
        GpsMode = GpsMode,
        GpsHasFix = GpsHasFix,
        Alert = AlertTitle is { } t ? new DashboardAlert(t, AlertDetail ?? "") : null,
        NowPlaying = MediaTitle is { } m ? new NowPlayingInfo(m, MediaArtist, MediaSource, MediaPlaying) : null,
        Clock = DateTimeOffset.Now
    };

    public string ToJson() => JsonSerializer.Serialize(this, DashboardFrameJson.Default.DashboardFrame);

    /// <summary>Null for a line that is not a frame of a known version.</summary>
    public static DashboardFrame? FromJson(string line)
    {
        try
        {
            var frame = JsonSerializer.Deserialize(line, DashboardFrameJson.Default.DashboardFrame);
            return frame is { Version: 1 } ? frame : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DashboardFrame))]
internal sealed partial class DashboardFrameJson : JsonSerializerContext;
