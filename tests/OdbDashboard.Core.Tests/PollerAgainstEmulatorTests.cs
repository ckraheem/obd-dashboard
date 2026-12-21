using OdbDashboard.Simulation;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd.Emulator;

namespace OdbDashboard.Core.Tests;

/// <summary>
/// Runs the real Shiny.Obd client stack (ObdConnection + WifiObdTransport + ELM parser) against the
/// in-process emulator playing a 2025 Honda City GCC.
/// </summary>
public class PollerAgainstEmulatorTests : IAsyncLifetime
{
    DemoAdapter adapter = null!;

    public async Task InitializeAsync() => adapter = await DemoAdapter.Start();

    public async Task DisposeAsync() => await adapter.DisposeAsync();

    TelemetryPoller NewPoller(Shiny.Obd.ObdConnection connection) =>
        new(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });

    [Fact]
    public async Task Discover_ReadsSupportedPids_AndSkipsWhatTheCityDoesNotAnswer()
    {
        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var poller = NewPoller(connection);

        var caps = await poller.Discover();

        Assert.True(caps.Supports(0x0C));
        Assert.True(caps.Supports(0x0D));
        Assert.True(caps.Supports(0x0B));
        Assert.False(caps.Supports(0x5E));   // fuel rate — not on the City
        Assert.Null(caps.ReferenceTorqueNm);
        Assert.Equal("6", caps.NegotiatedProtocol);

        Assert.Contains(MetricId.EngineRpm, poller.ActiveMetrics);
        Assert.DoesNotContain(MetricId.ReportedFuelRate, poller.ActiveMetrics);
        Assert.DoesNotContain(MetricId.Odometer, poller.ActiveMetrics);
    }

    [Fact]
    public async Task Discover_FindsWidebandUpstreamAndNarrowbandDownstream()
    {
        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var caps = await NewPoller(connection).Discover();

        Assert.NotNull(caps.OxygenSensorLayout);
        Assert.Equal(1, caps.UpstreamSensorIndex);
        Assert.Equal(2, caps.DownstreamSensorIndex);
        Assert.NotNull(caps.UpstreamLambdaPid);
    }

    [Fact]
    public async Task PollOnce_ReturnsTheValuesTheCarIsSending()
    {
        adapter.State.Find(0x01, 0x0C)!.Number = 2500;
        adapter.State.Find(0x01, 0x0D)!.Number = 80;
        adapter.State.Find(0x01, 0x05)!.Number = 92;
        adapter.State.Find(0x01, 0x0B)!.Number = 45;
        adapter.State.Find(0x01, 0x0F)!.Number = 38;

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var poller = NewPoller(connection);

        var snapshot = await poller.PollOnce();

        Assert.Equal(2500, snapshot[MetricId.EngineRpm]);
        Assert.Equal(80, snapshot[MetricId.VehicleSpeed]);
        Assert.Equal(92, snapshot[MetricId.CoolantTemperature]);
        Assert.Equal(45, snapshot[MetricId.IntakeManifoldPressure]);

        // No 5E on this car: fuel flow must still be there, derived from MAF.
        var flow = snapshot[MetricId.FuelFlow];
        Assert.NotNull(flow);
        Assert.InRange(flow!.Value, 1.0, 8.0);
        Assert.NotNull(snapshot[MetricId.InstantConsumption]);
        Assert.NotNull(snapshot[MetricId.DriveRatio]);

        // Unsupported stays unknown — never zero.
        Assert.Null(snapshot[MetricId.Odometer]);
        Assert.Null(snapshot[MetricId.EngineOilTemperature]);
        Assert.Null(snapshot[MetricId.EnginePowerKw]);
    }

    [Fact]
    public async Task Drive_TripComputerAccumulatesDistanceAndFuel()
    {
        adapter.Drive(DemoScenarios.GccCommute);

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var poller = NewPoller(connection);
        await poller.Discover();

        TelemetrySnapshot last = TelemetrySnapshot.Empty;
        var until = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < until)
        {
            last = await poller.PollOnce();
            await Task.Delay(100);
        }

        Assert.True(last.Trip.Duration > TimeSpan.FromSeconds(2), $"duration {last.Trip.Duration}");
        Assert.True(last.Trip.DistanceKm > 0, "distance should accumulate while driving");
        Assert.True(last.Trip.FuelUsedLitres > 0, "fuel should accumulate while driving");
        Assert.True(poller.History.Get(MetricId.EngineRpm).Count > 5);
    }

    [Fact]
    public async Task Poller_DeclaresConnectionLost_WhenTheAdapterGoesAway()
    {
        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx,
            new PollerOptions { MinimumCycle = TimeSpan.Zero, MaxDeadCycles = 2 });
        await poller.Discover();
        await poller.PollOnce();

        await adapter.DisposeAsync();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await Assert.ThrowsAnyAsync<Exception>(() => poller.Run(cts.Token));
        Assert.False(cts.IsCancellationRequested, "Run should fail on its own, not wait for the test timeout");

        adapter = await DemoAdapter.Start();   // for DisposeAsync
    }
}
