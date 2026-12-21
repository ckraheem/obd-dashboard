using Android.Content;
using Android.Media;
using Android.Media.Session;
using Android.Service.Notification;
using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

public static partial class NowPlaying
{
    static readonly Dictionary<string, string?> appNames = [];

    static readonly Dictionary<string, string> KnownPlayers = new()
    {
        ["com.spotify.music"] = "Spotify",
        ["com.google.android.apps.youtube.music"] = "YouTube Music",
        ["com.google.android.youtube"] = "YouTube",
        ["com.apple.android.music"] = "Apple Music",
        ["com.anghami"] = "Anghami",
        ["com.amazon.mp3"] = "Amazon Music",
        ["deezer.android.app"] = "Deezer",
        ["com.soundcloud.android"] = "SoundCloud",
        ["com.jio.media.jiobeats"] = "JioSaavn",
        ["com.gaana"] = "Gaana",
        ["com.audible.application"] = "Audible",
        ["com.google.android.apps.podcasts"] = "Podcasts"
    };

    static Context Context => Android.App.Application.Context;

    static ComponentName Listener => new(Context, Java.Lang.Class.FromType(typeof(MediaNotificationListener)));

    static partial void CheckAccess(ref bool granted)
    {
        var enabled = Android.Provider.Settings.Secure.GetString(Context.ContentResolver, "enabled_notification_listeners");
        granted = enabled?.Contains(Context.PackageName ?? "\0", StringComparison.Ordinal) == true;
    }

    static MediaController? Controller()
    {
        if (!HasAccess)
            return null;
        if (Context.GetSystemService(Context.MediaSessionService) is not MediaSessionManager manager)
            return null;
        var sessions = manager.GetActiveSessions(Listener);
        if (sessions is null || sessions.Count == 0)
            return null;
        // The one playing, else the most recent (first) one.
        return sessions.FirstOrDefault(c => c.PlaybackState?.State == PlaybackStateCode.Playing) ?? sessions[0];
    }

    static partial void Read(ref NowPlayingInfo? info)
    {
        var controller = Controller();
        var metadata = controller?.Metadata;
        var title = metadata?.GetString(MediaMetadata.MetadataKeyTitle) ?? metadata?.GetString(MediaMetadata.MetadataKeyDisplayTitle);
        if (controller is null || string.IsNullOrWhiteSpace(title))
            return;
        var artist = metadata!.GetString(MediaMetadata.MetadataKeyArtist) ?? metadata.GetString(MediaMetadata.MetadataKeyAlbumArtist);
        info = new NowPlayingInfo(title.Trim(), artist?.Trim(), AppName(controller.PackageName),
            controller.PlaybackState?.State == PlaybackStateCode.Playing);
    }

    static string? AppName(string? package)
    {
        if (package is null)
            return null;
        lock (appNames)
        {
            if (appNames.TryGetValue(package, out var name))
                return name;
            try
            {
                var pm = Context.PackageManager!;
                name = pm.GetApplicationLabel(pm.GetApplicationInfo(package, 0))?.ToString();
            }
            catch { name = null; }
            // Android 11+ hides other apps unless declared in <queries>; fall back to a friendly name.
            if (string.IsNullOrWhiteSpace(name) || name == package)
                name = KnownPlayers.GetValueOrDefault(package);
            appNames[package] = name!;
            return name;
        }
    }

    static partial void Control(DashboardAction action)
    {
        var controller = Controller();
        var controls = controller?.GetTransportControls();
        if (controls is null)
            return;
        switch (action)
        {
            case DashboardAction.MediaPlayPause when controller!.PlaybackState?.State == PlaybackStateCode.Playing:
                controls.Pause();
                break;
            case DashboardAction.MediaPlayPause:
                controls.Play();
                break;
            case DashboardAction.MediaNext:
                controls.SkipToNext();
                break;
            case DashboardAction.MediaPrevious:
                controls.SkipToPrevious();
                break;
        }
    }

    static partial void OpenSettings()
    {
        var intent = new Intent(Android.Provider.Settings.ActionNotificationListenerSettings);
        intent.AddFlags(ActivityFlags.NewTask);
        Context.StartActivity(intent);
    }
}

