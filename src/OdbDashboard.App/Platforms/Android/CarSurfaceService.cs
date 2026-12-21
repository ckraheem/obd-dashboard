using Android.Content;
using Rect = Android.Graphics.Rect;
using Android.Runtime;
using AndroidX.Car.App;
using AndroidX.Car.App.Model;
using AndroidX.Car.App.Navigation.Model;
using AndroidX.Car.App.Validation;
using Microsoft.Maui.Graphics.Platform;
using OdbDashboard.App.Services;
using OdbDashboard.App.ViewModels;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;
using CarAction = AndroidX.Car.App.Model.Action;
using JString = Java.Lang.String;

// Only this build (play-internal) is a navigation-category car app, so only it asks for this.
[assembly: Android.App.UsesPermission("androidx.car.app.NAVIGATION_TEMPLATES")]

namespace OdbDashboard.App;

/// <summary>
/// The full dashboard on the Android Auto screen while driving (build route <c>play-internal</c>).
/// "ODB Car View" is a parked app: Android Auto closes it the moment the car leaves Park, and no
/// sideloaded app can avoid that. A navigation-category Car App Library app is the one kind Android
/// Auto lets draw its own picture while the car moves, so this renders the same gauges onto the
/// car's surface about ten times a second. Android Auto only shows Car App Library apps installed
/// from Google Play; Play review rejects a navigation app that does not navigate, so this build is
/// for the Internal testing track / Internal app sharing (which skip review). The public Play build
/// uses <c>CarDashboardService</c> (IOT templates) instead.
/// </summary>
[Android.App.Service(Name = "com.ckraheem.odbdashboard.CarSurfaceService", Label = "ODB Drive", Exported = true)]
[Android.App.IntentFilter(["androidx.car.app.CarAppService"], Categories = ["androidx.car.app.category.NAVIGATION"])]
public class CarSurfaceService : CarAppService
{
    public override HostValidator CreateHostValidator() => HostValidator.AllowAllHostsValidator;

    public override AndroidX.Car.App.Session OnCreateSession() => new CarSurfaceSession();
}

sealed class CarSurfaceSession : AndroidX.Car.App.Session
{
    public override Screen OnCreateScreen(Intent? intent)
    {
        var session = IPlatformApplication.Current?.Services.GetService<ObdSession>();
        Android.Util.Log.Info("OdbDashboard", $"Car screen: session created (app {(IPlatformApplication.Current is null ? "not ready" : "ready")}, session {(session is null ? "missing" : "ok")})");
        session?.Trace.Add(OdbDashboard.Diagnostics.TraceKind.Info, "Car screen: opened on Android Auto");
        return new CarSurfaceScreen(CarContext, session);
    }
}

/// <summary>
/// A NavigationTemplate whose only content is a one-button action strip; the dashboard itself is
/// drawn straight onto the car's surface, so live updates never go through the template (no
/// template refreshes, no step limit, no lag).
/// </summary>
sealed class CarSurfaceScreen : Screen
{
    // At most 5 frames a second, and only when something on screen changed (see Signature).
    static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(200);

    readonly ObdSession? session;
    readonly SurfaceRenderer renderer;

