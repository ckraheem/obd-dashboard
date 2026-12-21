using OdbDashboard.Diagnostics;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd;

namespace OdbDashboard.Core.Tests;

/// <summary>
/// The supported-PID masks exactly as the 2025 City GCC LX reported them on the road (build 27 log):
/// no 05 / 0F / 10 / 2F — coolant, intake air and MAF come only through the multi-sensor PIDs 67 / 68 / 66.
/// </summary>
public class CityRealCarTests
{
    sealed class City : IObdTransport
    {
        bool headers;
        public string? Header { get; private set; }
        public List<string> Sent { get; } = [];
        public bool IsConnected => true;
        public Task Connect(CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<string> Send(string command, CancellationToken ct = default)
        {
            var c = command.Trim().Replace(" ", "").ToUpperInvariant();
            Sent.Add(c);
            if (c == "ATH1") { headers = true; return Task.FromResult("OK"); }
            if (c == "ATH0") { headers = false; return Task.FromResult("OK"); }
            if (c.StartsWith("ATSH")) { Header = c[4..]; return Task.FromResult("OK"); }
            if (headers && c == "010C")
                return Task.FromResult("18 DA F1 18 04 41 0C 0D 54\r18 DA F1 10 04 41 0C 0D 1C\r18 DA F1 17 04 41 0C 0D 28");
            if (Header == "DA10F1" && c == "010C")
                return Task.FromResult("41 0C 0D 1C");
            string reply = c switch
            {
                "ATI" => "ELM327 v2.3",
                "ATDPN" => "A7",
                _ when c.StartsWith("AT") => "OK",
                "0100" => "41 00 B6 3C A8 13",
                "0120" => "41 20 90 1D A0 01",
                "0140" => "41 40 F2 C0 8C 01",
                "0160" => "41 60 07 10 00 01",
                "0180" => "41 80 00 00 00 02",
                "0167" => "41 67 01 7B 00",                 // coolant sensor 1 fitted: 0x7B − 40 = 83 °C
                "0168" => "41 68 01 46 00 00 00 00 00",     // intake air bank 1 sensor 1: 0x46 − 40 = 30 °C
                "0166" => "41 66 01 01 40 00 00",           // MAF sensor A: 0x0140 / 32 = 10 g/s
                "010C" => "41 0C 0D 1C\r41 0C 0D 54\r41 0C 0D 28",
                "010D" => "41 0D 28\r41 0D 28\r41 0D 28",   // 40 km/h
                "010B" => "41 0B 24",
                _ => "NO DATA"
            };
            return Task.FromResult(reply);
        }
    }

    [Fact]
    public async Task City_ReadsCoolantIntakeAndMaf_FromMultiSensorPids()
    {
        var car = new City();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });

        var caps = await poller.Discover();
        Assert.False(caps.Supports(0x05));
        Assert.True(caps.Supports(0x67));
        Assert.DoesNotContain("0105", car.Sent);   // no wasted probe when the twin PID is advertised

        var snapshot = await poller.PollOnce();
        Assert.Equal(83, snapshot[MetricId.CoolantTemperature]);
        Assert.Equal(30, snapshot[MetricId.IntakeAirTemperature]);
        Assert.Equal(10, snapshot[MetricId.MassAirFlow]!.Value, 2);
        Assert.NotNull(snapshot[MetricId.InstantEconomy]);   // km/L follows from MAF and speed
        Assert.Null(snapshot[MetricId.FuelLevel]);           // the City does not report fuel level
    }

    [Fact]
    public async Task City_ShowsEstimatedFuelLevel_FromTheLastFillUp()
    {
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(new City()), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var log = new TripLog();
        log.SetFuel(30, DateTimeOffset.Now);   // 30 of 40 L
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });
        poller.FuelLevelEstimate = used => log.EstimatedFuelLitres(used) is { } left ? left / 40 * 100 : null;
        await poller.Discover();

        var snapshot = await poller.PollOnce();
        Assert.Equal(75, snapshot[MetricId.FuelLevel]!.Value, 1);
        Assert.NotNull(snapshot[MetricId.EstimatedRange]);
    }

    [Fact]
    public void TripLog_CountsFuelDownFromTheFillUp()
    {
        var log = new TripLog();
        Assert.Null(log.EstimatedFuelLitres());
        log.SetFuel(40, DateTimeOffset.Now);
        log.Add(new TripRecord { Started = DateTimeOffset.Now.AddHours(-1), Ended = DateTimeOffset.Now, DistanceKm = 50, FuelUsedLitres = 3.5 });
        Assert.Equal(36.5, log.EstimatedFuelLitres()!.Value, 2);
        Assert.Equal(35.5, log.EstimatedFuelLitres(1)!.Value, 2);
    }

    [Fact]
    public async Task City_AddressesTheEngineOnly_AfterDiscovery()
    {
        var car = new City();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });

        var caps = await poller.Discover();

        Assert.Equal("DA10F1", caps.EngineHeader);
        Assert.Equal("DA10F1", car.Header);
        Assert.Equal("ATSHDB33F1", caps.BroadcastHeaderCommand);
        var snapshot = await poller.PollOnce();
        Assert.Equal(839, snapshot[MetricId.EngineRpm]!.Value, 0);   // 0x0D1C / 4, the engine's own reply
    }

    [Theory]
    [InlineData("7E9 04 41 0C 0B 98\r7E8 04 41 0C 0B 94", "7E0")]
    [InlineData("18 DA F1 18 04 41 0C 0D 54\r18 DA F1 10 04 41 0C 0D 1C", "DA10F1")]
    [InlineData("18 DA F1 1A 04 41 0C 0D 54", "DA1AF1")]
    [InlineData("41 0C 0D 54", null)]
    [InlineData("NO DATA", null)]
    public void EngineHeader_IsParsedFromHeadersOnReply(string reply, string? expected)
        => Assert.Equal(expected, EngineAddressing.RequestHeaderFor(reply.Replace("\\r", "\r"), "410C"));

    [Fact]
    public async Task OnlyCoreMetrics_AreRead_WhenTheLiveTabIsClosed()
    {
        var car = new City();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });
        await poller.Discover();
        poller.ReadAllMetrics = false;
        car.Sent.Clear();

        await poller.PollOnce();

        Assert.Contains("010C", car.Sent);
        Assert.Contains("0167", car.Sent);          // coolant: dashboard value
        Assert.DoesNotContain("012E", car.Sent);    // EVAP purge: Live tab only
        Assert.DoesNotContain("0131", car.Sent);    // distance since codes cleared: Live tab only
    }

    [Fact]
    public async Task GlanceMode_ReadsOnlySpeedAndRpmEveryCycle()
    {
        var car = new City();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });
        await poller.Discover();
        poller.ReadAllMetrics = false;
        poller.GlanceMode = true;
        await poller.PollOnce();   // cycle 1 reads everything once
        car.Sent.Clear();

        await poller.PollOnce();   // cycle 2: neither a medium nor a slow cycle

        Assert.Contains("010C", car.Sent);
        Assert.Contains("010D", car.Sent);
        Assert.DoesNotContain("0111", car.Sent);   // throttle: not on the car screen
        Assert.DoesNotContain("0104", car.Sent);   // load
        Assert.DoesNotContain("0167", car.Sent);   // coolant: rarely
    }
}
