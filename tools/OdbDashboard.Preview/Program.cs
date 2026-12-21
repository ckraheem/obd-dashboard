using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Skia;
using OdbDashboard.Graphics;
using OdbDashboard.Simulation;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;

// Renders real dashboard frames from a simulated drive in the 2025 Honda City GCC — the same
// drawables the app uses, fed by the real poller over the real ELM327 client stack.
//
//   dotnet run --project tools/OdbDashboard.Preview -- docs/screenshots

var output = args.Length > 0 ? args[0] : "screenshots";
Directory.CreateDirectory(output);

await using var adapter = await DemoAdapter.Start();
adapter.State.StoredDtcs.Clear();
adapter.State.PendingDtcs.Clear();
adapter.State.MilOn = false;
adapter.Drive(DemoScenarios.GccCommute);

await using var connection = adapter.CreateConnection();
await connection.Connect();
var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx);
var caps = await poller.Discover();
Console.WriteLine($"Supported PIDs: {caps.SupportedPids.Count}, active metrics: {poller.ActiveMetrics.Count}");

var clock = new DateTimeOffset(2026, 11, 5, 19, 42, 0, TimeSpan.FromHours(4));
DashboardState Frame() => new()
{
    Catalog = poller.Catalog,
    Snapshot = poller.Latest,
    History = poller.History,
    Link = LinkState.Live,
    AdapterName = "Vgate iCar Pro 2S",
    ProtocolLabel = "CAN 29/500",
    OdometerKm = 12_486.3,
    Clock = clock
};

async Task DriveFor(TimeSpan duration)
{
    var until = DateTime.UtcNow + duration;
    while (DateTime.UtcNow < until)
    {
        await poller.PollOnce();
        await Task.Delay(120);
    }
}

void Render(IDrawable drawable, string name, int width, int height, float scale = 2)
{
    using var context = new SkiaBitmapExportContext((int)(width * scale), (int)(height * scale), scale);
    context.Canvas.Scale(scale, scale);
    drawable.Draw(context.Canvas, new RectF(0, 0, width, height));
    var path = Path.Combine(output, name);
    context.WriteToFile(path);
    Console.WriteLine($"wrote {path}");
}

// Pull away, roundabout, highway merge, then settle into the 120 km/h cruise (~58 s in), so the
// 60-second charts carry the whole story.
await DriveFor(TimeSpan.FromSeconds(58));
var s = poller.Latest;
Console.WriteLine($"t={s.Trip.Duration:mm\\:ss} speed={s[MetricId.VehicleSpeed]} rpm={s[MetricId.EngineRpm]} flow={s[MetricId.FuelFlow]:F2} km/L={s[MetricId.InstantEconomy]:F1}");

Render(new DriveDashboardDrawable { State = Frame() }, "drive-landscape.png", 960, 450);
Render(new DriveDashboardDrawable { State = Frame() }, "android-auto-800x480.png", 800, 480, 1.5f);
Render(new DriveDashboardDrawable { State = Frame() }, "drive-portrait.png", 412, 892);

// Android Auto "Full": the detailed view with the Honda module values (as read from a 2025 City).
DashboardState Honda(double coolant = 89, bool vtec = false)
{
    var latest = poller.Latest;
    var values = latest.Values.ToDictionary(v => v.Key, v => v.Value);
    values[MetricId.CoolantTemperature] = coolant;
    values[MetricId.FuelLevel] = 22.3 / 40 * 100;
    values[MetricId.Odometer] = 24_680;
    values[MetricId.AmbientAirTemperature] = 28;
    values[MetricId.AcCompressor] = 1;
    values[MetricId.VtecEngaged] = vtec ? 1 : 0;
    for (var i = 0; i < 4; i++) values[MetricId.MisfiresCylinder1 + i] = 0;
    return Frame() with { Snapshot = new TelemetrySnapshot(latest.Timestamp, latest.Cycle, values, latest.Trip, latest.FuelSystemState), OdometerKm = 24_680 };
}
Render(new CarFullDrawable { State = Honda(vtec: true) }, "aa-detail-880x440.png", 880, 440, 2);
var hot = Honda(coolant: 108) with
{
    Alert = new DashboardAlert("ENGINE HOT · 108°C", "Coolant 108 °C, over your 105 °C limit. Ease off and let it cool; stop if it keeps rising.")
};
Render(new CarFullDrawable { State = hot }, "aa-detail-alert-880x440.png", 880, 440, 2);
Render(new CarClusterDrawable { State = hot }, "aa-simple-alert-880x440.png", 880, 440, 1.5f);
Render(new CarClusterDrawable { State = hot }, "aa-split-alert-500x440.png", 500, 440, 1.5f);
Render(new CleanDashboardDrawable { State = hot, ShowExit = true }, "phone-alert-915x412.png", 915, 412, 1.5f);

