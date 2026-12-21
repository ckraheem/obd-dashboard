using OdbDashboard.Diagnostics;
using OdbDashboard.Safety;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd;

namespace OdbDashboard.Core.Tests;

/// <summary>
/// The extra Honda reads (service 22). Replies are the OBDb Honda-City recordings from a 2023 City
/// (CAN frames without the 18DAF1xx header), turned into what an ELM327 prints with headers off.
/// </summary>
public class HondaDidsTests
{
    /// <summary>"1039627022EC0000", "2100…" → "039\r0: 62 70 22 EC 00 00\r1: 00 …".</summary>
    internal static string Elm(params string[] frames)
    {
        static string Bytes(string hex) => string.Join(' ', Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2)));
        var lines = new List<string> { frames[0].Substring(1, 3), "0: " + Bytes(frames[0][4..]) };
        lines.AddRange(frames.Skip(1).Select(f => $"{f[1]}: {Bytes(f[2..])}"));
        return string.Join('\r', lines);
    }

    static readonly string[] Zeros = ["2300000000000000", "2400000000000000", "2500000000000000", "2600000000000000", "2700000000000000", "2800005555555555"];

    internal static readonly string Odometer49208 = Elm(["1039627022EC0000", "2100000000C03800", "2200000000000000", .. Zeros]);
    internal static readonly string Outside20 = Elm("1039627028F8F000", "2100000004020000", "2200000000001400", "2314000000000000", "2400000000000000", "2500000000000000", "2600000000000000", "2700000000000000", "2800005555555555");
    static readonly string OutsideUnknown = Elm("1039627028F8F000", "2100000004010000", "220200000007FF07", "23FF000000000000", "2400000000000000", "2500000000000000", "2600000000000000", "2700000000000000", "2800005555555555");
    internal static readonly string NoMisfires = Elm(["1039622663C003FC", "2130000000000000", "2200000000000000", .. Zeros]);
    internal static readonly string VtecOn = Elm("1039622612FFF3E0", "2170020033190000", "2224DA029C02A01F", "23E0000001014040", "2428000000000000", "255100B300000000", "2600000000000007", "2700000000000000", "2800005555555555");
    static readonly string VtecOff = Elm("1039622612FFF3E0", "2170020033190000", "2224DB025302501F", "23E0000001004040", "2428000000000000", "2523000000000000", "2600000000000001", "2700000000000000", "2800005555555555");
    static readonly string AcOn = Elm("1039622610FFFDBF", "217DFFFC0BCC2809", "222779524D452DB0", "235C0066007B7C00", "2402FE3B00000000", "250F034A01470086", "2646004A7B4A4B00", "279013780D3B002D", "2800005555555555");
    static readonly string AcOff = Elm("1039622610FFFDBF", "217DFFFC09FC2506", "22277942573C26B2", "235D005400667C00", "2402BD3A00000000", "250F004100E00071", "264E003C7E483D00", "275A13800B260087", "2800005555555555");
    internal static readonly string Brake6Bar = Elm("103B6240050000ED", "213E800780001F19", "2277007D7D007D00", "230003AC04667D00", "247D000000000000", "2500000000000000", "2600000100000000", "2700000000000000", "2800000000000000");
    static readonly string VtcDuty41 = Elm("1039622662230033", "21F0600700000000", "220000135F000000", "2300000000000000", "2401010000682E30", "2562002800000000", "2600393A00000000", "270000000000003A", "2800225555555555");

    [Fact]
    public void Odometer_FromTheCluster() =>
        Assert.Equal(49208, HondaDids.Odometer.Parse(Odometer49208)![MetricId.Odometer]);

    [Fact]
    public void OutsideTemperature_FromTheCluster_OrNothingWhenNotReadyYet()
    {
        Assert.Equal(20, HondaDids.OutsideTemperature.Parse(Outside20)![MetricId.AmbientAirTemperature]);
        var unknown = HondaDids.OutsideTemperature.Parse(OutsideUnknown);
        Assert.NotNull(unknown);   // a valid answer…
        Assert.Empty(unknown);     // …that says "not available"
    }

    [Fact]
    public void MisfireCounters_PerCylinder()
    {
        var v = HondaDids.Misfires.Parse(NoMisfires)!;
        Assert.Equal(4, v.Count);
        Assert.All(v.Values, count => Assert.Equal(0, count));
    }

    [Fact]
    public void Vtec_AirCon_Alternator_Knock_Cam_Brakes()
    {
        Assert.Equal(1, HondaDids.Vtec.Parse(VtecOn)![MetricId.VtecEngaged]);
        Assert.Equal(0, HondaDids.Vtec.Parse(VtecOff)![MetricId.VtecEngaged]);
        Assert.Equal(1, HondaDids.AirCon.Parse(AcOn)![MetricId.AcCompressor]);
        Assert.Equal(0, HondaDids.AirCon.Parse(AcOff)![MetricId.AcCompressor]);
        Assert.Equal(40.78, HondaDids.CamTiming.Parse(VtcDuty41)![MetricId.VtcDuty], 2);
        Assert.Equal(6, HondaDids.BrakePressure.Parse(Brake6Bar)![MetricId.BrakePressure]);
    }

    [Theory]
    [InlineData("NO DATA")]
    [InlineData("7F 22 31")]
    [InlineData("CAN ERROR")]
    [InlineData("")]
    public void AnythingElse_IsNotAnAnswer(string reply)
    {
        foreach (var read in HondaDids.All)
            Assert.Null(read.Parse(reply));
    }

    [Fact]
    public void AReplyForAnotherIdentifier_IsNotTakenForThisOne() =>
        Assert.Null(HondaDids.Odometer.Parse(Outside20));

    [Fact]
    public void ReadOnlyGuard_LetsExactlyTheListedReadsThrough()
    {
        var guard = new ReadOnlyObdConnection(null!);
        foreach (var read in HondaDids.All)
            Assert.True(guard.IsAllowed(read.Request), read.Request);
        Assert.False(guard.IsAllowed("227030"));
        Assert.False(guard.IsAllowed("22F190"));    // not used by the app
        Assert.False(guard.IsAllowed("2E7022FF"));  // write data by identifier
    }

    /// <summary>A 2025 City that answers the Honda reads per module, by the header last set.</summary>
    sealed class City : IObdTransport
    {
        bool headers;
        public string? Header { get; private set; }
        public List<string> Sent { get; } = [];
        public HashSet<string> Silent { get; } = [];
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
                return Task.FromResult("18 DA F1 18 04 41 0C 0D 54\r18 DA F1 10 04 41 0C 0D 1C");
            if (c.StartsWith("22") && Silent.Contains(c))
                return Task.FromResult("NO DATA");
            string reply = (Header, c) switch
            {
                (_, "ATI") => "ELM327 v2.3",
                (_, "ATDPN") => "A7",
                (_, _) when c.StartsWith("AT") => "OK",
                (_, "0100") => "41 00 B6 3C A8 13",
                (_, "0120") => "41 20 90 1D A0 01",
                (_, "0140") => "41 40 F2 C0 8C 01",
                ("DA10F1", "010C") => "41 0C 0D 1C",
                ("DA10F1", "010D") => "41 0D 28",
                ("DA60F1", "227022") => Odometer49208,
                ("DA60F1", "227028") => Outside20,
                ("DA60F1", "227029") => "039\r0: 62 70 29 8F FC 00\r1: 00 00 00 02 00 00 00\r2: 0C E5 0E 0C 00 00 00\r3: 00 00 32 00 00 00 00",
                ("DA10F1", "222663") => NoMisfires,
                ("DA10F1", "222612") => VtecOn,
                ("DA10F1", "222610") => AcOn,
                ("DA10F1", "222662") => VtcDuty41,
                ("DA28F1", "224005") => Brake6Bar,
                _ => "NO DATA"
            };
            return Task.FromResult(reply);
        }
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 12, 18, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static async Task<TelemetrySnapshot> PollFor(TelemetryPoller poller, Clock clock, int seconds)
    {
        var snapshot = poller.Latest;
        for (var i = 0; i < seconds * 2; i++)
        {
            snapshot = await poller.PollOnce();
            clock.Now += TimeSpan.FromMilliseconds(500);
        }
        return snapshot;
    }

    [Fact]
    public async Task Poller_ReadsEveryModule_AndAlwaysReturnsToTheEngine()
    {
        var car = new City();
        var clock = new Clock();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(new ReadOnlyObdConnection(connection), VehicleProfileCatalog.HondaCity2025GccLx,
            new PollerOptions { MinimumCycle = TimeSpan.Zero }, time: clock);
        await poller.Discover();

        var s = await PollFor(poller, clock, 10);

        Assert.Equal(35.96 / VehicleProfileCatalog.HondaCity2025GccLx.FuelTankLitres * 100, s[MetricId.FuelLevel]!.Value, 1);
        Assert.Equal(49208, s[MetricId.Odometer]);
        Assert.Equal(20, s[MetricId.AmbientAirTemperature]);
        Assert.Equal(0, s[MetricId.MisfiresCylinder3]);
        Assert.Equal(1, s[MetricId.VtecEngaged]);
        Assert.Equal(1, s[MetricId.AcCompressor]);
        Assert.Equal(6, s[MetricId.BrakePressure]);
        Assert.Equal(40.78, s[MetricId.VtcDuty]!.Value, 2);
        Assert.True(poller.FuelFromCar);
        Assert.Contains(MetricId.VtecEngaged, poller.ActiveMetrics);
        Assert.Equal("DA10F1", car.Header);   // engine header restored after every module read
        Assert.Equal(839, s[MetricId.EngineRpm]!.Value, 0);
    }

    [Fact]
    public async Task Poller_ReadsOnlyTheDashboardValues_WhenTheLiveTabIsClosed()
    {
        var car = new City();
        var clock = new Clock();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx,
            new PollerOptions { MinimumCycle = TimeSpan.Zero }, time: clock);
        await poller.Discover();
        poller.ReadAllMetrics = false;
        car.Sent.Clear();

        var s = await PollFor(poller, clock, 10);

        Assert.Equal(49208, s[MetricId.Odometer]);
        Assert.DoesNotContain("222612", car.Sent);   // VTEC: Live tab only
        Assert.DoesNotContain("224005", car.Sent);
        Assert.Null(s[MetricId.VtecEngaged]);
    }

    [Fact]
    public async Task AReadTheCarDoesNotAnswer_IsDropped_AfterThreeTries()
    {
        var car = new City();
        car.Silent.Add("224005");
        var clock = new Clock();
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(car), new Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx,
            new PollerOptions { MinimumCycle = TimeSpan.Zero }, time: clock);
        var dropped = new List<MetricId>();
        poller.MetricDropped += (_, d) => dropped.Add(d.Metric);
        await poller.Discover();

        await PollFor(poller, clock, 60);

        Assert.Equal(3, car.Sent.Count(c => c == "224005"));
        Assert.Contains(MetricId.BrakePressure, dropped);
        Assert.DoesNotContain(MetricId.BrakePressure, poller.ActiveMetrics);
        Assert.Contains(MetricId.VtecEngaged, poller.ActiveMetrics);
        Assert.Equal("DA10F1", car.Header);
    }
}
