using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

/// <summary>
/// What another app (Spotify, YouTube Music, Anghami…) is playing, for the dashboard's now-playing card,
/// plus play / pause / skip. On Android it reads the system's media sessions, which needs the driver
/// to allow "notification access" once. The only notifications read are Google Maps / Waze turn-by-turn
/// ones (see TurnByTurn). Elsewhere it is empty.
/// </summary>
public static partial class NowPlaying
{
    static NowPlayingInfo? current;
    static Timer? timer;

    public static NowPlayingInfo? Current => current;

    public static event EventHandler? Changed;

    /// <summary>True when the platform can do it at all.</summary>
    public static bool IsSupported => OperatingSystem.IsAndroid();

    /// <summary>True once the driver has allowed notification access.</summary>
    public static bool HasAccess
    {
        get
        {
            var granted = false;
            CheckAccess(ref granted);
            return granted;
        }
    }

    /// <summary>Checks every 1.5 s; cheap (one system call), and only while the app is running.</summary>
    public static void Start()
    {
        if (!IsSupported || timer is not null)
            return;
        timer = new Timer(_ => Refresh(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1.5));
    }

    public static void Refresh()
    {
        NowPlayingInfo? info = null;
        try { Read(ref info); }
        catch { info = null; }
        if (info != current)
        {
            current = info;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    public static void Send(DashboardAction action)
    {
        try { Control(action); }
        catch { /* the player went away */ }
        // Reflect the change straight away rather than on the next tick.
        Task.Delay(250).ContinueWith(_ => Refresh());
    }

    public static void OpenAccessSettings()
    {
        try { OpenSettings(); }
        catch { }
    }

    static partial void CheckAccess(ref bool granted);
    static partial void Read(ref NowPlayingInfo? info);
    static partial void Control(DashboardAction action);
    static partial void OpenSettings();
}
