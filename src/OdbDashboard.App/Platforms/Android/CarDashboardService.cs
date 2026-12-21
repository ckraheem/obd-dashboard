using System.Globalization;
using Android.App;
using Android.Content;
using Android.Graphics;
using AndroidX.Car.App;
using AndroidX.Car.App.Model;
using AndroidX.Car.App.Validation;
using AndroidX.Core.Graphics.Drawable;
using Microsoft.Maui.Graphics.Platform;
using OdbDashboard.App.Services;
using OdbDashboard.App.ViewModels;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;
using CarAction = AndroidX.Car.App.Model.Action;
using JString = Java.Lang.String;

namespace OdbDashboard.App;

/// <summary>
/// Android Auto entry point. Android Auto binds to this service (category IOT) and shows the screen
/// it returns on the car's display. It shares the phone app's <see cref="ObdSession"/>, so the car
/// screen and the phone show the same live data from one adapter connection.
/// </summary>
[Android.App.Service(Name = "com.ckraheem.odbdashboard.CarDashboardService", Exported = true)]
[IntentFilter(["androidx.car.app.CarAppService"], Categories = ["androidx.car.app.category.IOT"])]
public class CarDashboardService : CarAppService
{
    // Any Android Auto / Automotive host may connect. Before a public Play release this should be
    // narrowed to Google's hosts (HostValidator.Builder + R.array.hosts_allowlist_sample).
    public override HostValidator CreateHostValidator() => HostValidator.AllowAllHostsValidator;

    public override AndroidX.Car.App.Session OnCreateSession() => new CarDashboardSession();
}

sealed class CarDashboardSession : AndroidX.Car.App.Session
{
    public override Screen OnCreateScreen(Intent? intent)
    {
        var session = IPlatformApplication.Current?.Services.GetService<ObdSession>();
        return new CarDashboardScreen(CarContext, session);
    }
}

/// <summary>
/// One PaneTemplate whose shape never changes: a picture (two gauges, or a 30 s chart) and four
/// rows with fixed titles. Every update is therefore a cheap "refresh" for Android Auto, never a new
/// step, so the screen cannot run into the host's step limit or feel sluggish.
///
/// Cost control: the picture is 640×320, redrawn at most once a second, and only when what it shows
/// has visibly changed (speed to 1 km/h, rpm to 50 rpm, or the chart is on screen).
/// </summary>
sealed class CarDashboardScreen : Screen
{
    const int ImageWidth = 640;
    const int ImageHeight = 320;
    static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    readonly ObdSession? session;
    readonly CarScreenDrawable drawable = new() { Theme = AppDashboardTheme.Instance };
    DateTime lastRefresh;
    string lastSignature = "";
    bool subscribed;

