using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Maui.Graphics.Platform;
using OdbDashboard.App.Services;
using OdbDashboard.App.ViewModels;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.App;

/// <summary>
/// The dashboard as a "car-ready" Android Auto app: a plain Activity listed in the Android Auto
/// launcher through the CAR_LAUNCHER category (the approach AABrowser uses). Unlike the Car App
/// Library screen it draws our own gauges at full frame rate, and it works when sideloaded once
/// Android Auto's developer setting "Unknown sources" is on. Needs Android 15+ on the phone; Android
/// Auto may limit it to when the car is parked.
///
/// Tap the screen to switch between the clean view and the full dashboard.
/// </summary>
[Activity(
    Name = "com.ckraheem.odbdashboard.CarDisplayActivity",
    Label = "ODB Car View",
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ResizeableActivity = true,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.Density | ConfigChanges.UiMode)]
#if !CAR_PLAY
// Same categories as AABrowser's entry activity: Android Auto lists it via CAR_LAUNCHER and treats it
// as a navigation/maps app; LAUNCHER also gives a phone icon ("ODB Car View") to preview it.
[IntentFilter([Intent.ActionMain], Categories =
[
    Intent.CategoryLauncher,
    Intent.CategoryDefault,
    "android.intent.category.CAR_LAUNCHER",
    "androidx.car.app.category.NAVIGATION",
    Intent.CategoryAppMaps
])]
#endif
[MetaData("distractionOptimized", Value = "true")]
[MetaData("android.max_aspect", Value = "5.0")]
public class CarDisplayActivity : Activity
{
    DashboardView? view;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        // Landscape on the phone only (its portrait layout came out tiny). On the car's display an
        // orientation request is not ignored as hoped: it shrank the dashboard into the top-left.
#pragma warning disable CA1422
        var display = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display : WindowManager?.DefaultDisplay;
#pragma warning restore CA1422
        if (display?.DisplayId == Android.Views.Display.DefaultDisplay)
            RequestedOrientation = ScreenOrientation.SensorLandscape;

        var session = IPlatformApplication.Current?.Services.GetService<ObdSession>();
        view = new DashboardView(this, session);
        SetContentView(view);

        // Opened from the car with the phone app closed: connect to the remembered adapter.
        if (session is { IsActive: false })
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await session.ConnectRemembered(); }
                catch { /* the dashboard's status line shows why */ }
            });
    }

    protected override void OnResume()
    {
        base.OnResume();
        IPlatformApplication.Current?.Services.GetService<ObdSession>()?.CarScreen(true);
    }

    protected override void OnPause()
    {
        IPlatformApplication.Current?.Services.GetService<ObdSession>()?.CarScreen(false);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        view?.Detach();
        base.OnDestroy();
    }

    /// <summary>Draws the shared dashboard drawables onto a native view, about ten times a second.</summary>
    sealed class DashboardView : Android.Views.View
    {
        static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(100);

        readonly ObdSession? session;
        readonly CleanDashboardDrawable clean = new() { Theme = AppDashboardTheme.Instance };
        readonly CarFullDrawable full = new() { Theme = AppDashboardTheme.Instance };
        PlatformCanvas? canvas;
        bool showFull;
        float scale;
        DateTime lastFrame;

        public DashboardView(Context context, ObdSession? session) : base(context)
        {
            this.session = session;
            SetBackgroundColor(Android.Graphics.Color.Rgb(7, 9, 13));
            if (session is not null)
            {
                session.SnapshotUpdated += OnSnapshot;
                session.PropertyChanged += OnSessionChanged;
            }
            NowPlaying.Changed += OnNowPlaying;
            Clickable = true;
            // A tap on a media button controls the player; anywhere else switches clean / full.
            Touch += (_, e) =>
            {
                if (e.Event?.Action != MotionEventActions.Up)
                {
                    e.Handled = e.Event?.Action == MotionEventActions.Down;
                    return;
                }
                e.Handled = true;
                var action = !showFull && scale > 0
                    ? clean.HitTest(new Microsoft.Maui.Graphics.PointF(e.Event.GetX() / scale, e.Event.GetY() / scale))
                    : DashboardAction.None;
                if (action is DashboardAction.MediaPrevious or DashboardAction.MediaPlayPause or DashboardAction.MediaNext)
                {
                    NowPlaying.Send(action);
                    return;
                }
                showFull = !showFull;
                Invalidate();
            };
        }

        void OnNowPlaying(object? sender, EventArgs e) => PostInvalidate();

        public void Detach()
        {
            NowPlaying.Changed -= OnNowPlaying;
            if (session is null)
                return;
            session.SnapshotUpdated -= OnSnapshot;
            session.PropertyChanged -= OnSessionChanged;
        }

        void OnSnapshot(object? sender, TelemetrySnapshot s)
        {
            var now = DateTime.UtcNow;
            if (now - lastFrame < FrameInterval)
                return;
            lastFrame = now;
            PostInvalidate();
        }

        void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => PostInvalidate();

        protected override void OnDraw(Android.Graphics.Canvas? androidCanvas)
        {
            base.OnDraw(androidCanvas);
            if (androidCanvas is null || session is null)
                return;

            // Scale from the view's real pixel size, not from display density: on Android Auto the
            // activity runs on the car's display, whose density has nothing to do with the phone's
            // (using the phone's density drew the dashboard into the top-left of the car screen).
            // Lay out on a virtual canvas 440 units tall (landscape), which every layout is tuned for.
            if (Width <= 0 || Height <= 0)
                return;
            scale = Height / (Width >= Height ? 440f : 800f);
            // Scale the Android canvas itself: MAUI's PlatformCanvas.Scale only scales fonts and
            // strokes on Android, not positions (layout and text then disagree in size).
            clean.Theme = full.Theme = AppDashboardTheme.Current;
            androidCanvas.Save();
            androidCanvas.Scale(scale, scale);
            canvas ??= new PlatformCanvas(Context);
            canvas.Canvas = androidCanvas;

            var rect = new Microsoft.Maui.Graphics.RectF(0, 0, Width / scale, Height / scale);
            var state = session.CurrentDashboardState();
            if (showFull)
            {
                full.State = state;
                full.ViewSize = rect.Size;
                full.Draw(canvas, rect);
            }
            else
            {
                clean.State = state;
                clean.ViewSize = rect.Size;
                clean.Draw(canvas, rect);
            }
            androidCanvas.Restore();
        }
    }
}
