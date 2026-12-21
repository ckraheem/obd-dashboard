using System.Text.Json;
using System.Text.Json.Serialization;

namespace OdbDashboard.Telemetry;

/// <summary>One finished drive.</summary>
public sealed record TripRecord
{
    public required DateTimeOffset Started { get; init; }
    public required DateTimeOffset Ended { get; init; }
    public double DistanceKm { get; init; }
    public double FuelUsedLitres { get; init; }
    public TimeSpan DrivingTime { get; init; }
    public TimeSpan MovingTime { get; init; }
    public TimeSpan IdleTime { get; init; }
    public double MaxSpeedKph { get; init; }
    public double MaxRpm { get; init; }
    public double? BestZeroToHundredSeconds { get; init; }

    [JsonIgnore]
    public double? Economy => DistanceKm >= 0.5 && FuelUsedLitres > 0.01 ? DistanceKm / FuelUsedLitres : null;

    [JsonIgnore]
    public double? Consumption => Economy is { } e && e > 0 ? 100 / e : null;

    [JsonIgnore]
    public double? AverageSpeedKph => MovingTime.TotalHours > 0.001 ? DistanceKm / MovingTime.TotalHours : null;

    public static TripRecord From(TripSummary s, DateTimeOffset started, DateTimeOffset ended) => new()
    {
        Started = started,
        Ended = ended,
        DistanceKm = s.DistanceKm,
        FuelUsedLitres = s.FuelUsedLitres,
        DrivingTime = s.Duration,
        MovingTime = s.MovingTime,
        IdleTime = s.IdleTime,
        MaxSpeedKph = s.MaxSpeedKph,
        MaxRpm = s.MaxRpm,
        BestZeroToHundredSeconds = s.BestZeroToHundred?.TotalSeconds
    };
}

public sealed record TripTotals(int Trips, double DistanceKm, double FuelUsedLitres, TimeSpan DrivingTime)
{
    public double? Economy => DistanceKm >= 0.5 && FuelUsedLitres > 0.01 ? DistanceKm / FuelUsedLitres : null;
}

/// <summary>
/// Saved trips plus an odometer. Most cars (the City included) do not report the odometer over standard
/// OBD-II, so the driver enters the cluster reading once and every kilometre measured afterwards is
/// added to it. If the car does report PID A6, that value wins.
/// </summary>
public sealed class TripLog
{
    /// <summary>Trips shorter than this are not kept (moving the car in the driveway, a failed start).</summary>
    public const double MinimumTripKm = 0.2;

    readonly string? path;
    readonly Lock gate = new();
    State state = new();