    public CarDashboardScreen(CarContext carContext, ObdSession? session) : base(carContext)
    {
        this.session = session;
        if (session is null)
            return;

        session.SnapshotUpdated += OnSnapshot;
        session.PropertyChanged += OnSessionChanged;
        subscribed = true;

        // Opened straight from the car with the phone app closed: connect to the remembered adapter.
        if (!session.IsActive)
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await session.ConnectRemembered(); }
                catch { /* the status row shows why */ }
            });
    }

    bool SupportsImages => CarContext.CarAppApiLevel >= 4;

    void OnSnapshot(object? sender, TelemetrySnapshot s)
    {
        if (DateTime.UtcNow - lastRefresh < RefreshInterval)
            return;

        // Skip the refresh entirely when nothing on screen would change.
        var signature = string.Join('|',
            drawable.View,
            Math.Round(s[MetricId.VehicleSpeed] ?? -1),
            Math.Round((s[MetricId.EngineRpm] ?? -1) / 50),
            Math.Round(s[MetricId.CoolantTemperature] ?? -1),
            Math.Round(s[MetricId.FuelLevel] ?? -1),
            Math.Round((s[MetricId.InstantEconomy] ?? -1) * 10),
            Math.Round(s.Trip.DistanceKm * 10));
        if (signature == lastSignature && drawable.View != CarScreenDrawable.Mode.Chart)
            return;

        lastSignature = signature;
        lastRefresh = DateTime.UtcNow;
        RequestRefresh();
    }

    void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ObdSession.Link) or nameof(ObdSession.StatusText) or nameof(ObdSession.MilOn) or nameof(ObdSession.TroubleCodeCount))
            RequestRefresh();
    }

    void RequestRefresh() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (Lifecycle.CurrentState == AndroidX.Lifecycle.Lifecycle.State.Destroyed)
        {
            Unsubscribe();
            return;
        }
        Invalidate();
    });

    void Unsubscribe()
    {
        if (!subscribed || session is null)
            return;
        session.SnapshotUpdated -= OnSnapshot;
        session.PropertyChanged -= OnSessionChanged;
        subscribed = false;
    }

    public override ITemplate OnGetTemplate()
    {
        var pane = new Pane.Builder();
        foreach (var (title, text) in Rows())
            pane.AddRow(new Row.Builder().SetTitle(new JString(title))!.AddText(new JString(text))!.Build()!);

        if (session is not null && SupportsImages)
        {
            try { pane.SetImage(RenderImage()); }
            catch (Exception ex) { Android.Util.Log.Warn("OdbDashboard", $"Car image failed: {ex.Message}"); }
        }

        var toggle = new CarAction.Builder()
            .SetTitle(new JString(drawable.View == CarScreenDrawable.Mode.Gauges ? "Chart" : "Gauges"))!
            .SetOnClickListener(new ClickListener(() =>
            {
                drawable.View = drawable.View == CarScreenDrawable.Mode.Gauges ? CarScreenDrawable.Mode.Chart : CarScreenDrawable.Mode.Gauges;
                lastSignature = "";
                Invalidate();
            }))!
            .Build()!;

        return new PaneTemplate.Builder(pane.Build()!)
            .SetHeader(new Header.Builder()
                .SetTitle(new JString(session?.Vehicle.DisplayName ?? "ODB Dashboard"))!
                .SetStartHeaderAction(CarAction.AppIcon!)!
                .AddEndHeaderAction(toggle)!
                .Build()!)!
            .Build()!;
    }

    CarIcon RenderImage()
    {
        drawable.State = session!.CurrentDashboardState();
        var bitmap = Bitmap.CreateBitmap(ImageWidth, ImageHeight, Bitmap.Config.Argb8888!)!;
        using var androidCanvas = new Android.Graphics.Canvas(bitmap);
        var canvas = new PlatformCanvas(CarContext) { Canvas = androidCanvas };
        drawable.Draw(canvas, new Microsoft.Maui.Graphics.RectF(0, 0, ImageWidth, ImageHeight));
        return new CarIcon.Builder(IconCompat.CreateWithBitmap(bitmap)!).Build()!;
    }

    IEnumerable<(string Title, string Text)> Rows()
    {
        if (session is null)
        {
            yield return ("Status", "Open ODB Dashboard on your phone once to set up the adapter");
            yield break;
        }

        var s = session.Latest;
        var c = session.Catalog;
        static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        string V(MetricId id, string unit) => s[id] is { } v ? $"{c[id].Format(v)} {unit}".Trim() : "—";
        string Mark(MetricId id) => c[id].Evaluate(s[id]) is MetricLevel.Warning or MetricLevel.Danger ? "⚠ " : "";

        var range = s[MetricId.EstimatedRange] is { } r ? $" (≈ {F(r, "0")} km)" : "";
        yield return ("Coolant · Fuel", $"{Mark(MetricId.CoolantTemperature)}{V(MetricId.CoolantTemperature, "°C")}  ·  {Mark(MetricId.FuelLevel)}{V(MetricId.FuelLevel, "%")}{range}");

        var trip = session.CurrentTrip;
        var now = s[MetricId.InstantEconomy] is not null ? V(MetricId.InstantEconomy, "km/L") : $"{V(MetricId.FuelFlow, "L/h")} idle";
        yield return ("Economy", trip.AverageEconomy is { } avg ? $"{now}  ·  trip {F(avg, "0.0")} km/L" : now);

        var odo = session.OdometerKm is { } km ? $"{F(km, "#,0")} km" : "set in app";
        yield return ("Trip · Odometer", $"{F(trip.DistanceKm, "0.0")} km  ·  {odo}");

        var faults = session.MilOn || session.TroubleCodeCount > 0
            ? $"⚠ Check engine · {session.TroubleCodeCount} code(s)"
            : "No faults";
        yield return ("Status", session.Link switch
        {
            LinkState.Live => $"Live · {Mark(MetricId.ControlModuleVoltage)}{V(MetricId.ControlModuleVoltage, "V")} · {faults}",
            LinkState.Demo => $"Demo · {faults}",
            _ => session.StatusText
        });
    }

    sealed class ClickListener(System.Action onClick) : Java.Lang.Object, IOnClickListener
    {
        public void OnClick() => onClick();
    }
}