    public CarSurfaceScreen(CarContext carContext, ObdSession? session) : base(carContext)
    {
        this.session = session;
        renderer = new SurfaceRenderer(carContext, session);

        appManager = carContext.GetCarService(Java.Lang.Class.FromType(typeof(AppManager))).JavaCast<AppManager>();
        appManager?.SetSurfaceCallback(renderer);
        renderer.Note($"surface callback {(appManager is null ? "NOT set (no AppManager)" : "set")}");
        WatchForSurface();

        NowPlaying.Changed += OnNowPlaying;
        TurnByTurn.Changed += OnNowPlaying;
        DriverAlerts.Raised += OnAlert;
        AppDashboardTheme.Changed += OnThemeChanged;
        if (session is not null)
        {
            session.SnapshotUpdated += OnSnapshot;
            session.PropertyChanged += OnSessionChanged;

            // Opened from the car with the phone app closed: connect to the remembered adapter — once
            // the car has handed over its surface (or after 5 s), so the screen comes up first.
            if (!session.IsActive)
                _ = Task.Run(async () =>
                {
                    for (var waited = 0; waited < 50 && !renderer.HasSurface; waited++)
                        await Task.Delay(100);
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        if (session.IsActive)
                            return;
                        try { await session.ConnectRemembered(); }
                        catch { /* the dashboard's status line shows why */ }
                    });
                });
        }
    }

    readonly AppManager? appManager;

    /// <summary>
    /// Sometimes Android Auto opened the screen but never handed over a surface, and the dashboard
    /// stayed blank. If no surface has arrived after a few seconds, register the callback again and
    /// ask for the template again; the attempts are logged.
    /// </summary>
    void WatchForSurface()
    {
        foreach (var delay in new[] { 3, 8, 15 })
        {
            _ = Task.Delay(TimeSpan.FromSeconds(delay)).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() =>
            {
                if (renderer.HasSurface || Lifecycle.CurrentState == AndroidX.Lifecycle.Lifecycle.State.Destroyed)
                    return;
                renderer.Note($"no surface after {delay} s (screen {Lifecycle.CurrentState}) — asking again");
                try
                {
                    appManager?.SetSurfaceCallback(renderer);
                    Invalidate();
                }
                catch (Exception ex) { renderer.Note($"re-request failed: {ex.Message}"); }
            }));
        }
    }

    DateTime lastFrame;
    int templates;

    void OnSnapshot(object? sender, TelemetrySnapshot s)
    {
        if (Lifecycle.CurrentState == AndroidX.Lifecycle.Lifecycle.State.Destroyed)
        {
            Unsubscribe();
            return;
        }
        var now = DateTime.UtcNow;
        if (now - lastFrame < FrameInterval)
            return;
        // Redrawing the car surface is the costliest thing the app does while driving: skip the
        // frame when nothing visible changed (idling at a light, cruising at a steady speed).
        var signature = Signature(s);
        if (signature == lastSignature && now - lastFrame < TimeSpan.FromSeconds(5))
            return;
        lastSignature = signature;
        lastFrame = now;
        renderer.Render();
    }

    string lastSignature = "";

    /// <summary>What the car screen shows, rounded to what a driver can see change.</summary>
    static string Signature(TelemetrySnapshot s) => string.Join('|',
        Math.Round(s[MetricId.VehicleSpeed] ?? -1),
        Math.Round((s[MetricId.EngineRpm] ?? -1) / 25),
        Math.Round(s[MetricId.CoolantTemperature] ?? -1),
        Math.Round((s[MetricId.InstantEconomy] ?? -1) * 10),
        Math.Round(s.Trip.AverageEconomy * 10 ?? -1),
        Math.Round(s[MetricId.FuelLevel] ?? -1),
        Math.Round(s[MetricId.RelativeThrottle] ?? s[MetricId.AbsoluteThrottle] ?? -1));

    bool showingConnect;

    void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        renderer.Render();
        // The Connect button comes and goes with the link.
        if (e.PropertyName == nameof(ObdSession.Link) && session?.CanConnectFromDashboard != showingConnect)
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (Lifecycle.CurrentState != AndroidX.Lifecycle.Lifecycle.State.Destroyed)
                    Invalidate();
            });
    }

    /// <summary>A warning (engine hot): a toast on the car screen too, on top of the banner and the sound.</summary>
    void OnAlert(object? sender, DashboardAlert alert) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (Lifecycle.CurrentState == AndroidX.Lifecycle.Lifecycle.State.Destroyed)
            return;
        try { CarToast.MakeText(CarContext, alert.Title, CarToast.LengthLong)!.Show(); }
        catch (Exception ex) { renderer.Note($"alert toast failed: {ex.Message}"); }
        renderer.Render();
    });

    void OnNowPlaying(object? sender, EventArgs e)
    {
        if (Lifecycle.CurrentState == AndroidX.Lifecycle.Lifecycle.State.Destroyed)
        {
            Unsubscribe();
            return;
        }
        // Only the bottom line changes; Android Auto's own media bar has the controls, so the
        // template (and its action strip) is not rebuilt — a rebuild pops the strip up again.
        renderer.Render();
    }

    void OnThemeChanged(object? sender, EventArgs e)
    {
        renderer.Render();
        // The Style button shows the current style's name.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Lifecycle.CurrentState != AndroidX.Lifecycle.Lifecycle.State.Destroyed)
                Invalidate();
        });
    }

    void Unsubscribe()
    {
        NowPlaying.Changed -= OnNowPlaying;
        TurnByTurn.Changed -= OnNowPlaying;
        DriverAlerts.Raised -= OnAlert;
        AppDashboardTheme.Changed -= OnThemeChanged;
        if (session is null)
            return;
        session.SnapshotUpdated -= OnSnapshot;
        session.PropertyChanged -= OnSessionChanged;
    }

    public override ITemplate OnGetTemplate()
    {
        if (templates++ < 5)
            renderer.Note("template requested");
        try
        {
            return BuildTemplate();
        }
        catch (Exception ex)
        {
            renderer.Note($"template failed: {ex.GetType().Name}: {ex.Message}");
            return new NavigationTemplate.Builder()
                .SetActionStrip(new ActionStrip.Builder().AddAction(CarAction.AppIcon!)!.Build()!)!
                .Build()!;
        }
    }

    ITemplate BuildTemplate()
    {
        var toggle = new CarAction.Builder()
            .SetTitle(new JString(renderer.ShowFull ? "Simple" : "Full"))!
            .SetOnClickListener(new ClickListener(() =>
            {
                renderer.ShowFull = !renderer.ShowFull;
                renderer.Render();
                Invalidate();
            }))!
            .Build()!;

        // Full / Simple, plus Connect while a remembered adapter is not connected (so the phone app
        // never needs opening). Android Auto's own media bar already has play / pause / next.
        var strip = new ActionStrip.Builder();
        showingConnect = session?.CanConnectFromDashboard == true;
        if (showingConnect)
        {
            strip.AddAction(new CarAction.Builder()
                .SetTitle(new JString("Connect"))!
                .SetOnClickListener(new ClickListener(() =>
                {
                    renderer.Note("Connect tapped");
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        try { await session!.ConnectRemembered(); }
                        catch (Exception ex) { renderer.Note($"connect failed: {ex.Message}"); }
                    });
                }))!
                .Build()!);
        }
        // Style: shows the current one; a tap moves to the next (Chill → Sport → Track → Vibrant →
        // Vintage → Retro), saved like the phone's choice.
        strip.AddAction(new CarAction.Builder()
            .SetTitle(new JString(AppDashboardTheme.Current.Style.ToString()))!
            .SetOnClickListener(new ClickListener(() =>
            {
                var next = AppDashboardTheme.Next(AppDashboardTheme.Current.Style);
                if (IPlatformApplication.Current?.Services.GetService<AppSettings>() is { } settings)
                    settings.DashboardStyle = next;
                AppDashboardTheme.Apply(next);
                renderer.Render();
                Invalidate();
            }))!
            .Build()!);
        strip.AddAction(toggle);
        return new NavigationTemplate.Builder()
            .SetActionStrip(strip.Build()!)!
            .Build()!;
    }

    sealed class ClickListener(System.Action onClick) : Java.Lang.Object, IOnClickListener
    {
        public void OnClick() => onClick();
    }
}