    public TripLog(string? path = null)
    {
        this.path = path;
        Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<TripRecord> Trips
    {
        get { lock (gate) return state.Trips.OrderByDescending(t => t.Started).ToArray(); }
    }

    /// <summary>
    /// Average consumption (L/100 km) over the most recent driving — the last <paramref name="windowKm"/>
    /// of saved trips plus the trip in progress — for the range estimate, the way a car's own range
    /// uses recent driving rather than the first minutes of a trip. Null until there is at least
    /// <paramref name="minimumKm"/> of history.
    /// </summary>
    public double? RecentConsumption(double currentKm = 0, double currentLitres = 0, double windowKm = 400, double minimumKm = 30)
    {
        double km = Math.Max(0, currentKm), litres = Math.Max(0, currentLitres);
        lock (gate)
        {
            foreach (var t in state.Trips.OrderByDescending(t => t.Started))
            {
                if (km >= windowKm)
                    break;
                if (t.DistanceKm <= 0 || t.FuelUsedLitres <= 0)
                    continue;
                km += t.DistanceKm;
                litres += t.FuelUsedLitres;
            }
        }
        if (km < minimumKm || litres <= 0)
            return null;
        var l100 = litres / km * 100;
        return l100 is > 2 and < 40 ? l100 : null;
    }

    /// <summary>Cluster reading the driver entered, and when.</summary>
    public double? OdometerBaseKm { get { lock (gate) return state.OdometerBaseKm; } }
    public DateTimeOffset? OdometerSetAt { get { lock (gate) return state.OdometerSetAt; } }

    /// <summary>Kilometres measured by the app since the odometer was set.</summary>
    public double DrivenSinceOdometerSetKm { get { lock (gate) return state.DrivenSinceOdometerSetKm; } }

    /// <summary>Estimated odometer: entered value + measured distance (+ the trip in progress).</summary>
    public double? EstimatedOdometerKm(double currentTripKm = 0)
    {
        lock (gate)
            return state.OdometerBaseKm is { } b ? b + state.DrivenSinceOdometerSetKm + currentTripKm : null;
    }

    /// <summary>Fuel in the tank at the last recorded fill-up, and when (for cars that do not report fuel level).</summary>
    public double? FuelAtFillLitres { get { lock (gate) return state.FuelAtFillLitres; } }
    public DateTimeOffset? FilledAt { get { lock (gate) return state.FilledAt; } }

    /// <summary>Estimated fuel left: the fill-up amount minus fuel measured since (+ the trip in progress).</summary>
    public double? EstimatedFuelLitres(double currentTripFuelLitres = 0)
    {
        lock (gate)
            return state.FuelAtFillLitres is { } f ? Math.Max(0, f - state.FuelUsedSinceFillLitres - currentTripFuelLitres) : null;
    }

    /// <summary>Records a fill-up: the tank now holds <paramref name="litres"/> (the full tank for "filled up").</summary>
    public void SetFuel(double litres, DateTimeOffset now)
    {
        if (litres < 0 || double.IsNaN(litres))
            throw new ArgumentOutOfRangeException(nameof(litres));
        lock (gate)
        {
            state.FuelAtFillLitres = litres;
            state.FilledAt = now;
            state.FuelUsedSinceFillLitres = 0;
        }
        Save();
    }

    public void SetOdometer(double km, DateTimeOffset now)
    {
        if (km < 0 || double.IsNaN(km))
            throw new ArgumentOutOfRangeException(nameof(km));
        lock (gate)
        {
            state.OdometerBaseKm = km;
            state.OdometerSetAt = now;
            state.DrivenSinceOdometerSetKm = 0;
        }
        Save();
    }

    /// <summary>Stores a finished trip (if long enough) and advances the odometer. Returns whether it was kept.</summary>
    public bool Add(TripRecord trip)
    {
        if (trip.DistanceKm < MinimumTripKm)
            return false;
        lock (gate)
        {
            state.Trips.Add(trip);
            if (state.Trips.Count > 1000)
                state.Trips.RemoveAt(0);
            if (state.OdometerBaseKm is not null)
                state.DrivenSinceOdometerSetKm += trip.DistanceKm;
            if (state.FuelAtFillLitres is not null)
                state.FuelUsedSinceFillLitres += trip.FuelUsedLitres;
        }
        Save();
        return true;
    }

    public void Delete(TripRecord trip)
    {
        lock (gate)
            state.Trips.Remove(trip);
        Save();
    }

    public TripTotals Totals(DateTimeOffset? since = null)
    {
        lock (gate)
        {
            var trips = state.Trips.Where(t => since is null || t.Started >= since).ToArray();
            return new TripTotals(trips.Length, trips.Sum(t => t.DistanceKm), trips.Sum(t => t.FuelUsedLitres),
                TimeSpan.FromTicks(trips.Sum(t => t.DrivingTime.Ticks)));
        }
    }

    void Load()
    {
        if (path is null || !File.Exists(path))
            return;
        try
        {
            state = JsonSerializer.Deserialize(File.ReadAllText(path), TripLogJson.Default.State) ?? new State();
        }
        catch (Exception)
        {
            // An unreadable file must never stop the app; keep it aside for inspection.
            try { File.Move(path, path + ".bad", overwrite: true); } catch { }
            state = new State();
        }
    }

    void Save()
    {
        if (path is not null)
        {
            try
            {
                string json;
                lock (gate)
                    json = JsonSerializer.Serialize(state, TripLogJson.Default.State);
                var temp = path + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // Losing a trip is better than losing the app; the trip stays in memory for this run.
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class State
    {
        public List<TripRecord> Trips { get; set; } = [];
        public double? OdometerBaseKm { get; set; }
        public DateTimeOffset? OdometerSetAt { get; set; }
        public double DrivenSinceOdometerSetKm { get; set; }
        public double? FuelAtFillLitres { get; set; }
        public DateTimeOffset? FilledAt { get; set; }
        public double FuelUsedSinceFillLitres { get; set; }
    }
}

[JsonSerializable(typeof(TripLog.State))]
[JsonSourceGenerationOptions(WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
internal partial class TripLogJson : JsonSerializerContext;