var grid = new SensorGridDrawable { State = Frame() };
Render(grid, "all-sensors.png", 960, (int)grid.MeasureHeight(960));

Render(new CleanDashboardDrawable { State = Frame() }, "clean-landscape.png", 960, 440);
// A typical phone in landscape (412 dp tall, 20:9).
Render(new CleanDashboardDrawable { State = Frame() with { NowPlaying = new NowPlayingInfo("Blinding Lights", "The Weeknd", "Spotify", true) }, ShowExit = true }, "clean-phone-915x412.png", 915, 412);
Render(new CleanDashboardDrawable { State = Frame() }, "clean-android-auto-800x480.png", 800, 480, 1.5f);
var playing = new NowPlayingInfo("Blinding Lights", "The Weeknd", "Spotify", true);
Render(new CleanDashboardDrawable { State = Frame() with { NowPlaying = playing }, ShowExit = true }, "clean-now-playing.png", 960, 440);
Render(new CleanDashboardDrawable { State = Frame() with { NowPlaying = playing } }, "clean-now-playing-car-800x480.png", 800, 480, 1.5f);
// Android Auto car screen: full screen (with and without music) and split screen.
var car = Frame() with { NowPlaying = playing };
Render(new CarClusterDrawable { State = car }, "aa-full-800x400.png", 880, 440, 2);
Render(new CarClusterDrawable { State = Frame() }, "aa-full-nomusic-800x400.png", 880, 440, 2);
Render(new CarClusterDrawable { State = car }, "aa-split-500x440.png", 500, 440, 2);
Render(new CarClusterDrawable { State = car }, "aa-split-tall-340x440.png", 340, 440, 2);
// The four dashboard styles.
foreach (var style in Enum.GetValues<DashboardStyle>())
{
    var t = DashboardTheme.ForStyle(style);
    Render(new CleanDashboardDrawable { State = car, Theme = t, ShowExit = true }, $"style-{style.ToString().ToLowerInvariant()}-phone.png", 915, 412, 1.5f);
    Render(new CarClusterDrawable { State = car, Theme = t }, $"style-{style.ToString().ToLowerInvariant()}-car.png", 880, 440, 1.5f);
}
// Gauge faces on the car screen.
var playingApple = new NowPlayingInfo("Main Hi Hoon", "Sagar Swarup", "Apple Music", true);
foreach (var face in Enum.GetValues<GaugeFace>())
    foreach (var style in new[] { DashboardStyle.Chill, DashboardStyle.Track })
        Render(new CarClusterDrawable { State = Frame() with { NowPlaying = playingApple }, Theme = DashboardTheme.ForStyle(style) with { Face = face } },
            $"car-{face.ToString().ToLowerInvariant()}-{style.ToString().ToLowerInvariant()}.png", 860, 440, 1.5f);
// Digit font (Sport / Track) and the GPS-only speedometer (no adapter).
var digitFonts = DashboardTheme.Default with { DigitFont = new Font("Rajdhani", 700), SerifFont = new Font("Playfair Display", 700), LcdFont = new Font("DSEG7 Classic", 700) };
foreach (var style in new[] { DashboardStyle.Sport, DashboardStyle.Track, DashboardStyle.Vintage, DashboardStyle.Retro, DashboardStyle.Neon })
    foreach (var face in Enum.GetValues<GaugeFace>())
        Render(new CarClusterDrawable { State = Frame() with { NowPlaying = playingApple }, Theme = DashboardTheme.ForStyle(style, digitFonts) with { Face = face } },
            $"car-digits-{face.ToString().ToLowerInvariant()}-{style.ToString().ToLowerInvariant()}.png", 860, 440, 1.5f);
