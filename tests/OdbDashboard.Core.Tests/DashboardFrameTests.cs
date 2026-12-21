using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;

namespace OdbDashboard.Core.Tests;

/// <summary>A second screen gets the same dashboard: one frame survives the trip as JSON.</summary>
public class DashboardFrameTests
{
    [Fact]
    public void Frame_RoundTripsTheDashboard()
    {
        var catalog = new MetricCatalog(VehicleProfileCatalog.HondaCity2025GccLx);
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.VehicleSpeed] = 87, [MetricId.EngineRpm] = 2150.5, [MetricId.CoolantTemperature] = 91,
            [MetricId.VtecEngaged] = 1, [MetricId.Odometer] = 52_549
        };
        var trip = new TripSummary { DistanceKm = 12.3, FuelUsedLitres = 0.9, Duration = TimeSpan.FromMinutes(17), BestZeroToHundred = TimeSpan.FromSeconds(11.2) };
        var state = new DashboardState
        {
            Catalog = catalog,
            Snapshot = new TelemetrySnapshot(DateTimeOffset.Now, 42, values, trip, null),
            Link = LinkState.Live,
            AdapterName = "Android-Vlink",
            TroubleCodeCount = 1,
            OdometerKm = 52_549,
            Alert = new DashboardAlert("ENGINE HOT · 108°C", "Coolant 108 °C"),
            NowPlaying = new NowPlayingInfo("Blinding Lights", "The Weeknd", "Spotify", true)
        };

        var line = DashboardFrame.From(state, "honda-city").ToJson();
        Assert.DoesNotContain('\n', line);   // one frame per line
        var frame = DashboardFrame.FromJson(line)!;
        var snapshot = frame.ToSnapshot();
        var copy = frame.ToState(catalog, null, snapshot);

        Assert.Equal(87, copy[MetricId.VehicleSpeed]);
        Assert.Equal(2150.5, copy[MetricId.EngineRpm]);
        Assert.Equal(1, copy[MetricId.VtecEngaged]);
        Assert.Equal(12.3, copy.Snapshot.Trip.DistanceKm);
        Assert.Equal(11.2, copy.Snapshot.Trip.BestZeroToHundred!.Value.TotalSeconds, 3);
        Assert.Equal(LinkState.Live, copy.Link);
        Assert.Equal(1, copy.TroubleCodeCount);
        Assert.Equal("ENGINE HOT · 108°C", copy.Alert!.Title);
        Assert.Equal("Blinding Lights", copy.NowPlaying!.Title);
        Assert.Equal("honda-city", frame.VehicleId);
        Assert.True(line.Length < 2500, $"frame is {line.Length} bytes");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"Version\":99}")]
    public void AnythingElse_IsIgnored(string line) => Assert.Null(DashboardFrame.FromJson(line));
}