/// <summary>
/// Notification access lets the app see which media sessions are active (now playing). Of the
/// notifications themselves it reads only one kind: the ongoing navigation notification of Google
/// Maps or Waze, for the next-turn card on the car screen. Nothing is stored or sent anywhere.
/// </summary>
[Android.App.Service(Name = "com.ckraheem.odbdashboard.MediaNotificationListener", Label = "ODB Dashboard now playing",
    Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE", Exported = true)]
[Android.App.IntentFilter(["android.service.notification.NotificationListenerService"])]
public class MediaNotificationListener : NotificationListenerService
{
    static readonly Dictionary<string, string> NavigationApps = new()
    {
        ["com.google.android.apps.maps"] = "Google Maps",
        ["com.google.android.apps.mapslite"] = "Google Maps Go",
        ["com.waze"] = "Waze",
    };

    string? currentKey;
    int logged;

    int seen;

    public override void OnListenerDisconnected()
    {
        base.OnListenerDisconnected();
        Log("Notification listener disconnected");
    }

    public override void OnListenerConnected()
    {
        base.OnListenerConnected();
        if (!TurnByTurn.Enabled)
            return;
        Log("Notification listener connected");
        try
        {
            foreach (var sbn in GetActiveNotifications() ?? [])
                OnNotificationPosted(sbn);
        }
        catch { /* not allowed yet */ }
    }

    public override void OnNotificationPosted(StatusBarNotification? sbn)
    {
        if (!TurnByTurn.Enabled || sbn?.PackageName is not { } package || !NavigationApps.TryGetValue(package, out var source))
            return;
        var n = sbn.Notification;
        if (n is null)
            return;
        // Diagnostics: the first notifications from a navigation app, whatever they are, so the log
        // shows whether Maps / Waze post anything to the phone while they run on Android Auto.
        if (seen++ < 6)
        {
            var x = n.Extras;
            Log($"{source} notification: ongoing={(n.Flags & Android.App.NotificationFlags.OngoingEvent) != 0} category={n.Category ?? "-"} " +
                $"title=\"{x?.GetCharSequence(Android.App.Notification.ExtraTitle)}\" text=\"{x?.GetCharSequence(Android.App.Notification.ExtraText)}\"");
        }
        // Only the turn-by-turn notification. Waze also keeps an ongoing "Running. Tap to open."
        // notification while it is not routing: that one has no navigation category and no distance.
        var isNavigation = n.Category == Android.App.Notification.CategoryNavigation
            || LooksLikeDistance(n.Extras?.GetCharSequence(Android.App.Notification.ExtraTitle)?.ToString());
        if (!isNavigation)
        {
            if (currentKey == sbn.Key)
            {
                currentKey = null;
                TurnByTurn.Update(null);   // the route ended but the app's notification stayed
            }
            return;
        }
        try
        {
            var extras = n.Extras;
            var title = extras?.GetCharSequence(Android.App.Notification.ExtraTitle)?.ToString()?.Trim();
            var text = extras?.GetCharSequence(Android.App.Notification.ExtraText)?.ToString()?.Trim();
            var sub = extras?.GetCharSequence(Android.App.Notification.ExtraSubText)?.ToString()?.Trim();
            var big = extras?.GetCharSequence(Android.App.Notification.ExtraBigText)?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(text))
                return;
            if (logged++ < 4)
                Log($"{source} turn: title=\"{title}\" text=\"{text}\" sub=\"{sub}\" big=\"{big}\"");

            var primary = string.IsNullOrWhiteSpace(title) ? text! : title!;
            var secondary = string.IsNullOrWhiteSpace(title) ? null : (string.IsNullOrWhiteSpace(text) ? big : text);
            var turn = new TurnInfo(primary, secondary, sub, source, TurnInfo.Guess($"{title} {text} {big}"))
            {
                Icon = ArrowImage(n)
            };
            currentKey = sbn.Key;
            TurnByTurn.Update(turn);
        }
        catch (Exception ex)
        {
            Log($"Turn notification not read: {ex.Message}");
        }
    }

    public override void OnNotificationRemoved(StatusBarNotification? sbn)
    {
        if (sbn?.Key is { } key && key == currentKey)
        {
            currentKey = null;
            TurnByTurn.Update(null);
        }
    }

    /// <summary>"70 m", "1.2 km", "500 ft", "0.3 mi" — the distance a turn notification leads with.</summary>
    static bool LooksLikeDistance(string? text) =>
        text is not null && System.Text.RegularExpressions.Regex.IsMatch(text.Trim(), @"^\d+([.,]\d+)?\s*(m|km|ft|mi|yd)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The app's manoeuvre arrow (the notification's large icon), recoloured white through its alpha
    /// so it shows on the dark dashboard whatever colour the app drew it in.
    /// </summary>
    Microsoft.Maui.Graphics.IImage? ArrowImage(Android.App.Notification n)
    {
        try
        {
            var drawable = n.GetLargeIcon()?.LoadDrawable(this);
            if (drawable is null || drawable.IntrinsicWidth <= 0 || drawable.IntrinsicHeight <= 0)
                return null;
            var size = Math.Min(256, Math.Max(drawable.IntrinsicWidth, drawable.IntrinsicHeight));
            var bitmap = Android.Graphics.Bitmap.CreateBitmap(size, size, Android.Graphics.Bitmap.Config.Argb8888!)!;
            using (var c = new Android.Graphics.Canvas(bitmap))
            {
                drawable.SetBounds(0, 0, size, size);
                drawable.Draw(c);
            }
            if (!bitmap.HasAlpha)
                return null;   // an opaque picture would turn into a white square: draw our own arrow instead
            var white = Android.Graphics.Bitmap.CreateBitmap(size, size, Android.Graphics.Bitmap.Config.Argb8888!)!;
            using (var c = new Android.Graphics.Canvas(white))
            using (var paint = new Android.Graphics.Paint())
            {
                paint.SetColorFilter(new Android.Graphics.PorterDuffColorFilter(Android.Graphics.Color.White, Android.Graphics.PorterDuff.Mode.SrcIn!));
                c.DrawBitmap(bitmap, 0, 0, paint);
            }
            bitmap.Recycle();
            return new Microsoft.Maui.Graphics.Platform.PlatformImage(white);
        }
        catch
        {
            return null;
        }
    }

    static void Log(string text)
    {
        try
        {
            IPlatformApplication.Current?.Services.GetService<ObdSession>()?.Trace.Add(OdbDashboard.Diagnostics.TraceKind.Info, text);
        }
        catch { }
    }
}