/// <summary>Draws the shared dashboard drawables onto the surface Android Auto hands us.</summary>
sealed class SurfaceRenderer(Context context, ObdSession? session) : Java.Lang.Object, ISurfaceCallback
{
    readonly Lock gate = new();
    readonly CarClusterDrawable car = new() { Theme = AppDashboardTheme.Instance };
    readonly CarFullDrawable full = new() { Theme = AppDashboardTheme.Instance };
    SurfaceContainer? container;
    Rect? visibleArea;
    PlatformCanvas? canvas;
    int drawFailures;
    Rect lastArea = new(0, 0, 0, 0);
    float lastScale;

    bool showFull;

    /// <summary>The detailed "Full" view; while it shows, the A/C and VTEC lamps are read too.</summary>
    public bool ShowFull
    {
        get => showFull;
        set
        {
            showFull = value;
            session?.SetCarScreenDetailed(value && HasSurface);
        }
    }

    bool counted;

    public void OnSurfaceAvailable(SurfaceContainer? surfaceContainer)
    {
        Note($"surface {surfaceContainer?.Width}×{surfaceContainer?.Height}");
        lock (gate)
        {
            if (!counted && session is not null) { session.CarScreen(true); counted = true; }
            container = surfaceContainer;
            session?.SetCarScreenDetailed(showFull);
            // A new surface starts a new layout. (Not remembered per surface size: full screen and
            // split screen share one surface size, and the split area was reused in full screen.)
            visibleArea = null;
        }
        Render();
    }

