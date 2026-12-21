using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace OdbDashboard.App;

/// <summary>
/// Foreground service of type connectedDevice: tells Android the app is actively talking to a
/// Bluetooth accessory (the OBD adapter), so polling continues with the screen off or Android Auto in
/// front. Type location is added while GPS speed runs (no adapter). Shows an ongoing notification
/// that opens the app.
/// </summary>
[Android.App.Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice | ForegroundService.TypeLocation)]
public class ObdForegroundService : Service
{
    const int NotificationId = 4217;
    const string ChannelId = "obd_live";

    /// <summary>
    /// Started with plain StartService, then promoted with StartForeground from OnStartCommand.
    /// StartForegroundService would promise Android a StartForeground call within seconds; if that
    /// call is then refused (background start, missing permission) or the service is stopped first
    /// (the link flapping while Android Auto connects), Android kills the whole app
    /// ("did not then call Service.startForeground"). A plain start can fail, but never crashes.
    /// </summary>
    public static void Start(Context context) => context.StartService(new Intent(context, typeof(ObdForegroundService)));

    public static void Stop(Context context) => context.StopService(new Intent(context, typeof(ObdForegroundService)));

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        try
        {
            var types = OdbDashboard.App.Services.BackgroundKeeper.ServiceTypes;
            if (types == 0)
            {
                StopSelf();
                return StartCommandResult.NotSticky;
            }
            EnsureChannel();
            var notification = BuildNotification(OdbDashboard.App.Services.BackgroundKeeper.GpsOnly);
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                StartForeground(NotificationId, notification, types);
            else
                StartForeground(NotificationId, notification);
        }
        catch (Exception ex)
        {
            // Android 14+ refuses a connectedDevice service without a granted Bluetooth permission, and
            // Android 12+ refuses one started from the background. Either way: no background mode this
            // time — never take the app down over it.
            Android.Util.Log.Warn("OdbDashboard", $"Foreground service refused: {ex}");
            OdbDashboard.App.Services.BackgroundKeeper.Note?.Invoke($"Background service refused by Android: {ex.GetType().Name}: {ex.Message}");
            OdbDashboard.App.Services.BackgroundKeeper.ServiceStopped();
            OdbDashboard.App.Services.CrashLog.Note($"Background service not started: {ex.GetType().Name}: {ex.Message}");
            StopSelf();
        }
        return StartCommandResult.NotSticky;
    }

    void EnsureChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;
        var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager?.GetNotificationChannel(ChannelId) is not null)
            return;
        var channel = new NotificationChannel(ChannelId, "Live car data", NotificationImportance.Low)
        {
            Description = "Shown while ODB Dashboard is reading your car through the OBD adapter."
        };
        manager?.CreateNotificationChannel(channel);
    }

    static ObdForegroundService? current;
    static string? lastPromotionState;
    static bool notedMissing;

    public override void OnCreate()
    {
        base.OnCreate();
        current = this;
    }

    public override void OnDestroy()
    {
        if (current == this)
            current = null;
        OdbDashboard.App.Services.BackgroundKeeper.ServiceStopped();
        base.OnDestroy();
    }

    /// <summary>
    /// Live values in the ongoing notification (speed, coolant, fuel, range). On Android 16+ it asks
    /// to be a Live Update: a status-bar chip, the lock screen and the always-on display.
    /// </summary>
    public static void UpdateLive(OdbDashboard.App.Services.LiveStatus? live)
    {
        if (current is not { } service)
        {
            if (!notedMissing)
            {
                notedMissing = true;
                OdbDashboard.App.Services.BackgroundKeeper.Note?.Invoke("Live update: not shown — the background service has not started yet");
            }
            return;
        }
        notedMissing = false;
        try
        {
            var manager = (NotificationManager?)service.GetSystemService(NotificationService);
            var notification = service.BuildNotification(OdbDashboard.App.Services.BackgroundKeeper.GpsOnly, live);
            manager?.Notify(NotificationId, notification);
            if (live is not null && OperatingSystem.IsAndroidVersionAtLeast(36) && manager is not null)
            {
                // Once per change: does the system let this app show live updates, and does the
                // notification qualify? Both must be true for the status-bar chip.
                var state = $"allowed={manager.CanPostPromotedNotifications()}, qualifies={notification.HasPromotableCharacteristics}";
                if (state != lastPromotionState)
                {
                    lastPromotionState = state;
                    OdbDashboard.App.Services.BackgroundKeeper.Note?.Invoke($"Live update (status-bar chip): {state}");
                }
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("OdbDashboard", $"Live notification not updated: {ex.Message}");
            if (lastPromotionState != "error")
            {
                lastPromotionState = "error";
                OdbDashboard.App.Services.BackgroundKeeper.Note?.Invoke($"Live update failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    Notification BuildNotification(bool gpsOnly, OdbDashboard.App.Services.LiveStatus? live = null)
    {
        var launch = PackageManager?.GetLaunchIntentForPackage(PackageName!);
        var pending = launch is null ? null : PendingIntent.GetActivity(this, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new Notification.Builder(this, ChannelId)
            .SetContentTitle(live?.Title ?? "ODB Dashboard")!
            .SetContentText(live?.Text ?? (gpsOnly ? "Showing speed from the phone's GPS (no adapter)" : "Reading live data from your car (read-only)"))!
            .SetSmallIcon(live?.Hot == true ? Android.Resource.Drawable.StatSysWarning : Android.Resource.Drawable.StatSysDataBluetooth)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetContentIntent(pending)!
            .SetCategory(Notification.CategoryService)!;
        if (live is null)
            return builder.Build()!;

        if (live.Hot)
            builder.SetColor(Android.Graphics.Color.Rgb(255, 59, 78));
        var percent = live.FuelFraction is { } f ? (int)Math.Round(Math.Clamp(f, 0, 1) * 100) : (int?)null;
        if (OperatingSystem.IsAndroidVersionAtLeast(36))
        {
            // Live Update: the chip text, and the request to be promoted (granted by the system when
            // the app holds POST_PROMOTED_NOTIFICATIONS and the user has not switched it off).
            builder.SetShortCriticalText(live.Chip);
            var extras = new Bundle();
            extras.PutBoolean("android.requestPromotedOngoing", true);
            builder.AddExtras(extras);
            if (percent is { } p)
                builder.SetStyle(new Notification.ProgressStyle().SetProgress(p));
        }
        else if (percent is { } p)
        {
            builder.SetProgress(100, p, false);
        }
        return builder.Build()!;
    }
}
