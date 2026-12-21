namespace OdbDashboard.App.Services;

/// <summary>
/// Speed from the phone's GPS, for driving without the OBD adapter (experiment). Runs only while the
/// owner turns it on (<see cref="ObdSession"/> decides: setting on, no adapter, a screen showing).
/// GPS is one of the costlier sensors, so it is never left running in the background on its own.
/// </summary>
public sealed class GpsSpeed
{
    /// <summary>Raised on the UI thread with each new reading (km/h), or null when the fix is lost.</summary>
    public event EventHandler? Changed;

    public bool Running { get; private set; }

    public double? SpeedKmh { get; private set; }

    DateTime lastFixUtc;
    Location? last;
    Timer? watchdog;

    /// <summary>No usable fix for this long (tunnel, car park) and the speed is dropped, not frozen.</summary>
    static readonly TimeSpan SignalLost = TimeSpan.FromSeconds(3);

    void CheckSignal()
    {
        if (!Running || SpeedKmh is null || DateTime.UtcNow - lastFixUtc < SignalLost)
            return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (SpeedKmh is null || DateTime.UtcNow - lastFixUtc < SignalLost)
                return;
            SpeedKmh = null;
            last = null;
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>A usable reading in the last few seconds.</summary>
    public bool HasFix => SpeedKmh is not null && DateTime.UtcNow - lastFixUtc < TimeSpan.FromSeconds(5);

    public static async Task<bool> HasPermission()
    {
        try { return await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted; }
        catch { return false; }
    }

    public static async Task<bool> RequestPermission()
    {
        try { return await Permissions.RequestAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted; }
        catch { return false; }
    }

    public async Task Start()
    {
        if (Running || !await HasPermission())
            return;
        try
        {
            Geolocation.Default.LocationChanged += OnLocation;
            Geolocation.Default.ListeningFailed += OnFailed;
            Running = await Geolocation.Default.StartListeningForegroundAsync(
                new GeolocationListeningRequest(GeolocationAccuracy.Best, TimeSpan.FromSeconds(1)));
        }
        catch (Exception ex)
        {
            CrashLog.Note($"GPS speed not started: {ex.Message}");
            Running = false;
        }
        if (!Running)
            Unhook();
        else
            watchdog ??= new Timer(_ => CheckSignal(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        if (!Running)
            return;
        try { Geolocation.Default.StopListeningForeground(); }
        catch { /* already stopped */ }
        Unhook();
        Running = false;
        SpeedKmh = null;
        last = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void Unhook()
    {
        watchdog?.Dispose();
        watchdog = null;
        Geolocation.Default.LocationChanged -= OnLocation;
        Geolocation.Default.ListeningFailed -= OnFailed;
    }

    void OnFailed(object? sender, GeolocationListeningFailedEventArgs e)
    {
        CrashLog.Note($"GPS speed stopped: {e.Error}");
        Unhook();
        Running = false;
        SpeedKmh = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnLocation(object? sender, GeolocationLocationChangedEventArgs e)
    {
        var loc = e.Location;
        if (loc.Accuracy is > 50)
            return;   // a poor fix (tunnel, car park): ignored; the watchdog drops the speed after 3 s
        double? kmh = loc.Speed is { } ms and >= 0 ? ms * 3.6 : null;
        if (kmh is null && last is not null)
        {
            // Some phones leave Speed empty: work it out from the distance between two fixes.
            var seconds = (loc.Timestamp - last.Timestamp).TotalSeconds;
            if (seconds is > 0.5 and < 10)
                kmh = Location.CalculateDistance(last, loc, DistanceUnits.Kilometers) / seconds * 3600;
        }
        last = loc;
        if (kmh is null)
            return;
        SpeedKmh = kmh < 2 ? 0 : kmh;   // GPS drifts a little when standing still
        lastFixUtc = DateTime.UtcNow;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