    public void OnSurfaceDestroyed(SurfaceContainer? surfaceContainer)
    {
        lock (gate)
        {
            container = null;
            if (counted && session is not null) { session.CarScreen(false); counted = false; }
            session?.SetCarScreenDetailed(false);
        }
    }

    public void OnVisibleAreaChanged(Rect? visibleArea)
    {
        Note($"visible area {Describe(visibleArea)}");
        lock (gate)
        {
            // Android Auto shrinks the visible area from the top while its action strip shows, and
            // grows it back when the strip auto-hides or loses its media buttons. Re-fitting each time
            // made the whole dashboard jump; the layout already leaves the top-right free for the
            // strip, so a change of the top edge alone keeps the larger area. Any other change
            // (split screen, a different panel) is taken as it comes.
            if (visibleArea is { } v && this.visibleArea is { } cur &&
                v.Left == cur.Left && v.Right == cur.Right && v.Bottom == cur.Bottom)
                this.visibleArea = new Rect(cur.Left, Math.Min(cur.Top, v.Top), cur.Right, cur.Bottom);
            else
                this.visibleArea = visibleArea is null ? null : new Rect(visibleArea);
        }
        Render();
    }

    /// <summary>
    /// Android Auto does not always send a new visible area when split screen closes (the dashboard
    /// stayed in the left half until the template was rebuilt), but it does report the stable area.
    /// Whichever of the two arrives last is taken: their sides and bottom match, and the top band
    /// they differ in is not used anyway (see Draw).
    /// </summary>
    public void OnStableAreaChanged(Rect? stableArea)
    {
        Note($"stable area {Describe(stableArea)}");
        if (stableArea is not { } st || st.Width() <= 0 || st.Height() <= 0)
            return;
        lock (gate)
        {
            if (visibleArea is { } cur && cur.Left == st.Left && cur.Right == st.Right && cur.Bottom == st.Bottom)
                return;   // same layout: nothing to change
            visibleArea = new Rect(st);
        }
        Render();
    }

    static string Describe(Rect? r) => r is null ? "none" : $"{r.Left},{r.Top}–{r.Right},{r.Bottom}";

    /// <summary>Surface and area events go into the adapter log (Connect tab), to diagnose layouts on a head unit.</summary>
    public bool HasSurface
    {
        get { lock (gate) return container is not null; }
    }

    public void Note(string text)
    {
        // Also to logcat (adb logcat -s OdbDashboard), which works even if the session is missing.
        Android.Util.Log.Info("OdbDashboard", "Car screen: " + text + (session is null ? " (no session)" : ""));
        session?.Trace.Add(OdbDashboard.Diagnostics.TraceKind.Info, "Car screen: " + text);
    }

    // A tap on the car screen (touch head units): only the media buttons react, so a stray tap while
    // driving never changes the view. Full / Simple is the action-strip button.
    public void OnClick(float x, float y)
    {
        if (ShowFull || lastScale <= 0)
            return;
        var action = car.HitTest(new Microsoft.Maui.Graphics.PointF((x - lastArea.Left) / lastScale, (y - lastArea.Top) / lastScale));
        if (action is DashboardAction.MediaPrevious or DashboardAction.MediaPlayPause or DashboardAction.MediaNext)
            NowPlaying.Send(action);
    }

