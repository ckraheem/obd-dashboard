using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;

namespace OdbDashboard.Core.Tests;

public class TripAndCatalogTests
{
    static readonly DateTimeOffset T0 = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    static Dictionary<MetricId, double> Values(double speed, double rpm = 2000, double flow = 5) => new()
    {
        [MetricId.VehicleSpeed] = speed,
        [MetricId.EngineRpm] = rpm,
        [MetricId.FuelFlow] = flow
    };

    [Fact]
    public void Trip_IntegratesDistanceAndFuel()
    {
        var trip = new TripComputer();
        for (var i = 0; i <= 36; i++)   // 36 s at 100 km/h and 6 L/h
            trip.Update(T0.AddSeconds(i), Values(100, flow: 6));

        Assert.Equal(1.0, trip.Summary.DistanceKm, 3);
        Assert.Equal(0.06, trip.Summary.FuelUsedLitres, 4);
        Assert.Equal(6.0, trip.Summary.AverageConsumption!.Value, 2);
    }

    [Fact]
    public void Trip_DoesNotIntegrateAcrossGaps()
    {
        var trip = new TripComputer();
        trip.Update(T0, Values(100));
        trip.Update(T0.AddMinutes(10), Values(100));   // phone slept — not 16 km

        Assert.Equal(0, trip.Summary.DistanceKm);
    }

    [Fact]
    public void Trip_TimesStandingStartToHundred()
    {
        var trip = new TripComputer();
        trip.Update(T0, Values(0));
        var speeds = new[] { 5, 20, 35, 50, 62, 74, 84, 92, 98, 101 };
        for (var i = 0; i < speeds.Length; i++)
            trip.Update(T0.AddSeconds(1 + i), Values(speeds[i]));

        Assert.Equal(TimeSpan.FromSeconds(9), trip.Summary.BestZeroToHundred);
    }

    [Fact]
    public void Trip_RollingStartIsNotALaunch()
    {
        var trip = new TripComputer();
        trip.Update(T0, Values(40));
        trip.Update(T0.AddSeconds(4), Values(101));
        Assert.Null(trip.Summary.BestZeroToHundred);
    }

    [Fact]
    public void Trip_CountsIdle()
    {
        var trip = new TripComputer();
        for (var i = 0; i <= 4; i++)
            trip.Update(T0.AddSeconds(i), Values(0, rpm: 750, flow: 0.6));
        Assert.Equal(TimeSpan.FromSeconds(4), trip.Summary.IdleTime);
        Assert.Equal(TimeSpan.Zero, trip.Summary.MovingTime);
    }

    [Fact]
    public void Catalog_ScalesToTheCity()
    {
        var catalog = new MetricCatalog(VehicleProfileCatalog.HondaCity2025GccLx);

        Assert.Equal(8000, catalog[MetricId.EngineRpm].Maximum);
        Assert.Equal(MetricLevel.Danger, catalog[MetricId.EngineRpm].Evaluate(6600));
        Assert.Equal(MetricLevel.Warning, catalog[MetricId.EngineRpm].Evaluate(6100));
        Assert.Equal(MetricLevel.Normal, catalog[MetricId.CoolantTemperature].Evaluate(92));
        Assert.Equal(MetricLevel.Danger, catalog[MetricId.CoolantTemperature].Evaluate(115));
        Assert.Equal(MetricLevel.Warning, catalog[MetricId.LongTermFuelTrimBank1].Evaluate(-12));
        Assert.Equal(MetricLevel.Unknown, catalog[MetricId.FuelLevel].Evaluate(null));
        Assert.Equal("—", catalog[MetricId.FuelLevel].Format(null));
    }

    [Fact]
    public void EveryMetricHasADefinition()
    {
        var catalog = new MetricCatalog(VehicleProfileCatalog.HondaCity2025GccLx);
        foreach (var id in Enum.GetValues<MetricId>())
            Assert.Equal(id, catalog[id].Id);
    }

    [Fact]
    public void History_KeepsTheNewestInOrder()
    {
        var history = new MetricHistory(capacity: 3);
        for (var i = 1; i <= 5; i++)
            history.Record(new TelemetrySnapshot(T0, i, new Dictionary<MetricId, double> { [MetricId.EngineRpm] = i }, TripSummary.Empty, null));

        Assert.Equal([3.0, 4.0, 5.0], history.Get(MetricId.EngineRpm));
    }

    [Fact]
    public void History_ReturnsTimestampedSamplesInsideTheWindow()
    {
        var history = new MetricHistory();
        for (var i = 0; i < 10; i++)
            history.Record(new TelemetrySnapshot(T0.AddSeconds(i * 10), i, new Dictionary<MetricId, double> { [MetricId.VehicleSpeed] = i }, TripSummary.Empty, null));

        var lastMinute = history.GetSamples(MetricId.VehicleSpeed, since: T0.AddSeconds(90 - 60));

        Assert.Equal(7, lastMinute.Count);                 // t = 30 … 90 s
        Assert.Equal(T0.AddSeconds(30), lastMinute[0].Time);
        Assert.Equal(9, lastMinute[^1].Value);
        Assert.Empty(history.GetSamples(MetricId.EngineRpm));
    }
}

public class ThresholdAlertTests
{
    [Fact]
    public void AlertsOnce_StaysActiveNearTheLine_RepeatsOnlyAfterAWhile()
    {
        var alert = new ThresholdAlert { Limit = 105 };
        var t = DateTimeOffset.Now;
        Assert.False(alert.Update(100, t));
        Assert.True(alert.Update(105, t = t.AddSeconds(1)));     // reaches the limit: tell the driver
        Assert.False(alert.Update(106, t = t.AddSeconds(1)));    // still hot: no repeat yet
        Assert.False(alert.Update(104, t = t.AddSeconds(1)));    // hovering on the line
        Assert.True(alert.Active);
        Assert.True(alert.Update(107, t = t.AddMinutes(4)));     // still hot minutes later: remind
        Assert.Equal(107, alert.Peak);
        Assert.False(alert.Update(101, t = t.AddSeconds(1)));    // cooled down
        Assert.False(alert.Active);
        Assert.True(alert.Update(105, t.AddSeconds(1)));         // a new episode alerts straight away
    }

    [Fact]
    public void Disabled_NeverAlerts()
    {
        var alert = new ThresholdAlert { Limit = 100, Enabled = false };
        Assert.False(alert.Update(120, DateTimeOffset.Now));
        Assert.False(alert.Active);
    }
}
