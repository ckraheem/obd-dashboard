using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

public enum LinkState
{
    Disconnected,
    Connecting,
    Live,
    Demo,
    Lost
}

/// <summary>The track another app is playing (Spotify, YouTube Music…), read from Android's media sessions.</summary>
public sealed record NowPlayingInfo(string Title, string? Artist, string? Source, bool IsPlaying);

/// <summary>The manoeuvre a turn card shows when the navigation app gives no arrow image.</summary>
public enum TurnArrow
{
    Unknown,
    Straight,
    SlightLeft,
    Left,
    SharpLeft,
    SlightRight,
    Right,
    SharpRight,
    UTurn,
    Roundabout,
    Arrive
}

/// <summary>
/// The next turn from Google Maps or Waze while they navigate in the background, read from their
/// ongoing navigation notification: e.g. "250 m" / "Main Street" / "8:33 PM".
/// </summary>
public sealed record TurnInfo(string Primary, string? Secondary, string? Eta, string Source, TurnArrow Arrow)
{
    /// <summary>The navigation app's own manoeuvre arrow, when it supplies one (drawn white).</summary>
    public IImage? Icon { get; init; }

    /// <summary>A best guess at the manoeuvre from the instruction text.</summary>
    public static TurnArrow Guess(string? text)
    {
        var t = (text ?? "").ToLowerInvariant();
        if (t.Contains("u-turn") || t.Contains("u turn") || t.Contains("make a u")) return TurnArrow.UTurn;
        if (t.Contains("roundabout") || t.Contains("rotary") || t.Contains(" exit")) return TurnArrow.Roundabout;
        if (t.Contains("arrive") || t.Contains("destination") || t.Contains("you have arrived")) return TurnArrow.Arrive;
        if (t.Contains("sharp left")) return TurnArrow.SharpLeft;
        if (t.Contains("sharp right")) return TurnArrow.SharpRight;
        if (t.Contains("slight left") || t.Contains("keep left") || t.Contains("bear left")) return TurnArrow.SlightLeft;
        if (t.Contains("slight right") || t.Contains("keep right") || t.Contains("bear right")) return TurnArrow.SlightRight;
        if (t.Contains("left")) return TurnArrow.Left;
        if (t.Contains("right")) return TurnArrow.Right;
        if (t.Contains("continue") || t.Contains("straight") || t.Contains("head ")) return TurnArrow.Straight;
        return TurnArrow.Unknown;
    }
}

/// <summary>Something the driver can tap on a dashboard.</summary>
public enum DashboardAction
{
    None,
    MediaPrevious,
    MediaPlayPause,
    MediaNext,
    Exit,
    SetFuel,
    SetOdometer,
    CycleStyle,
    /// <summary>Reconnect to the adapter used before (shown while not connected).</summary>
    Connect
}

/// <summary>Something the driver must notice now (engine running hot): a red banner on every dashboard.</summary>
public sealed record DashboardAlert(string Title, string Detail);

/// <summary>Everything a dashboard frame draws. Swap the instance and invalidate to redraw.</summary>

public sealed record DashboardState
{
    public required MetricCatalog Catalog { get; init; }
    public TelemetrySnapshot Snapshot { get; init; } = TelemetrySnapshot.Empty;
    public MetricHistory? History { get; init; }

    public LinkState Link { get; init; } = LinkState.Disconnected;
    public string? AdapterName { get; init; }
    public string? ProtocolLabel { get; init; }

    public bool MilOn { get; init; }
    public int TroubleCodeCount { get; init; }

    /// <summary>Car-reported or estimated odometer (entered reading + measured distance).</summary>
    public double? OdometerKm { get; init; }

    /// <summary>Now playing, when the driver allowed it and something is playing or paused.</summary>
    public NowPlayingInfo? NowPlaying { get; init; }

    /// <summary>Next turn from a navigation app running in the background, when there is one.</summary>
    public TurnInfo? Turn { get; init; }

    /// <summary>
    /// A known adapter can be connected from the dashboard itself: name of the remembered adapter,
    /// set while not connected (null otherwise, and on a phone that is a second screen).
    /// </summary>
    public string? ConnectTarget { get; init; }

    /// <summary>An active warning (e.g. coolant above the driver's limit), shown as a banner.</summary>
    public DashboardAlert? Alert { get; init; }

    /// <summary>True when the fuel level is the app's estimate (car has no fuel-level PID).</summary>
    public bool FuelEstimated { get; init; }

    /// <summary>
    /// No adapter connected and the phone's GPS supplies the speed (experiment): dashboards show one
    /// big speedometer. <see cref="Snapshot"/> then holds only <see cref="MetricId.VehicleSpeed"/>.
    /// </summary>
    public bool GpsMode { get; init; }

    /// <summary>In GPS mode: a usable fix has arrived recently.</summary>
    public bool GpsHasFix { get; init; }

    /// <summary>Wall-clock time shown in the status bar (injected so screenshots are deterministic).</summary>
    public DateTimeOffset Clock { get; init; } = DateTimeOffset.Now;

    public double? this[MetricId id] => Snapshot[id];

    /// <summary>"Now" for charts: the snapshot's own timestamp, so frames are reproducible.</summary>
    public DateTimeOffset Now => Snapshot.Timestamp == DateTimeOffset.MinValue ? Clock : Snapshot.Timestamp;

    /// <summary>Samples from the last <paramref name="window"/> (default 60 s), oldest first.</summary>
    public IReadOnlyList<MetricSample> Samples(MetricId id, TimeSpan? window = null) =>
        History?.GetSamples(id, Now - (window ?? TimeSpan.FromSeconds(60))) ?? [];

    /// <summary>Values from the last <paramref name="window"/> — for tile sparklines.</summary>
    public IReadOnlyList<double> Recent(MetricId id, TimeSpan? window = null) =>
        Samples(id, window).Select(x => x.Value).ToArray();
}