    public void OnScroll(float distanceX, float distanceY) { }
    public void OnFling(float velocityX, float velocityY) { }
    public void OnScale(float focusX, float focusY, float scaleFactor) { }

    public void Render()
    {
        lock (gate)
        {
            if (container?.Surface is not { IsValid: true } surface || session is null)
                return;

            Android.Graphics.Canvas? androidCanvas = null;
            try
            {
                androidCanvas = surface.LockHardwareCanvas();
                if (androidCanvas is null)
                    return;
                Draw(androidCanvas, container.Width, container.Height);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("OdbDashboard", $"Car surface draw failed: {ex}");
                if (drawFailures++ < 5)
                    Note($"draw failed: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
            }
            finally
            {
                if (androidCanvas is not null)
                {
                    try { surface.UnlockCanvasAndPost(androidCanvas); }
                    catch (Exception) { /* surface went away mid-frame */ }
                }
            }
        }
    }

    void Draw(Android.Graphics.Canvas androidCanvas, int width, int height)
    {
        // No glow on the car screen: blurred shadows are expensive to draw every frame and hardly
        // visible on a head unit.
        // Neon keeps a little glow (it is the look); its arcs blur once per arc, not per slice.
        var theme = AppDashboardTheme.Current with { Glow = AppDashboardTheme.Current.Style == DashboardStyle.Neon ? 0.6f : 0 };
        car.Theme = full.Theme = theme;
        var bg = theme.Background;
        androidCanvas.DrawColor(Android.Graphics.Color.Rgb((int)(bg.Red * 255), (int)(bg.Green * 255), (int)(bg.Blue * 255)));

        // Stay inside the area Android Auto leaves free (its rail sits on top of us). It also keeps a
        // band at the top free for the action strip even while the strip is hidden; the strip is now
        // one small button that shows only on touch, so that band is used too — otherwise a quarter
        // of the height stays empty and the dials are drawn small.
        var area = visibleArea is { } v && v.Width() > 0 && v.Height() > 0 ? new Rect(v) : new Rect(0, 0, width, height);
        if (area.Top > 0 && area.Top < height * 0.35f)
            area.Top = 0;
        if (area.Width() <= 0 || area.Height() <= 0)
            return;

        // Same layout space as the parked Car View: a virtual canvas 440 units tall.
        var scale = area.Height() / (area.Width() >= area.Height() ? 440f : 800f);
        // Scale the Android canvas itself: MAUI's PlatformCanvas.Scale only scales fonts and strokes
        // on Android, not positions, which drew the layout too big for the car's surface.
        androidCanvas.Save();
        androidCanvas.Translate(area.Left, area.Top);
        androidCanvas.Scale(scale, scale);
        canvas ??= new PlatformCanvas(context);
        canvas.Canvas = androidCanvas;

        var rect = new Microsoft.Maui.Graphics.RectF(0, 0, area.Width() / scale, area.Height() / scale);
        var state = session!.CurrentDashboardState();
        lastArea = new Rect(area);
        lastScale = scale;
        // The full dashboard only where it fits (full screen, wide); split screen always gets the car layout.
        if (ShowFull && rect.Width / rect.Height >= 1.6f)
        {
            full.State = state;
            full.ViewSize = rect.Size;
            full.Draw(canvas, rect);
            if (full.Needles.IsAnimating)
                ScheduleAnimationFrame();
        }
        else
        {
            car.State = state;
            car.ViewSize = rect.Size;
            car.Draw(canvas, rect);
            if (car.Needles.IsAnimating)
                ScheduleAnimationFrame();
        }
        androidCanvas.Restore();
    }

    /// <summary>Needle glide: about 12 extra frames a second, only until the needle reaches the reading.</summary>
    static readonly TimeSpan AnimationFrame = TimeSpan.FromMilliseconds(80);
    Timer? animationTimer;

    void ScheduleAnimationFrame()
    {
        animationTimer ??= new Timer(_ => Render());
        animationTimer.Change(AnimationFrame, Timeout.InfiniteTimeSpan);
    }
}
