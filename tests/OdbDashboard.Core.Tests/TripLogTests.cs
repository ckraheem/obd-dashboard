using OdbDashboard.Telemetry;

namespace OdbDashboard.Core.Tests;

public class TripLogTests : IDisposable
{
    readonly string path = Path.Combine(Path.GetTempPath(), $"trips-{Guid.NewGuid():N}.json");
    static readonly DateTimeOffset T0 = new(2026, 11, 5, 8, 0, 0, TimeSpan.FromHours(4));

    public void Dispose()
    {
        if (File.Exists(path)) File.Delete(path);
    }

    static TripRecord Trip(double km, double litres, int minutes = 20) => new()
    {
        Started = T0,
        Ended = T0.AddMinutes(minutes),
        DistanceKm = km,
        FuelUsedLitres = litres,
        DrivingTime = TimeSpan.FromMinutes(minutes),
        MovingTime = TimeSpan.FromMinutes(minutes - 2)
    };

    [Fact]
    public void Odometer_AddsMeasuredDistanceToTheEnteredReading()
    {
        var log = new TripLog(path);
        Assert.Null(log.EstimatedOdometerKm());

        log.SetOdometer(12_345, T0);
        log.Add(Trip(18.4, 1.1));
        log.Add(Trip(6.6, 0.5));

        Assert.Equal(12_370.0, log.EstimatedOdometerKm()!.Value, 1);
        Assert.Equal(12_372.5, log.EstimatedOdometerKm(currentTripKm: 2.5)!.Value, 1);
    }

    [Fact]
    public void ShortTrips_AreNotKept()
    {
        var log = new TripLog(path);
        Assert.False(log.Add(Trip(0.05, 0.01)));
        Assert.Empty(log.Trips);
    }

    [Fact]
    public void Economy_AndTotals()
    {
        var log = new TripLog(path);
        log.Add(Trip(30, 2));      // 15 km/L
        log.Add(Trip(10, 1));      // 10 km/L

        Assert.Equal(15, log.Trips.Single(t => t.DistanceKm == 30).Economy!.Value, 3);
        var totals = log.Totals();
        Assert.Equal(2, totals.Trips);
        Assert.Equal(40, totals.DistanceKm, 3);
        Assert.Equal(40.0 / 3, totals.Economy!.Value, 3);
    }

    [Fact]
    public void SurvivesRestart()
    {
        var log = new TripLog(path);
        log.SetOdometer(5000, T0);
        log.Add(Trip(12, 0.8));

        var reopened = new TripLog(path);
        Assert.Single(reopened.Trips);
        Assert.Equal(5012, reopened.EstimatedOdometerKm()!.Value, 1);
    }

    [Fact]
    public void CorruptFile_StartsFresh()
    {
        File.WriteAllText(path, "{ not json");
        var log = new TripLog(path);
        Assert.Empty(log.Trips);
        Assert.True(File.Exists(path + ".bad"));
        File.Delete(path + ".bad");
    }

    [Fact]
    public void Range_UsesRecentDriving_NotTheFirstMinutesOfATrip()
    {
        var log = new TripLog();
        Assert.Null(log.RecentConsumption(2, 0.1));   // not enough history yet
        var t0 = DateTimeOffset.Now.AddDays(-3);
        // Older, economical highway trip; then recent town driving at 12.5 L/100 km.
        log.Add(new TripRecord { Started = t0, Ended = t0.AddHours(3), DistanceKm = 300, FuelUsedLitres = 15 });
        log.Add(new TripRecord { Started = t0.AddDays(1), Ended = t0.AddDays(1).AddHours(1), DistanceKm = 40, FuelUsedLitres = 5 });
        log.Add(new TripRecord { Started = t0.AddDays(2), Ended = t0.AddDays(2).AddHours(1), DistanceKm = 40, FuelUsedLitres = 5 });
        // A 400 km window: the two recent trips plus the highway one.
        Assert.Equal(25.0 / 380 * 100, log.RecentConsumption()!.Value, 2);
        // A short window takes the recent driving only.
        Assert.Equal(12.5, log.RecentConsumption(windowKm: 60)!.Value, 2);
    }
}
