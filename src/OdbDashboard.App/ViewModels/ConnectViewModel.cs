using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OdbDashboard.Adapters;
using OdbDashboard.App.Services;
using OdbDashboard.Graphics;
using OdbDashboard.Vehicles;

namespace OdbDashboard.App.ViewModels;

public sealed partial class ConnectViewModel : ObservableObject
{
    readonly AdapterScanner scanner;
    readonly AppSettings settings;
    CancellationTokenSource? scanCts;

    public ConnectViewModel(ObdSession session, AdapterScanner scanner, AppSettings settings, SecondScreen secondScreen)
    {
        Session = session;
        SecondScreen = secondScreen;
        this.scanner = scanner;
        this.settings = settings;
        selectedVehicle = VehicleProfileCatalog.Find(session.Vehicle.Id) ?? VehicleProfileCatalog.Default;
        genericTank = settings.GenericTankLitres?.ToString(CultureInfo.InvariantCulture) ?? "";
        genericEngine = settings.GenericDisplacementLitres?.ToString(CultureInfo.InvariantCulture) ?? "";
        genericRedline = settings.GenericRedlineRpm?.ToString(CultureInfo.InvariantCulture) ?? "";
        selectedAdapterProfile = session.AdapterProfile;
        session.Trace.EntryAdded += (_, _) => ScheduleLogRefresh();
        RefreshLog();
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ObdSession.Link) or nameof(ObdSession.IsDisplayMode) or nameof(ObdSession.StatusText) or nameof(ObdSession.AdapterName) or nameof(ObdSession.ProtocolLabel))
            {
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(RememberedAdapter));
                OnPropertyChanged(nameof(StatusTitle));
                OnPropertyChanged(nameof(StatusColor));
                OnPropertyChanged(nameof(AdapterLine));
                OnPropertyChanged(nameof(PrimaryActionText));
                OnPropertyChanged(nameof(HasRemembered));
            }
        };
    }

    public ObdSession Session { get; }

    public ObservableCollection<DiscoveredAdapter> Adapters { get; } = [];

    /// <summary>Everything else the scan saw (earbuds, watches, unnamed devices), listed only on request.</summary>
    public ObservableCollection<DiscoveredAdapter> OtherDevices { get; } = [];
    readonly List<DiscoveredAdapter> otherDevices = [];

    [ObservableProperty] bool showOtherDevices;

    partial void OnShowOtherDevicesChanged(bool value)
    {
        OtherDevices.Clear();
        if (value)
            foreach (var d in otherDevices)
                OtherDevices.Add(d);
        OnPropertyChanged(nameof(OtherDevicesText));
    }

    [RelayCommand]
    void ToggleOtherDevices() => ShowOtherDevices = !ShowOtherDevices;

    public bool HasOtherDevices => otherDevices.Count > 0;

    public string OtherDevicesText => ShowOtherDevices
        ? "Hide other Bluetooth devices"
        : $"Show other Bluetooth devices ({otherDevices.Count})";

    /// <summary>One line under the scan button.</summary>
    public string? ScanSummary => IsScanning && Adapters.Count == 0
        ? "Looking for OBD adapters… plug it in and switch the ignition on."
        : !IsScanning && Adapters.Count == 0 && otherDevices.Count > 0
            ? "No OBD adapter found. Is it plugged in with the ignition on? Your adapter may also have an unusual name — check the other devices."
            : Adapters.Count > 0 ? "Tap your adapter to connect." : null;

    public IReadOnlyList<VehicleProfile> Vehicles => VehicleProfileCatalog.All;
    public IReadOnlyList<AdapterProfile> AdapterProfiles => AdapterCatalog.All;

    [ObservableProperty] bool isScanning;
    [ObservableProperty] string logText = "";
    [ObservableProperty] string? logStatus;

    int logRefreshPending;

    /// <summary>The live log is hidden by default: re-laying out 60 lines of text on every adapter reply made the tab stutter while scrolling.</summary>
    [ObservableProperty] bool showLog;

    /// <summary>Set by the page: no log updates while the Connect tab is not on screen.</summary>
    public bool IsOnScreen { get; set; }

    partial void OnShowLogChanged(bool value)
    {
        if (value)
            RefreshLog();
    }

    [RelayCommand]
    void ToggleLog() => ShowLog = !ShowLog;

    /// <summary>Coalesces bursts of adapter traffic into one UI update every 2 s, and only while the log is shown.</summary>
    void ScheduleLogRefresh()
    {
        if (!ShowLog || !IsOnScreen)
            return;
        if (Interlocked.Exchange(ref logRefreshPending, 1) == 1)
            return;
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            Interlocked.Exchange(ref logRefreshPending, 0);
            MainThread.BeginInvokeOnMainThread(RefreshLog);
        });
    }

    public void RefreshLogNow() => RefreshLog();

    void RefreshLog()
    {
        var entries = Session.Trace.Snapshot();
        LogText = entries.Count == 0
            ? "Nothing yet — connect to an adapter and every command and reply appears here."
            : string.Join("\n", entries.TakeLast(60).Select(e => e.ToString()));
    }

    string FullLog()
    {
        var header = $"ODB Dashboard adapter log · build {AppInfo.Current.BuildString} · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}\n" +
                     $"Vehicle: {Session.Vehicle.DisplayName}\nAdapter: {Session.AdapterName ?? "-"} ({settings.RememberedAdapterLink})\nStatus: {Session.StatusText}\n\n";
        return header + Session.Trace.Export();
    }

    /// <summary>
    /// Sends the log as a text file through the share sheet (WhatsApp, Gmail, Drive, Claude…). Works for
    /// any size, unlike the clipboard, which some phones silently refuse for long text.
    /// </summary>
    [RelayCommand]
    async Task ShareLog()
    {
        try
        {
            var path = Path.Combine(FileSystem.CacheDirectory, $"odb-log-{DateTime.Now:yyyyMMdd-HHmm}.txt");
            await File.WriteAllTextAsync(path, FullLog());
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "ODB Dashboard log",
                File = new ShareFile(path, "text/plain")
            });
            LogStatus = null;
        }
        catch (Exception ex)
        {
            LogStatus = $"Could not share the log: {ex.Message}";
        }
    }

    [RelayCommand]
    async Task CopyLog()
    {
        // The clipboard on some phones drops long text without an error, so copy at most ~40 000
        // characters: the summary comes first, then the newest traffic. "Share log" sends everything.
        const int Limit = 40_000;
        var text = FullLog();
        if (text.Length > Limit)
            text = text[..Limit] + "\n… (cut — use Share log for the whole file)";
        try
        {
            await Clipboard.Default.SetTextAsync(text);
            var check = await Clipboard.Default.GetTextAsync();
            LogStatus = string.IsNullOrEmpty(check)
                ? "The phone did not accept the copy — use Share log instead."
                : "Copied — paste it into a message.";
        }
        catch (Exception ex)
        {
            LogStatus = $"Copy failed ({ex.Message}) — use Share log instead.";
        }
    }

    [RelayCommand]
    void ClearLog()
    {
        Session.Trace.Clear();
        LogStatus = null;
        RefreshLog();
    }
    [ObservableProperty] string? scanError;
    [ObservableProperty] VehicleProfile selectedVehicle;
    [ObservableProperty] AdapterProfile selectedAdapterProfile;

    public bool IsConnected => Session.Link is LinkState.Live or LinkState.Demo or LinkState.Connecting;

    // ── Status card ─────────────────────────────────────────────────────────

    public string StatusTitle => Session.IsDisplayMode
        ? Session.Link == LinkState.Live ? "Second screen" : "Waiting for the other phone"
        : Session.Link switch
        {
            LinkState.Live => "Connected",
            LinkState.Connecting => "Connecting…",
            LinkState.Demo => "Demo drive",
            LinkState.Lost => "Connection lost",
            _ => "Not connected"
        };

    public Brush StatusColor => new SolidColorBrush(Session.Link switch
    {
        LinkState.Live => Color.FromArgb("#2EE59D"),
        LinkState.Connecting => Color.FromArgb("#00C2FF"),
        LinkState.Demo => Color.FromArgb("#FFB020"),
        LinkState.Lost => Color.FromArgb("#FF3B4E"),
        _ => Color.FromArgb("#5B6878")
    });

    /// <summary>"Android-Vlink · CAN 29/500" while connected, else the remembered adapter.</summary>
    public string? AdapterLine => Session.Link is LinkState.Live or LinkState.Connecting && Session.AdapterName is { } name
        ? Session.ProtocolLabel is { } p ? $"{name} · {p}" : name
        : RememberedAdapter;

    public bool HasRemembered => settings.RememberedAdapterId is not null;

    public string PrimaryActionText => Session.IsDisplayMode ? "Stop being a display"
        : IsConnected ? "Disconnect"
        : settings.RememberedAdapterId is not null ? $"Connect to {settings.RememberedAdapterName ?? "my adapter"}"
        : "Find my adapter";

    /// <summary>The one big button: connect, disconnect or scan, whichever fits now.</summary>
    [RelayCommand]
    async Task PrimaryAction()
    {
        if (Session.IsDisplayMode)
            await Session.StopDisplay();
        else if (IsConnected)
            await Session.Stop();
        else if (settings.RememberedAdapterId is not null)
            await ConnectRemembered();
        else
            await Scan();
    }

    public string? RememberedAdapter => settings.RememberedAdapterId is null
        ? null
        : $"Remembered: {settings.RememberedAdapterName ?? "unnamed adapter"}";

    public bool KeepScreenOn
    {
        get => settings.KeepScreenOn;
        set { settings.KeepScreenOn = value; OnPropertyChanged(); }
    }

    /// <summary>Experiment: one big GPS speedometer while no adapter is connected.</summary>
    public bool GpsSpeed
    {
        get => Session.GpsSpeedFallback;
        set
        {
            if (value == Session.GpsSpeedFallback)
                return;
            if (!value)
            {
                Session.SetGpsSpeedFallback(false);
                OnPropertyChanged();
                return;
            }
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                var ok = await Services.GpsSpeed.RequestPermission();
                Session.SetGpsSpeedFallback(ok);
                OnPropertyChanged(nameof(GpsSpeed));
                if (!ok)
                    await Shell.Current.DisplayAlertAsync("Location needed", "GPS speed needs location permission (while using the app).", "OK");
            });
        }
    }

    // ── Second screen ────────────────────────────────────────────────────────

    public SecondScreen SecondScreen { get; }

    /// <summary>Send this phone's dashboard to another phone over Bluetooth.</summary>
    public bool ShareDisplay
    {
        get => SecondScreen.Sharing;
        set
        {
            if (value == SecondScreen.Sharing)
                return;
            SecondScreen.SetSharing(value);
            OnPropertyChanged();
        }
    }

    /// <summary>Use this phone as the display: pick the paired phone that is connected to the car.</summary>
    [RelayCommand]
    async Task UseAsDisplay()
    {
#if ANDROID
        var bluetooth = IPlatformApplication.Current?.Services.GetService<Shiny.Bluetooth.IBluetoothManager>();
        if (bluetooth is null)
            return;
        try
        {
            if (await bluetooth.RequestAccess() != Shiny.AccessState.Available)
            {
                await Shell.Current.DisplayAlertAsync("Bluetooth needed", "Turn Bluetooth on and allow Nearby devices, then try again.", "OK");
                return;
            }
            var phones = (await bluetooth.GetPairedDevices()).ToList();
            if (phones.Count == 0)
            {
                await Shell.Current.DisplayAlertAsync("Pair the phones first",
                    "On both phones open Settings → Bluetooth and pair them with each other once. Then come back here.", "OK");
                return;
            }
            var names = phones.Select(p => p.Name ?? p.Address).ToArray();
            var choice = await Shell.Current.DisplayActionSheetAsync("Show the dashboard of…", "Cancel", null, names);
            var pick = phones.FirstOrDefault(p => (p.Name ?? p.Address) == choice);
            if (pick is null)
                return;
            StopScan();
            await Session.StartDisplay(pick.Address, pick.Name);
            await Shell.Current.GoToAsync("//drive");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Second screen", ex.Message, "OK");
        }
#else
        await Shell.Current.DisplayAlertAsync("Second screen", "Needs Android.", "OK");
#endif
    }

    [RelayCommand]
    Task StopDisplay() => Session.StopDisplay();

    public bool CoolantAlert
    {
        get => settings.CoolantAlertOn;
        set { settings.CoolantAlertOn = value; OnPropertyChanged(); }
    }

    public double CoolantAlertLimit
    {
        get => settings.CoolantAlertLimit;
        set
        {
            settings.CoolantAlertLimit = (int)Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CoolantAlertText));
        }
    }

    public string CoolantAlertText => $"Warn at {settings.CoolantAlertLimit} °C";

    [RelayCommand]
    void TestAlert() => Session.TestAlert();

    /// <summary>Android's own switch for live updates (the status-bar chip with speed and coolant).</summary>
    [RelayCommand]
    void OpenLiveUpdateSettings() => BackgroundKeeper.OpenLiveUpdateSettings();

    public bool AutoConnect
    {
        get => settings.AutoConnectOnLaunch;
        set { settings.AutoConnectOnLaunch = value; OnPropertyChanged(); }
    }

    /// <summary>Read-only is the default. Turning this on lets the Health tab send mode 04 (clear codes).</summary>
    public bool AllowClearCodes
    {
        get => settings.AllowClearCodes;
        set
        {
            if (settings.AllowClearCodes == value)
                return;
            settings.AllowClearCodes = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Now playing on the dashboard: needs notification access once (Android settings).</summary>
    public string NowPlayingStatus => !NowPlaying.IsSupported ? "Not available on this device."
        : NowPlaying.HasAccess ? "On — the dashboard shows the song playing in Spotify, YouTube Music and similar apps."
        : "Off — tap Allow, then switch on \"ODB Dashboard\" in the list. Only the playing track is read.";

    public bool NowPlayingNeedsAccess => NowPlaying.IsSupported && !NowPlaying.HasAccess;

    [RelayCommand]
    void AllowNowPlaying() => NowPlaying.OpenAccessSettings();

    /// <summary>Called when the Connect tab appears (e.g. back from Android settings).</summary>
    public void RefreshNowPlayingStatus()
    {
        OnPropertyChanged(nameof(NowPlayingStatus));
        OnPropertyChanged(nameof(NowPlayingNeedsAccess));
        OnPropertyChanged(nameof(SelectedStyle));   // may have been changed from the dashboard
    }

    /// <summary>Dashboard look; applies everywhere at once (phone, Car View, Android Auto).</summary>
    public IReadOnlyList<DashboardStyle> Styles { get; } = Enum.GetValues<DashboardStyle>();

    public DashboardStyle SelectedStyle
    {
        get => settings.DashboardStyle;
        set
        {
            if (settings.DashboardStyle == value)
                return;
            settings.DashboardStyle = value;
            AppDashboardTheme.Apply(value);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<GaugeFace> Faces { get; } = Enum.GetValues<GaugeFace>();

    public GaugeFace SelectedFace
    {
        get => settings.GaugeFace;
        set
        {
            if (settings.GaugeFace == value)
                return;
            settings.GaugeFace = value;
            AppDashboardTheme.Apply(settings.DashboardStyle, value);
            OnPropertyChanged();
        }
    }

    partial void OnSelectedVehicleChanged(VehicleProfile value) => Session.SelectVehicle(value);

    // Generic car: the driver's own figures (blank = default).
    [ObservableProperty] string genericTank;
    [ObservableProperty] string genericEngine;
    [ObservableProperty] string genericRedline;
    [ObservableProperty] string? genericStatus;

    [RelayCommand]
    void SaveGenericFigures()
    {
        static double? D(string text) => double.TryParse(text?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        var tank = D(GenericTank);
        var engine = D(GenericEngine);
        var redline = D(GenericRedline) is { } r ? (int)r : (int?)null;
        Session.SetGenericFigures(tank, engine, redline);
        var v = Session.Vehicle;
        GenericStatus = $"Saved: {v.FuelTankLitres:0} L tank · {v.DisplacementLitres:0.0} L engine · redline {v.RedlineRpm} rpm. Applies from the next connect.";
    }

    partial void OnSelectedAdapterProfileChanged(AdapterProfile value)
    {
        settings.AdapterProfileId = value.Id;
        Session.AdapterProfile = value;
    }

    [RelayCommand]
    async Task Scan()
    {
        if (IsScanning)
        {
            StopScan();
            return;
        }

        Adapters.Clear();
        otherDevices.Clear();
        OtherDevices.Clear();
        ScanError = null;
        IsScanning = true;
        OnPropertyChanged(nameof(ScanSummary));
        scanCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            await scanner.Scan(SelectedAdapterProfile, adapter => MainThread.BeginInvokeOnMainThread(() =>
            {
                // OBD adapters (by name, or the one used before) in the main list; earbuds, watches,
                // phones and unnamed devices behind "Show other devices".
                if (adapter.LooksLikeAdapter || adapter.Id == settings.RememberedAdapterId)
                {
                    var index = adapter.MatchesProfile ? Adapters.Count(a => a.MatchesProfile) : Adapters.Count;
                    Adapters.Insert(index, adapter);
                }
                else
                {
                    otherDevices.Add(adapter);
                    if (ShowOtherDevices)
                        OtherDevices.Add(adapter);
                }
                OnPropertyChanged(nameof(OtherDevicesText));
                OnPropertyChanged(nameof(ScanSummary));
                OnPropertyChanged(nameof(HasOtherDevices));
            }), scanCts.Token);
        }
        catch (Exception ex)
        {
            ScanError = ex.Message;
        }
        finally
        {
            IsScanning = false;
            OnPropertyChanged(nameof(ScanSummary));
            OnPropertyChanged(nameof(HasOtherDevices));
            scanCts?.Dispose();
            scanCts = null;
        }
    }

    void StopScan() => scanCts?.Cancel();

    [RelayCommand]
    async Task Connect(DiscoveredAdapter adapter)
    {
        StopScan();   // an active scan slows the connect on the same radio
        await Session.Connect(adapter);
        await Shell.Current.GoToAsync("//drive");
    }

    [RelayCommand]
    async Task ConnectRemembered()
    {
        StopScan();
        if (await Session.ConnectRemembered())
            await Shell.Current.GoToAsync("//drive");
    }

    [RelayCommand]
    async Task StartDemo()
    {
        StopScan();
        await Session.StartDemo();
        await Shell.Current.GoToAsync("//drive");
    }

    [RelayCommand]
    Task Disconnect() => Session.Stop();

    [RelayCommand]
    async Task ResetConnection()
    {
        StopScan();
        if (await Session.ResetConnection())
            await Shell.Current.GoToAsync("//drive");
    }

    [RelayCommand]
    void Forget()
    {
        settings.ForgetAdapter();
        OnPropertyChanged(nameof(RememberedAdapter));
    }
}
