using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

/// <summary>
/// Keeps the connection alive when the app is not in front (phone locked, Android Auto showing).
/// On Android this runs a foreground service of type "connectedDevice" (and "location" for GPS speed) with an ongoing notification;
/// elsewhere it does nothing.
/// </summary>
/// <summary>
/// What the ongoing notification shows while driving. <paramref name="Chip"/> is the few characters
/// for the Android 16+ status-bar chip; <paramref name="FuelFraction"/> draws the fuel bar.
/// </summary>
public sealed record LiveStatus(string Title, string Text, string Chip, double? FuelFraction, bool Hot);

public static partial class BackgroundKeeper
{
    /// <summary>Live values for the ongoing notification; null puts the plain text back.</summary>
    public static void Live(LiveStatus? status) => OnLive(status);

    static partial void OnLive(LiveStatus? status);

    /// <summary>Where diagnostic lines go (the adapter log on the Connect tab).</summary>
    public static Action<string>? Note { get; set; }

    /// <summary>Opens the system screen where live updates (status-bar chip) are allowed for this app.</summary>
    public static void OpenLiveUpdateSettings() => OnOpenLiveUpdateSettings();

    static partial void OnOpenLiveUpdateSettings();

    /// <summary>The service went away (refused by Android or destroyed): the next update starts it again.</summary>
    public static void ServiceStopped() => OnServiceStopped();

    static partial void OnServiceStopped();

    /// <summary>Demo mode never needs it: the emulator runs inside the app.</summary>
    public static void Update(LinkState link, bool isDemo) => OnLinkChanged(isDemo ? LinkState.Disconnected : link);

    /// <summary>GPS speed is running (no adapter): keep it alive with a location-type service.</summary>
    public static void SetGps(bool on) => OnGpsChanged(on);

    static partial void OnLinkChanged(LinkState link);
    static partial void OnGpsChanged(bool on);
}
