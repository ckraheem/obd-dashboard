using Android.Content.PM;
using OdbDashboard.Graphics;
using AndroidX.Core.Content;
using ServiceType = Android.Content.PM.ForegroundService;

namespace OdbDashboard.App.Services;

public static partial class BackgroundKeeper
{
    static bool running;
    static bool askedForNotifications;
    static Timer? stopTimer;
    static bool adapterWanted;
    static bool gpsWanted;
    static ServiceType startedTypes;

    static partial void OnLinkChanged(LinkState link)
    {
        adapterWanted = link is LinkState.Live or LinkState.Connecting or LinkState.Lost;
        Apply();
    }

    static partial void OnGpsChanged(bool on)
    {
        gpsWanted = on;
        Apply();
    }

    static bool notedNotRunning;

    static partial void OnServiceStopped()
    {
        running = false;
        startedTypes = 0;
    }

    static partial void OnLive(LiveStatus? status)
    {
        if (running)
        {
            ObdForegroundService.UpdateLive(status);
            return;
        }
        if (!notedNotRunning)
        {
            notedNotRunning = true;
            Note?.Invoke("Live update: not shown — the background service is not running (Android refused to start it, or it stopped)");
        }
    }

    static partial void OnOpenLiveUpdateSettings()
    {
        var context = Android.App.Application.Context;
        var package = context.PackageName;
        // Android 16+: the per-app "live updates" switch; older or missing: the app's notification settings.
        foreach (var action in new[] { "android.settings.APP_NOTIFICATION_PROMOTION_SETTINGS", "android.settings.APP_NOTIFICATION_SETTINGS" })
        {
            try
            {
                var intent = new Android.Content.Intent(action);
                intent.PutExtra("android.provider.extra.APP_PACKAGE", package);
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                context.StartActivity(intent);
                return;
            }
            catch (Android.Content.ActivityNotFoundException) { }
        }
    }

    static bool Granted(string permission) =>
        ContextCompat.CheckSelfPermission(Android.App.Application.Context, permission) == Permission.Granted;

    /// <summary>
    /// What the service may run as now. Android 14+ refuses a "connected device" service without
    /// Bluetooth permission and a "location" one without location permission.
    /// </summary>
    internal static ServiceType ServiceTypes
    {
        get
        {
            ServiceType types = 0;
            if (adapterWanted && (!OperatingSystem.IsAndroidVersionAtLeast(31) || Granted(Android.Manifest.Permission.BluetoothConnect)))
                types |= ServiceType.TypeConnectedDevice;
            if (gpsWanted && (Granted(Android.Manifest.Permission.AccessFineLocation) || Granted(Android.Manifest.Permission.AccessCoarseLocation)))
                types |= ServiceType.TypeLocation;
            return types;
        }
    }

    internal static bool GpsOnly => gpsWanted && !adapterWanted;

    static void Apply()
    {
        var context = Android.App.Application.Context;
        var types = ServiceTypes;
        try
        {
            if (types != 0)
            {
                stopTimer?.Dispose();   // still needed: cancel a pending stop
                stopTimer = null;
                if (!running || types != startedTypes)
                {
                    AskForNotificationsOnce();
                    ObdForegroundService.Start(context);   // again when the type changes: it re-promotes itself
                    running = true;
                    notedNotRunning = false;
                    startedTypes = types;
                    Note?.Invoke($"Background service started ({types})");
                }
            }
            else if (running && stopTimer is null)
            {
                // Stop only after 20 s without a connection: reconnects (and Android Auto starting
                // the session) pass through "not connected" for a moment, and stopping a service
                // that is just starting is what Android punishes.
                stopTimer = new Timer(_ => MainThread.BeginInvokeOnMainThread(() =>
                {
                    stopTimer?.Dispose();
                    stopTimer = null;
                    if (!running || ServiceTypes != 0)
                        return;
                    try { ObdForegroundService.Stop(context); } catch { }
                    running = false;
                    startedTypes = 0;
                }), null, TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan);
            }
        }
        catch (Exception ex)
        {
            // Android 12+ refuses to start a foreground service from the background; the next
            // state change made while the app is visible will start it.
            Android.Util.Log.Warn("OdbDashboard", $"Foreground service not started: {ex.Message}");
            Note?.Invoke($"Background service not started: {ex.GetType().Name}: {ex.Message}");
            running = false;
        }
    }

    static void AskForNotificationsOnce()
    {
        if (askedForNotifications || !OperatingSystem.IsAndroidVersionAtLeast(33))
            return;
        askedForNotifications = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { await Permissions.RequestAsync<Permissions.PostNotifications>(); }
            catch { /* without it the service still runs; only the notification is hidden */ }
        });
    }
}
