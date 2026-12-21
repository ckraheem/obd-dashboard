using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using OdbDashboard.Adapters;
using OdbDashboard.Diagnostics;
using OdbDashboard.Graphics;
using OdbDashboard.Safety;
using OdbDashboard.Simulation;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd;
using Shiny.Obd.Ble;
#if ANDROID
using Shiny.Bluetooth;
using Shiny.Obd.Bluetooth;
#endif

namespace OdbDashboard.App.Services;

/// <summary>
/// Owns the one connection to the adapter: connects (trying each BLE layout the adapter profile
/// lists), discovers the car, polls it, reconnects with back-off when the adapter goes quiet, and
/// lends the bus out exclusively for one-shot diagnostic reads.
/// </summary>
public sealed partial class ObdSession : ObservableObject
{
    static readonly TimeSpan CycleFloor = TimeSpan.FromMilliseconds(150);

    /// <summary>Poll interval while no screen shows live data (phone in a pocket, Android Auto closed).</summary>
    static readonly TimeSpan BackgroundCycleFloor = TimeSpan.FromSeconds(1);

    /// <summary>After this long without the car (engine off, adapter asleep, out of range) stop retrying.</summary>
    static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Sooner when the adapter itself never answered since this session started (not plugged in,
    /// switched off, out of range): auto-connect from the app or Android Auto should not page it
    /// over Bluetooth for 10 minutes. A drop in the middle of a drive still gets the full 10.
    /// </summary>
    static readonly TimeSpan GiveUpNeverReached = TimeSpan.FromMinutes(2);

    bool phoneVisible = true;
    int carScreens;

    /// <summary>The phone app is in front (set from the window's resume / stop).</summary>
    public void SetPhoneVisible(bool visible)
    {
        phoneVisible = visible;
        UpdateGps();
    }

    /// <summary>A car screen (Android Auto surface or Car View) appeared / went away.</summary>
    public void CarScreen(bool shown)
    {
        if (shown) Interlocked.Increment(ref carScreens);
        else if (Interlocked.Decrement(ref carScreens) < 0) Interlocked.Exchange(ref carScreens, 0);
        UpdateGps();
    }

    // ── GPS speed without the adapter (experiment) ───────────────────────────

    readonly GpsSpeed gps = new();
    TelemetrySnapshot gpsSnapshot = TelemetrySnapshot.Empty;
    long gpsCycle;

    /// <summary>
    /// The dashboards show one GPS speedometer: the setting is on, GPS is running and there is no
    /// adapter. While a connection only dropped for a moment (Lost) it waits for a real fix first,
    /// so the layout does not flick to GPS and back.
    /// </summary>
    public bool GpsMode => gps.Running && Link switch
    {
        LinkState.Disconnected or LinkState.Connecting => true,
        LinkState.Lost => gps.HasFix,
        _ => false
    };

    public bool GpsSpeedFallback => settings.GpsSpeedFallback;

    public void SetGpsSpeedFallback(bool on)
    {
        settings.GpsSpeedFallback = on;
        UpdateGps();
    }

    /// <summary>GPS runs only when it is wanted and someone can see it — never alone in a pocket.</summary>
    void UpdateGps() => OnUi(async () =>
    {
        try
        {
            var want = settings.GpsSpeedFallback && Link is not (LinkState.Live or LinkState.Demo)
                && (phoneVisible || Volatile.Read(ref carScreens) > 0);
            if (want && !gps.Running)
                await gps.Start();
            else if (!want && gps.Running)
                gps.Stop();
            BackgroundKeeper.SetGps(gps.Running);
        }
        catch (Exception ex) { log.LogDebug(ex, "GPS update failed"); }
    });

    void OnGps(object? sender, EventArgs e)
    {
        gpsSnapshot = gps.SpeedKmh is { } v
            ? new TelemetrySnapshot(DateTimeOffset.Now, ++gpsCycle, new Dictionary<MetricId, double> { [MetricId.VehicleSpeed] = v }, TripSummary.Empty, null)
            : TelemetrySnapshot.Empty;
        OnPropertyChanged(nameof(GpsMode));
        if (GpsMode)
            SnapshotUpdated?.Invoke(this, gpsSnapshot);
    }

    /// <summary>
    /// Fast polling only while someone can see it. In the background the trip computer still gets a
    /// reading every second (distance and fuel stay accurate), at a fraction of the Bluetooth traffic.
    /// </summary>
    TimeSpan CurrentCycleFloor => phoneVisible ? CycleFloor
        : Volatile.Read(ref carScreens) > 0 ? CarScreenCycleFloor
        : BackgroundCycleFloor;

    /// <summary>The car screen redraws at most 5×/s, so reading faster than ~4×/s is wasted Bluetooth.</summary>
    static readonly TimeSpan CarScreenCycleFloor = TimeSpan.FromMilliseconds(250);

    readonly AppSettings settings;
    readonly AdapterScanner scanner;
    readonly IServiceProvider services;
    readonly ILoggerFactory loggers;
    readonly ILogger log;
    readonly SemaphoreSlim busGate = new(1, 1);

    CancellationTokenSource? runCts;

    /// <summary>
    /// Set when the car stayed silent on the pinned protocol: the next attempt drops the pin and lets
    /// the adapter search (ATSP0), which can take 5–10 s on the first command — hence the long timeouts.
    /// </summary>
    bool searchProtocolNext;
    Task? runTask;
    ObdConnection? connection;

    /// <summary>
    /// What every screen talks through: the connection behind the read-only guard. Only reads (and,
    /// if the user enabled it, mode 04 clear codes) get past it.
    /// </summary>
    IObdConnection? bus;
    DemoAdapter? demo;

    // ── Trip ─────────────────────────────────────────────────────────────────
    // Owned here, not by the poller, so a Bluetooth dropout does not reset the trip in progress.
    static readonly TimeSpan EngineOffEndsTrip = TimeSpan.FromMinutes(3);
    static readonly TimeSpan DropoutEndsTrip = TimeSpan.FromMinutes(10);
    TripComputer trip = new();
    DateTimeOffset? tripStarted;
    DateTimeOffset? engineOffSince;
    DateTimeOffset? lostAt;
    bool tripIsDemo;

    public TripLog Trips { get; }

    /// <summary>The trip in progress.</summary>
    public TripSummary CurrentTrip => trip.Summary;

    /// <summary>Odometer reported by the car (PID A6), else the entered reading plus measured distance.</summary>
    public double? OdometerKm => Latest[MetricId.Odometer] ?? Trips.EstimatedOdometerKm(tripIsDemo ? 0 : trip.Summary.DistanceKm);

    /// <summary>Saves the trip in progress (if long enough) and starts a new one.</summary>
    public void EndTrip()
    {
        if (tripStarted is { } started && !tripIsDemo)
            Trips.Add(TripRecord.From(trip.Summary, started, DateTimeOffset.Now));
        trip.Reset();
        tripStarted = null;
        engineOffSince = null;
    }

    void TrackTrip(TelemetrySnapshot snapshot, bool isDemo)
    {
        var now = DateTimeOffset.Now;
        if (tripStarted is null && snapshot.EngineRunning)
        {
            tripStarted = now;
            tripIsDemo = isDemo;
        }

        if (snapshot.EngineRunning)
        {
            engineOffSince = null;
        }
        else if (tripStarted is not null)
        {
            engineOffSince ??= now;
            if (now - engineOffSince > EngineOffEndsTrip)
                EndTrip();
        }
    }

    public ObdSession(AppSettings settings, AdapterScanner scanner, IServiceProvider services, ILoggerFactory loggers, TripLog trips)
    {
        Trips = trips;
        if (CrashLog.Take() is { } previous)
            Trace.Add(TraceKind.Error, "The app closed unexpectedly last time:\n" + previous);
        this.settings = settings;
        this.scanner = scanner;
        this.services = services;
        this.loggers = loggers;
        log = loggers.CreateLogger<ObdSession>();
        vehicle = Resolve(VehicleProfileCatalog.Find(settings.VehicleProfileId) ?? VehicleProfileCatalog.Default);
        adapterProfile = AdapterCatalog.Find(settings.AdapterProfileId) ?? AdapterCatalog.Default;
        catalog = new MetricCatalog(vehicle);
        Services.NowPlaying.Start();
        gps.Changed += OnGps;
        BackgroundKeeper.Note = text => Trace.Add(TraceKind.Info, text);
        // Here rather than in App: Android Auto can start the car screen without the phone UI.
        ViewModels.AppDashboardTheme.Apply(settings.DashboardStyle, settings.GaugeFace);
    }

    [ObservableProperty] LinkState link = LinkState.Disconnected;
    [ObservableProperty] string statusText = "Not connected";
    [ObservableProperty] string? adapterName;
    [ObservableProperty] string? protocolLabel;
    [ObservableProperty] VehicleProfile vehicle;
    [ObservableProperty] AdapterProfile adapterProfile;
    [ObservableProperty] MetricCatalog catalog;
    [ObservableProperty] TelemetrySnapshot latest = TelemetrySnapshot.Empty;
    [ObservableProperty] VehicleCapabilities capabilities = VehicleCapabilities.None;
    [ObservableProperty] VehicleHealthReport? lastHealthReport;
    [ObservableProperty] int troubleCodeCount;
    [ObservableProperty] bool milOn;

    public TelemetryPoller? Poller { get; private set; }

    bool readAllMetrics;

    /// <summary>
    /// On while the Live tab is open: every supported value is read. Off: only what the dashboards
    /// need, so speed and rpm update faster and the adapter has less traffic.
    /// </summary>
    public bool ReadAllMetrics
    {
        get => readAllMetrics;
        set
        {
            readAllMetrics = value;
            if (Poller is { } p)
                p.ReadAllMetrics = value;
        }
    }

    /// <summary>Raw adapter conversation, shown (and copyable) on the Connect tab.</summary>
    public AdapterTrace Trace { get; } = new();

    /// <summary>
    /// Every transport is wrapped: the tracer records the raw adapter text (so the log shows what the
    /// car really said), then the filter cleans multi-module replies before the parser sees them.
    /// </summary>
    IObdTransport Traced(IObdTransport transport) => new MultiEcuResponseFilter(new TracingObdTransport(transport, Trace));

    public bool IsActive => runTask is { IsCompleted: false } || IsDisplayMode;

    /// <summary>The adapter used before, by name (null when none is remembered).</summary>
    public string? RememberedAdapterName => settings.RememberedAdapterId is null ? null : settings.RememberedAdapterName ?? "your adapter";

    /// <summary>A Connect button belongs on the dashboards: an adapter is remembered and nothing is connected or connecting.</summary>
    public bool CanConnectFromDashboard =>
        settings.RememberedAdapterId is not null && !IsDisplayMode && Link is LinkState.Disconnected or LinkState.Lost;

    /// <summary>Raised on a background thread after every poll cycle.</summary>
    public event EventHandler<TelemetrySnapshot>? SnapshotUpdated;

    public DashboardState CurrentDashboardState() => IsDisplayMode && remoteState is { } remote
        ? remote with { Catalog = Catalog, Clock = DateTimeOffset.Now }
        : LocalDashboardState();

    DashboardState LocalDashboardState() => new()
    {
        Catalog = Catalog,
        Snapshot = GpsMode ? gpsSnapshot : Latest,
        GpsMode = GpsMode,
        GpsHasFix = gps.HasFix,
        History = Poller?.History,
        Link = Link,
        AdapterName = AdapterName,
        ProtocolLabel = ProtocolLabel,
        MilOn = MilOn,
        TroubleCodeCount = TroubleCodeCount,
        OdometerKm = OdometerKm,
        NowPlaying = Services.NowPlaying.Current,
        Alert = GpsMode ? null : ActiveAlert,
        ConnectTarget = CanConnectFromDashboard ? RememberedAdapterName : null,
        Turn = TurnByTurn.Current,
        FuelEstimated = Link == LinkState.Live && Capabilities.SupportedPids.Count > 0 && Poller?.FuelFromCar != true,
        Clock = DateTimeOffset.Now
    };

    public void SelectVehicle(VehicleProfile profile)
    {
        if (profile.Id != settings.VehicleProfileId)
        {
            // A different car: what worked for the old one (protocol, engine address) says nothing about it.
            settings.RememberedProtocol = null;
            searchProtocolNext = false;
        }
        Vehicle = Resolve(profile);
        Catalog = new MetricCatalog(Vehicle);
        settings.VehicleProfileId = profile.Id;
    }

    /// <summary>Applies the driver's tank / engine / redline figures to the generic profile.</summary>
    VehicleProfile Resolve(VehicleProfile profile) => profile.IsGeneric
        ? VehicleProfileCatalog.Customize(profile, settings.GenericTankLitres, settings.GenericDisplacementLitres, settings.GenericRedlineRpm)
        : profile;

    /// <summary>Saves the generic car's figures and applies them now.</summary>
    public void SetGenericFigures(double? tankLitres, double? displacementLitres, int? redlineRpm)
    {
        settings.GenericTankLitres = tankLitres;
        settings.GenericDisplacementLitres = displacementLitres;
        settings.GenericRedlineRpm = redlineRpm;
        if (Vehicle.IsGeneric)
        {
            Vehicle = Resolve(VehicleProfileCatalog.Generic);
            Catalog = new MetricCatalog(Vehicle);
        }
    }

    // ── Starting and stopping ────────────────────────────────────────────────

    public Task Connect(DiscoveredAdapter adapter)
    {
        if (settings.RememberedAdapterId != adapter.Id)
        {
            // A different adapter (or car): forget what worked for the old one.
            settings.RememberedProtocol = null;
            settings.RememberedBleLayout = null;
        }
        settings.RememberedAdapterId = adapter.Id;
        settings.RememberedAdapterName = adapter.Device.Name;
        settings.RememberedAdapterLink = adapter.Link;

        AdapterName = adapter.DisplayName;
        return Start(ct => OpenHardware(adapter, ct), isDemo: false);
    }

    /// <summary>Finds the remembered adapter by id (never by name) and connects to it.</summary>
    public async Task<bool> ConnectRemembered(CancellationToken ct = default)
    {
        if (settings.RememberedAdapterId is not { } id)
            return false;
        // The phone app and the car view can both ask at once (e.g. opened from the car with the app
        // closed); two connects racing for one Bluetooth socket left the adapter stuck until restart.
        if (Interlocked.Exchange(ref findingRemembered, 1) == 1)
            return false;
        try
        {
            return await FindAndConnectRemembered(id, ct);
        }
        finally
        {
            Volatile.Write(ref findingRemembered, 0);
        }
    }

    int findingRemembered;

    async Task<bool> FindAndConnectRemembered(string id, CancellationToken ct)
    {
        await Stop();
        SetLink(LinkState.Connecting, $"Looking for {settings.RememberedAdapterName ?? "your adapter"}…");
        DiscoveredAdapter? found;
        var searchStarted = DateTime.UtcNow;
        try
        {
            found = await scanner.FindRemembered(AdapterProfile, id, settings.RememberedAdapterLink, TimeSpan.FromSeconds(20), ct);
            Trace.Add(TraceKind.Info, $"Remembered adapter {(found is null ? "not found" : "found")} ({settings.RememberedAdapterLink}) in {(DateTime.UtcNow - searchStarted).TotalSeconds:0.0} s");
        }
        catch (InvalidOperationException ex)
        {
            // Bluetooth switched off or permission missing: say so instead of closing the app.
            Trace.Add(TraceKind.Error, ex.Message);
            SetLink(LinkState.Disconnected, "Bluetooth is off — turn it on to connect");
            return false;
        }
        if (found is null)
        {
            SetLink(LinkState.Disconnected, "Adapter not found — is the ignition on?");
            return false;
        }
        await Connect(found);
        return true;
    }

    /// <summary>Plays the built-in emulator (a modelled Honda City drive) through the real client stack.</summary>
    public Task StartDemo()
    {
        AdapterName = "Built-in emulator";
        return Start(async ct =>
        {
            demo ??= await DemoAdapter.Start(DemoVehicles.HondaCity2025Gcc, ct);
            demo.Drive(DemoScenarios.GccCommute);
            var conn = demo.CreateConnection(Vehicle.ObdProtocol, Traced);
            await conn.Connect(ct);
            return conn;
        }, isDemo: true);
    }

    /// <summary>
    /// Disconnects and forgets the remembered protocol and BLE layout (the adapter itself is kept),
    /// then reconnects from scratch with a full protocol search — the in-app fix for a connection
    /// that keeps failing, instead of clearing the app's storage.
    /// </summary>
    public async Task<bool> ResetConnection(CancellationToken ct = default)
    {
        await Stop();
        settings.RememberedProtocol = null;
        settings.RememberedBleLayout = null;
        searchProtocolNext = false;
        Trace.Add(TraceKind.Info, "Connection reset: remembered protocol and BLE layout forgotten");
        return await ConnectRemembered(ct);
    }

    readonly SemaphoreSlim lifecycle = new(1, 1);

    public async Task Stop()
    {
        await lifecycle.WaitAsync();
        try { await StopCore(); }
        finally { lifecycle.Release(); }
    }

    async Task StopCore()
    {
        await StopDisplayCore();
        EndTrip();
        if (runCts is not null)
        {
            await runCts.CancelAsync();
            try { if (runTask is not null) await runTask; }
            catch (Exception ex) { log.LogDebug(ex, "Run loop ended"); }
            runCts.Dispose();
            runCts = null;
            runTask = null;
        }
        await CloseConnection();
        if (demo is not null)
        {
            await demo.DisposeAsync();
            demo = null;
        }
        ClearLiveState();
        SetLink(LinkState.Disconnected, "Not connected");
        KeepAwake(false);
    }

    /// <summary>
    /// Forgets everything the last session showed, so a demo's values, charts and codes never appear
    /// as if they came from the car (and one car's values never linger into the next connection).
    /// </summary>
    void ClearLiveState()
    {
        Latest = TelemetrySnapshot.Empty;
        coolantAlert.Reset();
        ActiveAlert = null;
        OnUi(() =>
        {
            Capabilities = VehicleCapabilities.None;
            ProtocolLabel = null;
            MilOn = false;
            TroubleCodeCount = 0;
            LastHealthReport = null;
        });
        SnapshotUpdated?.Invoke(this, TelemetrySnapshot.Empty);
    }

    bool runningDemo;

    async Task Start(Func<CancellationToken, Task<ObdConnection>> open, bool isDemo)
    {
        await lifecycle.WaitAsync();
        try
        {
            await StopCore();
            runningDemo = isDemo;
            runCts = new CancellationTokenSource();
            var ct = runCts.Token;
            runTask = Task.Run(() => RunLoop(open, isDemo, ct), ct);
        }
        finally
        {
            lifecycle.Release();
        }
    }

    // ── The loop ─────────────────────────────────────────────────────────────

    async Task RunLoop(Func<CancellationToken, Task<ObdConnection>> open, bool isDemo, CancellationToken ct)
    {
        var attempt = 0;
        var reached = false;   // the adapter answered at least once in this session
        DateTimeOffset? failingSince = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetLink(LinkState.Connecting, attempt == 0 ? "Connecting to adapter…" : $"Reconnecting (attempt {attempt + 1})…");
                Trace.Add(TraceKind.Info, attempt == 0 ? $"Connecting to {AdapterName}" : $"Reconnect attempt {attempt + 1}");
                connection = await open(ct);
                reached = true;
                bus = new ReadOnlyObdConnection(connection, () => settings.AllowClearCodes);

                SetLink(LinkState.Connecting, "Reading what the car supports…");
                if (lostAt is { } lost && DateTimeOffset.Now - lost > DropoutEndsTrip)
                    EndTrip();   // a long dropout: the car was probably parked in between
                lostAt = null;
                if (tripIsDemo != isDemo)
                    EndTrip();
                var poller = new TelemetryPoller(bus, Vehicle, logger: loggers.CreateLogger<TelemetryPoller>(), trip: trip);
                if (!isDemo)
                    poller.RangeConsumption = () => Trips.RecentConsumption(trip.Summary.DistanceKm, trip.Summary.FuelUsedLitres);
                if (!isDemo)
                    poller.FuelLevelEstimate = used => Trips.EstimatedFuelLitres(used) is { } left ? left / Vehicle.FuelTankLitres * 100 : null;
                if (!isDemo)
                {
                    poller.MeterFuelRead += OnMeterFuel;
                    poller.ModuleValuesRead += OnModuleValues;
                    announcedReads.Clear();
                }
                var caps = await poller.Discover(ct);
                poller.ReadAllMetrics = readAllMetrics;
                poller.DetailedScreen = carScreenDetailed;
                Poller = poller;
                var protocolLabel = DescribeProtocol(caps.NegotiatedProtocol ?? connection.NegotiatedProtocol);
                OnUi(() =>
                {
                    Capabilities = caps;
                    ProtocolLabel = protocolLabel;
                });
                if (!isDemo && caps.NegotiatedProtocol is { } p)
                    settings.RememberedProtocol = p.TrimStart('A');   // "A7" = found by auto search; pin "7" next time
                searchProtocolNext = false;

                SetLink(isDemo ? LinkState.Demo : LinkState.Live, $"{poller.ActiveMetrics.Count} live values");
                Trace.Add(TraceKind.Info, $"Live: {caps.SupportedPids.Count} supported PIDs, polling {poller.ActiveMetrics.Count} values, protocol {protocolLabel ?? "?"}");
                Trace.Add(TraceKind.Info, "Supported PIDs: " + string.Join(" ", caps.SupportedPids.OrderBy(x => x).Select(x => x.ToString("X2"))));
                Trace.Add(TraceKind.Info, "Polling: " + string.Join(", ", poller.ActiveMetrics));
                Trace.Add(TraceKind.Info, caps.EngineHeader is { } h ? $"Requests addressed to the engine only (ATSH {h})" : "Requests broadcast to all modules");
                poller.MetricDropped += (_, d) => Trace.Add(TraceKind.Error, d.Pid == 0
                    ? $"Dropped {d.Metric}: {d.Reason}"
                    : $"Dropped {d.Metric} (PID {d.Pid:X2}) after repeated failures: {d.Reason}");
                KeepAwake(settings.KeepScreenOn);
                attempt = 0;
                failingSince = null;

                _ = RefreshFaultSummary(ct);
                await PollUntilLost(poller, isDemo, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "OBD session dropped");
                Trace.Add(TraceKind.Error, $"Session dropped: {ex.Message}");
                lostAt ??= DateTimeOffset.Now;
                var carSilent = ex is ObdConnectionLostException { CarSilent: true };
                if (carSilent && !isDemo && settings.RememberedProtocol is null)
                {
                    // Protocol not confirmed on this car yet: either the ignition is off or the profile's
                    // pin is wrong, so alternate between the pin and a full search. Once a protocol has
                    // worked it is kept (a silent car is then just switched off); Reset connection
                    // forgets it if the car really changed.
                    searchProtocolNext = !searchProtocolNext;
                }
                attempt++;
                failingSince ??= DateTimeOffset.Now;
                var limit = reached ? GiveUpAfter : GiveUpNeverReached;
                if (!isDemo && DateTimeOffset.Now - failingSince > limit)
                {
                    // Engine off / adapter asleep / out of range for a while: stop, so the phone is not
                    // reconnecting over Bluetooth all night. Opening the app or Android Auto (or
                    // Reconnect) starts again.
                    Trace.Add(TraceKind.Info, reached
                        ? $"No car for {GiveUpAfter.TotalMinutes:0} minutes — stopped retrying to save battery"
                        : $"Adapter not found for {GiveUpNeverReached.TotalMinutes:0} minutes (not plugged in?) — stopped trying to save battery");
                    await CloseConnection();
                    EndTrip();
                    SetLink(LinkState.Disconnected, reached
                        ? "Stopped retrying (no car for 10 min). Tap Reconnect, or open the app in the car."
                        : "Adapter not found — stopped trying. Tap Reconnect once it is plugged in.");
                    KeepAwake(false);
                    break;
                }
                SetLink(LinkState.Lost, carSilent && !isDemo
                    ? "Car not responding — switch the ignition on or start the engine. Retrying…"
                    : Friendly(ex));
                await CloseConnection();

                // Back off 2, 4, 8 … 30 s. The adapter is usually just asleep or the engine is off;
                // a silent car gets the long wait straight away (nothing will change in 2 s).
                var delay = carSilent ? TimeSpan.FromSeconds(Math.Min(30, 10 * attempt))
                    : TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(attempt, 5))));
                try { await Task.Delay(delay, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    async Task PollUntilLost(TelemetryPoller poller, bool isDemo, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            await busGate.WaitAsync(ct);
            TelemetrySnapshot snapshot;
            try
            {
                snapshot = await poller.PollOnce(ct);   // throws ObdConnectionLostException when the adapter goes quiet
            }
            finally
            {
                busGate.Release();
            }

            Latest = snapshot;   // not bound in XAML; views take it via SnapshotUpdated / CurrentDashboardState
            CheckAlerts(snapshot);
            if (!isDemo)
                UpdateLiveNotification(snapshot);
            TrackTrip(snapshot, isDemo);
            SnapshotUpdated?.Invoke(this, snapshot);

            var elapsed = DateTime.UtcNow - started;
            poller.GlanceMode = !phoneVisible;   // car screen or nothing on screen: speed + rpm fast, the rest slower
            var floor = CurrentCycleFloor;
            if (elapsed < floor)
                await Task.Delay(floor - elapsed, ct);
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> with the bus to itself — polling pauses for the duration.
    /// For diagnostics, which must not interleave with the poll loop on one ELM327.
    /// </summary>
    public async Task<T> WithExclusiveAccess<T>(Func<IObdConnection, CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        if (bus is not { } conn)
            throw new InvalidOperationException("Connect to the adapter first.");

        await busGate.WaitAsync(ct);
        try
        {
            return await work(conn, ct);
        }
        finally
        {
            busGate.Release();
        }
    }

    public async Task<VehicleHealthReport> ReadHealthReport(CancellationToken ct = default)
    {
        var report = await WithExclusiveAccess((c, t) => Broadcast(c,
            () => new DiagnosticsService(c, loggers.CreateLogger<DiagnosticsService>()).ReadHealthReport(Capabilities.SupportedPids, t), t), ct);
        OnUi(() =>
        {
            LastHealthReport = report;
            MilOn = report.MilOn;
            TroubleCodeCount = report.TroubleCodes.Count(x => x.Kind == DtcKind.Stored);
        });
        return report;
    }

    /// <summary>Mode 04. Refused (by the read-only guard as well) unless the user enabled it in Settings.</summary>
    public Task<bool> ClearTroubleCodes(bool userConfirmedReadinessReset, CancellationToken ct = default)
    {
        if (!settings.AllowClearCodes)
            throw new ReadOnlyViolationException("04 (clear trouble codes)");
        return WithExclusiveAccess((c, t) => Broadcast(c, () => new DiagnosticsService(c).ClearTroubleCodes(userConfirmedReadinessReset, t), t), ct);
    }

    /// <summary>
    /// Trouble codes live in every module (engine, CVT, ABS…), so while polling talks to the engine
    /// alone, diagnostics switch back to broadcasting for the duration and return to the engine after.
    /// </summary>
    async Task<T> Broadcast<T>(IObdConnection c, Func<Task<T>> work, CancellationToken ct)
    {
        var caps = Capabilities;
        if (caps.BroadcastHeaderCommand is not { } broadcast || caps.EngineHeader is not { } engine)
            return await work();
        await c.SendRaw(broadcast, ct);
        try
        {
            return await work();
        }
        finally
        {
            try { await c.SendRaw($"ATSH{engine}", CancellationToken.None); }
            catch (Exception ex) { log.LogDebug(ex, "Could not return to engine addressing"); }
        }
    }

    async Task RefreshFaultSummary(CancellationToken ct)
    {
        try
        {
            var status = await WithExclusiveAccess((c, t) => c.Execute(Shiny.Obd.Commands.StandardCommands.MonitorStatus, t), ct);
            OnUi(() =>
            {
                MilOn = status.MilOn;
                TroubleCodeCount = status.DtcCount;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogDebug(ex, "Monitor status unavailable");
        }
    }

    // ── Opening a hardware adapter ───────────────────────────────────────────

    async Task<ObdConnection> OpenHardware(DiscoveredAdapter adapter, CancellationToken ct)
    {
        // Pin the remembered protocol, else the profile's (Honda: CAN 11/500). A stale pin is safe:
        // Shiny.Obd verifies it and falls back to a search.
        var protocol = searchProtocolNext ? null : settings.RememberedProtocol ?? Vehicle.ObdProtocol;
        Trace.Add(TraceKind.Info, protocol is null ? "Protocol: auto-detect (ATSP0)" : $"Protocol: pinned ATSP{protocol}");

#if ANDROID
        if (adapter.Link == AdapterLink.Classic)
        {
            var manager = services.GetRequiredService<IBluetoothManager>();
            var transport = new BluetoothObdTransport(manager, adapter.Device, new BluetoothObdConfiguration
            {
                ConnectAttempts = 3,
                CommandTimeout = TimeSpan.FromSeconds(15)
            }, loggers.CreateLogger<BluetoothObdTransport>());
            var classic = new ObdConnection(Traced(transport)) { Protocol = protocol };
            await classic.Connect(ct);
            return classic;
        }
#endif

        Exception? last = null;
        foreach (var layout in OrderedLayouts())
        {
            ct.ThrowIfCancellationRequested();
            var config = new BleObdConfiguration
            {
                ServiceUuid = layout.ServiceUuid,
                ReadCharacteristicUuid = layout.NotifyCharacteristicUuid,
                WriteCharacteristicUuid = layout.WriteCharacteristicUuid,
                ConnectTimeout = TimeSpan.FromSeconds(15),
                CommandTimeout = TimeSpan.FromSeconds(15),
                AutoConnect = false   // we supervise reconnects ourselves
            };
            var conn = new ObdConnection(Traced(new BleObdTransport(adapter.Device, config))) { Protocol = protocol };
            try
            {
                SetLink(LinkState.Connecting, $"Connecting ({layout.Name} service)…");
                await conn.Connect(ct);
                settings.RememberedBleLayout = layout.Name;
                return conn;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await conn.DisposeAsync();
                throw;
            }
            catch (Exception ex)
            {
                log.LogInformation(ex, "BLE layout {Layout} did not work", layout.Name);
                last = ex;
                await conn.DisposeAsync();
            }
        }
        throw new InvalidOperationException(
            $"Connected to {adapter.DisplayName} but none of its known BLE services answered. Turn on debug logging to see what it advertises.", last);
    }

    IEnumerable<BleGattLayout> OrderedLayouts()
    {
        var remembered = settings.RememberedBleLayout;
        return AdapterProfile.BleLayouts.OrderBy(l => l.Name == remembered ? 0 : 1);
    }

    async Task CloseConnection()
    {
        Poller = null;
        bus = null;
        if (connection is { } c)
        {
            connection = null;
            try { await c.DisposeAsync(); }
            catch (Exception ex) { log.LogDebug(ex, "Dispose failed"); }
        }
    }

    // ── Fuel from the car's own gauge (Honda cluster) ───────────────────────

    DateTimeOffset meterSyncedAt = DateTimeOffset.MinValue;

    /// <summary>
    /// The cluster told us the litres in the tank. Re-base the fuel estimate on it (at most every
    /// two minutes), so drives without the adapter start from the car's real level instead of the
    /// last fill-up the driver entered.
    /// </summary>
    // ── Driver alerts ────────────────────────────────────────────────────────

    readonly ThresholdAlert coolantAlert = new();

    /// <summary>The warning to show on every dashboard right now (coolant over the driver's limit).</summary>
    public DashboardAlert? ActiveAlert { get; private set; }

    DateTime liveNotifiedAt;
    bool liveWasHot;

    /// <summary>Speed, coolant, fuel and range in the ongoing notification, refreshed every few seconds.</summary>
    void UpdateLiveNotification(TelemetrySnapshot s)
    {
        var hot = ActiveAlert is not null;
        var now = DateTime.UtcNow;
        if (hot == liveWasHot && now - liveNotifiedAt < TimeSpan.FromSeconds(3))
            return;
        liveNotifiedAt = now;
        liveWasHot = hot;

        var speed = s[MetricId.VehicleSpeed];
        var coolant = s[MetricId.CoolantTemperature];
        var fuel = s[MetricId.FuelLevel];
        var head = new List<string>();
        if (speed is { } v) head.Add($"{v:0} km/h");
        if (coolant is { } c) head.Add($"{c:0} °C");
        var detail = new List<string>();
        if (fuel is { } f)
            detail.Add(Poller?.FuelFromCar == true ? $"Fuel {f / 100 * Vehicle.FuelTankLitres:0.0} L" : $"Fuel ≈{f:0}%");
        if (s[MetricId.EstimatedRange] is { } range) detail.Add($"range {range:0} km");
        if (s.Trip.DistanceKm >= 0.1) detail.Add($"trip {s.Trip.DistanceKm:0.0} km");

        BackgroundKeeper.Live(new LiveStatus(
            hot && coolant is { } hc ? $"ENGINE HOT · {hc:0} °C" : head.Count > 0 ? string.Join(" · ", head) : "ODB Dashboard",
            detail.Count > 0 ? string.Join(" · ", detail) : "Reading live data from your car",
            hot && coolant is { } cc ? $"HOT {cc:0}°" : speed is { } sp ? $"{sp:0} km/h" : "OBD",
            fuel / 100,
            hot));
    }

    void CheckAlerts(TelemetrySnapshot snapshot)
    {
        coolantAlert.Enabled = settings.CoolantAlertOn;
        coolantAlert.Limit = settings.CoolantAlertLimit;
        var coolant = snapshot[MetricId.CoolantTemperature];
        var announce = coolantAlert.Update(coolant, DateTimeOffset.Now);
        if (!coolantAlert.Active || coolant is not { } c)
        {
            ActiveAlert = null;
            return;
        }
        ActiveAlert = new DashboardAlert($"ENGINE HOT · {c:0}°C",
            $"Coolant {c:0} °C, over your {coolantAlert.Limit:0} °C limit. Ease off and let it cool; stop if it keeps rising.");
        if (!announce)
            return;
        Trace.Add(TraceKind.Error, $"Alert: coolant {c:0} °C (limit {coolantAlert.Limit:0} °C)");
        DriverAlerts.Announce(ActiveAlert, $"Warning. Engine temperature {c:0} degrees.");
    }

    bool carScreenDetailed;

    /// <summary>The car screen's detailed view is showing: also read the A/C and VTEC lamps.</summary>
    public void SetCarScreenDetailed(bool on)
    {
        carScreenDetailed = on;
        if (Poller is { } p)
            p.DetailedScreen = on;
    }

    /// <summary>Plays the warning once so the driver knows what it sounds like.</summary>
    public void TestAlert() => DriverAlerts.Announce(
        new DashboardAlert("TEST · ENGINE HOT", $"This is the warning you get when the coolant reaches {settings.CoolantAlertLimit} °C."),
        $"Test. Engine temperature warning at {settings.CoolantAlertLimit} degrees.");

    readonly HashSet<string> announcedReads = [];
    DateTimeOffset odometerSyncedAt = DateTimeOffset.MinValue;

    /// <summary>
    /// A Honda module answered (odometer, outside temperature, misfires, VTEC …): log each read the
    /// first time it answers, and keep the stored odometer in step with the car's own.
    /// </summary>
    void OnModuleValues(object? sender, (HondaRead Read, IReadOnlyDictionary<MetricId, double> Values) e)
    {
        bool first;
        lock (announcedReads) first = announcedReads.Add(e.Read.Did);
        if (first && sender is TelemetryPoller p)
        {
            var parts = e.Values.Select(v => v.Key == MetricId.FuelLevel ? $"{v.Value:0.0} L" : $"{p.Catalog[v.Key].Label} {p.Catalog[v.Key].StateText(v.Value) ?? v.Value.ToString("0.##")}{(p.Catalog[v.Key].StateText(v.Value) is null && p.Catalog[v.Key].Unit is { Length: > 0 } u ? " " + u : "")}");
            Trace.Add(TraceKind.Info, $"Honda {e.Read.Name} (DA{e.Read.Module} 22 {e.Read.Did}): {string.Join(", ", parts)}");
        }

        if (e.Values.TryGetValue(MetricId.Odometer, out var km) && km > 0)
        {
            var now = DateTimeOffset.Now;
            if (now - odometerSyncedAt < TimeSpan.FromMinutes(10))
                return;
            odometerSyncedAt = now;
            // The stored value adds the trip in progress on top, so leave that out here.
            try { Trips.SetOdometer(Math.Max(0, km - CurrentTrip.DistanceKm), now); }
            catch (Exception ex) { log.LogDebug(ex, "Could not store the car's odometer"); }
        }
    }

    void OnMeterFuel(object? sender, double litres)
    {
        var now = DateTimeOffset.Now;
        if (meterSyncedAt == DateTimeOffset.MinValue)
            Trace.Add(TraceKind.Info, $"Fuel level from the car's instrument cluster: {litres:0.0} L");
        if (now - meterSyncedAt < TimeSpan.FromMinutes(2))
            return;
        meterSyncedAt = now;
        try { Trips.SetFuel(litres + CurrentTrip.FuelUsedLitres, now); }
        catch (Exception ex) { log.LogDebug(ex, "Could not store the meter fuel level"); }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    void SetLink(LinkState state, string status) => OnUi(() =>
    {
        Link = state;
        StatusText = status;
        BackgroundKeeper.Update(state, runningDemo);   // Android: foreground service while connected to a real adapter
        UpdateGps();
        OnPropertyChanged(nameof(GpsMode));
    });

    /// <summary>Bound properties must change on the UI thread; the poll loop runs on the thread pool.</summary>
    static void OnUi(Action action)
    {
        if (MainThread.IsMainThread)
            action();
        else
            MainThread.BeginInvokeOnMainThread(action);
    }

    static void KeepAwake(bool on) => MainThread.BeginInvokeOnMainThread(() => DeviceDisplay.Current.KeepScreenOn = on);

    static string Friendly(Exception ex) => ex switch
    {
        ObdConnectionLostException lost => lost.Message,
        ObdTimeoutException t => $"The adapter did not reply to '{t.Command}' — retrying",
        ReadOnlyViolationException r => r.Message,
        _ => ex.Message
    };

    public static string? DescribeProtocol(string? elmProtocol) => elmProtocol?.TrimStart('A') switch
    {
        null or "" => null,
        "1" => "J1850 PWM",
        "2" => "J1850 VPW",
        "3" => "ISO 9141-2",
        "4" => "KWP 5-baud",
        "5" => "KWP fast",
        "6" => "CAN 11/500",
        "7" => "CAN 29/500",
        "8" => "CAN 11/250",
        "9" => "CAN 29/250",
        var other => $"Protocol {other}"
    };
}
