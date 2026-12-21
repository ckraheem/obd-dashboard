namespace OdbDashboard.Telemetry;

public sealed record TripSummary
{
    public static TripSummary Empty { get; } = new();

    public TimeSpan Duration { get; init; }
    public TimeSpan MovingTime { get; init; }
    public TimeSpan IdleTime { get; init; }
    public double DistanceKm { get; init; }
    public double FuelUsedLitres { get; init; }
    public double MaxSpeedKph { get; init; }
    public double MaxRpm { get; init; }
    public double MaxCoolantCelsius { get; init; }

    /// <summary>Best standing-start 0–100 km/h time this trip.</summary>
    public TimeSpan? BestZeroToHundred { get; init; }

    /// <summary>Null until enough distance has been covered for the figure to mean anything.</summary>
    public double? AverageConsumption => DistanceKm >= 0.5 && FuelUsedLitres > 0 ? FuelUsedLitres / DistanceKm * 100 : null;

    public double? AverageEconomy => AverageConsumption is { } c && c > 0 ? 100 / c : null;

    public double? AverageSpeedKph => MovingTime.TotalHours > 0.001 ? DistanceKm / MovingTime.TotalHours : null;

    /// <summary>Share of engine-on time spent stationary.</summary>
    public double? IdleShare => Duration.TotalSeconds > 30 ? IdleTime.TotalSeconds / Duration.TotalSeconds : null;
}

/// <summary>
/// Integrates speed and fuel flow over time. Feed it every snapshot; it ignores gaps longer than
/// <see cref="MaxGap"/> (adapter dropped, phone slept) instead of integrating across them.
/// </summary>
public sealed class TripComputer
{
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(5);

    DateTimeOffset? lastSample;
    DateTimeOffset? launchStartedAt;
    bool armedForLaunch;

    public TripSummary Summary { get; private set; } = TripSummary.Empty;

    public void Reset()
    {
        Summary = TripSummary.Empty;
        lastSample = null;
        launchStartedAt = null;
        armedForLaunch = false;
    }

    public TripSummary Update(DateTimeOffset now, IReadOnlyDictionary<MetricId, double> values)
    {
        var speed = values.TryGetValue(MetricId.VehicleSpeed, out var s) ? s : (double?)null;
        var rpm = values.TryGetValue(MetricId.EngineRpm, out var r) ? r : (double?)null;
        var flow = values.TryGetValue(MetricId.FuelFlow, out var f) ? f : (double?)null;
        var coolant = values.TryGetValue(MetricId.CoolantTemperature, out var c) ? c : (double?)null;

        var dt = lastSample is { } last ? now - last : TimeSpan.Zero;
        lastSample = now;
        if (dt <= TimeSpan.Zero || dt > MaxGap)
            dt = TimeSpan.Zero;

        var hours = dt.TotalHours;
        var trip = Summary;
        var engineOn = rpm > 300;

        trip = trip with
        {
            Duration = engineOn ? trip.Duration + dt : trip.Duration,
            MovingTime = speed > 1 ? trip.MovingTime + dt : trip.MovingTime,
            IdleTime = engineOn && speed is < 1 ? trip.IdleTime + dt : trip.IdleTime,
            DistanceKm = trip.DistanceKm + (speed ?? 0) * hours,
            FuelUsedLitres = trip.FuelUsedLitres + (flow ?? 0) * hours,
            MaxSpeedKph = Math.Max(trip.MaxSpeedKph, speed ?? 0),
            MaxRpm = Math.Max(trip.MaxRpm, rpm ?? 0),
            MaxCoolantCelsius = Math.Max(trip.MaxCoolantCelsius, coolant ?? 0)
        };

        trip = TrackLaunch(now, speed, trip);
        Summary = trip;
        return trip;
    }

    TripSummary TrackLaunch(DateTimeOffset now, double? speed, TripSummary trip)
    {
        if (speed is not { } v)
            return trip;

        if (v < 1)
        {
            armedForLaunch = true;
            launchStartedAt = null;
            return trip;
        }

        if (armedForLaunch && launchStartedAt is null)
            launchStartedAt = now;

        if (launchStartedAt is { } start && v >= 100)
        {
            var elapsed = now - start;
            armedForLaunch = false;
            launchStartedAt = null;
            if (trip.BestZeroToHundred is null || elapsed < trip.BestZeroToHundred)
                trip = trip with { BestZeroToHundred = elapsed };
        }
        return trip;
    }
}