foreach (var style in new[] { DashboardStyle.Vintage, DashboardStyle.Retro, DashboardStyle.Neon })
{
    var t = DashboardTheme.ForStyle(style, digitFonts);
    Render(new CleanDashboardDrawable { State = car, Theme = t, ShowExit = true }, $"style-{style.ToString().ToLowerInvariant()}-phone.png", 915, 412, 1.5f);
    Render(new CarClusterDrawable { State = car, Theme = t }, $"style-{style.ToString().ToLowerInvariant()}-car.png", 880, 440, 1.5f);
    Render(new CarFullDrawable { State = car, Theme = t }, $"style-{style.ToString().ToLowerInvariant()}-full.png", 880, 440, 1.5f);
}
var gpsSnapshot = new TelemetrySnapshot(clock, 1, new Dictionary<MetricId, double> { [MetricId.VehicleSpeed] = 63 }, TripSummary.Empty, null);
var gps = Frame() with { Link = LinkState.Disconnected, GpsMode = true, GpsHasFix = true, Snapshot = gpsSnapshot, NowPlaying = playingApple };
Render(new CarClusterDrawable { State = gps }, "gps-car.png", 860, 440, 1.5f);
Render(new CarClusterDrawable { State = gps with { GpsHasFix = false, Snapshot = TelemetrySnapshot.Empty, NowPlaying = null } }, "gps-car-waiting.png", 860, 440, 1.5f);
Render(new CleanDashboardDrawable { State = gps, ShowExit = true }, "gps-phone.png", 915, 412, 1.5f);
Render(new CarClusterDrawable { State = gps }, "gps-car-split.png", 500, 440, 1.5f);
var turn = new TurnInfo("250 m", "Turn right onto Main Street", "8:33 PM", "Google Maps", TurnArrow.Right);
Render(new CarClusterDrawable { State = Frame() with { NowPlaying = playingApple, Turn = turn } }, "turn-car.png", 860, 440, 1.5f);
Render(new CarClusterDrawable { State = gps with { Turn = turn with { Primary = "1.2 km", Secondary = "Take the 2nd exit at the roundabout", Arrow = TurnArrow.Roundabout } } }, "turn-gps-car.png", 860, 440, 1.5f);
Render(new CarClusterDrawable { State = gps, Theme = DashboardTheme.ForStyle(DashboardStyle.Track, digitFonts) }, "gps-car-track.png", 860, 440, 1.5f);
Render(new CleanDashboardDrawable { State = Frame() with { NowPlaying = playingApple }, Theme = DashboardTheme.ForStyle(DashboardStyle.Sport) with { Face = GaugeFace.Digital }, ShowExit = true },
    "phone-digital-sport.png", 915, 412, 1.5f);
// A squarer head unit (1.55 : 1), laid out on the 440-unit canvas the Car View uses.
Render(new CleanDashboardDrawable { State = Frame() with { NowPlaying = playing } }, "clean-car-1.55.png", 682, 440, 2);

Render(new CarScreenDrawable { State = Frame() }, "car-screen-gauges.png", 640, 320, 1);
Render(new CarScreenDrawable { State = Frame(), View = CarScreenDrawable.Mode.Chart }, "car-screen-chart.png", 640, 320, 1);
var single = new LiveChartsDrawable { State = Frame(), Selected = "ENGINE & ROAD SPEED" };
Render(single, "live-single-chart-phone.png", 412, (int)single.MeasureHeight(412));

var charts = new LiveChartsDrawable { State = Frame() };
Render(charts, "live-charts.png", 960, (int)charts.MeasureHeight(960));
var chartsPhone = new LiveChartsDrawable { State = Frame() };
Render(chartsPhone, "live-charts-phone.png", 412, (int)chartsPhone.MeasureHeight(412));

// A fault for the MIL indicator
adapter.State.StoredDtcs.Add("P0420");
adapter.State.MilOn = true;
await DriveFor(TimeSpan.FromSeconds(3));
Render(new DriveDashboardDrawable { State = Frame() with { MilOn = true, TroubleCodeCount = 1 } }, "drive-landscape-fault.png", 960, 450);

// The Neon layout on its own: Android Auto (880×440) and a phone in landscape (915×412).
{
    var neonTheme = DashboardTheme.ForStyle(DashboardStyle.Neon, digitFonts);
    Render(new NeonDashboardDrawable { State = car, Theme = neonTheme }, "neon-car-880x440.png", 880, 440, 2);
    Render(new NeonDashboardDrawable { State = car, Theme = neonTheme }, "neon-phone-915x412.png", 915, 412, 2);
}
