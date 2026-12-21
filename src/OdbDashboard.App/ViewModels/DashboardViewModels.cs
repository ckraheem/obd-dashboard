using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OdbDashboard.App.Services;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.App.ViewModels;

/// <summary>
/// The dashboard look in use (Chill / Sport / Track / Vibrant) with the bundled Inter font aliases
/// registered in MauiProgram. Every surface (phone, Car View, Android Auto) reads <see cref="Current"/>
/// each frame, so a change shows everywhere at once.
/// </summary>
public static class AppDashboardTheme
{
    static readonly DashboardTheme Fonts = DashboardTheme.Default with
    {
        LabelFont = new Microsoft.Maui.Graphics.Font("InterSemiBold"),
        BodyFont = new Microsoft.Maui.Graphics.Font("InterMedium"),
        ValueFont = new Microsoft.Maui.Graphics.Font("InterDisplayBold"),
        ValueLightFont = new Microsoft.Maui.Graphics.Font("InterDisplayLight"),
        DigitFont = new Microsoft.Maui.Graphics.Font("RajdhaniBold"),
        SerifFont = new Microsoft.Maui.Graphics.Font("PlayfairBold"),
        LcdFont = new Microsoft.Maui.Graphics.Font("Dseg7Bold")
    };

    public static DashboardTheme Current { get; private set; } = DashboardTheme.ForStyle(DashboardStyle.Chill, Fonts);

    /// <summary>Kept for callers that set a theme once; prefer <see cref="Current"/>.</summary>
    public static DashboardTheme Instance => Current;

    public static event EventHandler? Changed;

    public static void Apply(DashboardStyle style) => Apply(style, Current.Face);

    public static void Apply(DashboardStyle style, GaugeFace face)
    {
        if (Current.Style == style && Current.Face == face)
            return;
        Current = DashboardTheme.ForStyle(style, Fonts) with { Face = face };
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static DashboardStyle Next(DashboardStyle style) =>
        (DashboardStyle)(((int)style + 1) % Enum.GetValues<DashboardStyle>().Length);
}

/// <summary>Shared plumbing: repaint a GraphicsView when a new snapshot lands, at most ~10 fps.</summary>
public abstract partial class LiveDrawableViewModel : ObservableObject
{
    DateTime lastFrame;
    DateTime pausedUntil;

    /// <summary>Minimum time between repaints. Lower for the gauges, higher for heavy scrolling pages.</summary>
    protected virtual TimeSpan FrameInterval => TimeSpan.FromMilliseconds(100);

    /// <summary>Set by the page: a tab that is not on screen is not repainted at all.</summary>
    public bool IsOnScreen { get; set; } = true;

    /// <summary>Called while the user scrolls; repaints wait until scrolling has stopped for a moment.</summary>
    public void PauseForScroll() => pausedUntil = DateTime.UtcNow.AddMilliseconds(400);

    protected LiveDrawableViewModel(ObdSession session)
    {
        Session = session;
        session.SnapshotUpdated += (_, _) => RequestFrame();
        AppDashboardTheme.Changed += (_, _) => RequestFrame(force: true);
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ObdSession.Link) or nameof(ObdSession.MilOn) or nameof(ObdSession.TroubleCodeCount) or nameof(ObdSession.Catalog) or nameof(ObdSession.GpsMode))
            {
                OnPropertyChanged(nameof(IsOffline));
                OnPropertyChanged(nameof(ConnectRememberedText));
                OnPropertyChanged(nameof(HasRememberedAdapter));
                RequestFrame(force: true);
            }
        };
    }

    public ObdSession Session { get; }

    /// <summary>The "Not connected" card over the dashboard. Hidden while GPS speed stands in for the adapter.</summary>
    public bool IsOffline => Session.Link is LinkState.Disconnected or LinkState.Lost && !Session.GpsMode;

    /// <summary>The page subscribes and calls <c>GraphicsView.Invalidate()</c>.</summary>
    public event EventHandler? InvalidateRequested;

    protected abstract void Update(DashboardState state);

    /// <summary>Repaint with the state already given (animation frames).</summary>
    protected void Repaint() => InvalidateRequested?.Invoke(this, EventArgs.Empty);

    public void RequestFrame(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (!IsOnScreen || now < pausedUntil || now - lastFrame < FrameInterval))
            return;
        lastFrame = now;
        var state = Session.CurrentDashboardState();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Update(state);
            InvalidateRequested?.Invoke(this, EventArgs.Empty);
        });
    }

    [RelayCommand]
    Task StartDemo() => Session.StartDemo();

    [RelayCommand]
    Task GoToConnect() => Shell.Current.GoToAsync("//connect");

    /// <summary>Reconnect to the adapter used before, right from the dashboard.</summary>
    [RelayCommand]
    async Task ConnectRemembered()
    {
        if (Session.IsDisplayMode || Session.RememberedAdapterName is null)
        {
            await Shell.Current.GoToAsync("//connect");
            return;
        }
        try { await Session.ConnectRemembered(); }
        catch (Exception ex) { CrashLog.Note($"Connect from dashboard failed: {ex.Message}"); }
    }

    /// <summary>"Connect to Android-Vlink" on the not-connected card; null when no adapter is remembered.</summary>
    public string? ConnectRememberedText => Session.RememberedAdapterName is { } name ? $"Connect to {name}" : null;

    public bool HasRememberedAdapter => Session.RememberedAdapterName is not null;
}

public sealed partial class DriveViewModel : LiveDrawableViewModel
{
    readonly AppSettings settings;

    readonly TripViewModel trip;

    public DriveViewModel(ObdSession session, AppSettings settings, TripViewModel trip) : base(session)
    {
        this.settings = settings;
        this.trip = trip;
        isClean = settings.CleanDashboard;
        NowPlaying.Changed += (_, _) => RequestFrame(force: true);
        RequestFrame(force: true);
    }

    public DriveDashboardDrawable Drawable { get; } = new() { Theme = AppDashboardTheme.Instance };
    public CleanDashboardDrawable CleanDrawable { get; } = new() { Theme = AppDashboardTheme.Instance, ShowExit = true };

    /// <summary>A tap on the clean dashboard: EXIT or a media button.</summary>
    public void Tap(PointF point)
    {
        switch (CleanDrawable.HitTest(point))
        {
            case DashboardAction.Exit:
                IsClean = false;
                break;
            case DashboardAction.None:
                break;
            case DashboardAction.SetFuel:
                trip.FilledUpCommand.Execute(null);
                break;
            case DashboardAction.SetOdometer:
                trip.SetOdometerCommand.Execute(null);
                break;
            case DashboardAction.CycleStyle:
                settings.DashboardStyle = AppDashboardTheme.Next(AppDashboardTheme.Current.Style);
                AppDashboardTheme.Apply(settings.DashboardStyle);
                break;
            case DashboardAction.Connect:
                ConnectRememberedCommand.Execute(null);
                break;
            case var media:
                NowPlaying.Send(media);
                break;
        }
    }

    /// <summary>Clean landscape mode: two large gauges, no tab bar, locked to landscape.</summary>
    [ObservableProperty] bool isClean;

    public bool IsFull => !IsClean;

    partial void OnIsCleanChanged(bool value)
    {
        settings.CleanDashboard = value;
        OnPropertyChanged(nameof(IsFull));
        RequestFrame(force: true);
    }

    [RelayCommand]
    void ToggleClean() => IsClean = !IsClean;

    protected override void Update(DashboardState state)
    {
        Drawable.Theme = CleanDrawable.Theme = AppDashboardTheme.Current;
        Drawable.State = state;
        CleanDrawable.State = state;
        if (IsClean)
            AnimateNeedles();
    }

    IDispatcherTimer? needleTimer;

    /// <summary>
    /// The clean dashboard's needles glide to each reading: ~30 frames a second while one is still
    /// moving, nothing once it has arrived (checked after each frame is drawn).
    /// </summary>
    void AnimateNeedles()
    {
        if (needleTimer is null)
        {
            needleTimer = Application.Current?.Dispatcher.CreateTimer();
            if (needleTimer is null)
                return;
            needleTimer.Interval = TimeSpan.FromMilliseconds(33);
            needleTimer.Tick += (_, _) =>
            {
                if (IsClean && IsOnScreen && CleanDrawable.Needles.IsAnimating)
                    Repaint();
                else
                    needleTimer.Stop();
            };
        }
        if (!needleTimer.IsRunning)
            needleTimer.Start();
    }
}

/// <summary>The Live tab: stacked real-time charts, then every sensor as a tile.</summary>
public sealed partial class SensorsViewModel : LiveDrawableViewModel
{
    public SensorsViewModel(ObdSession session) : base(session) => RequestFrame(force: true);

    /// <summary>Eight charts plus the sensor grid in a ScrollView: ~3 repaints a second keeps scrolling smooth.</summary>
    protected override TimeSpan FrameInterval => TimeSpan.FromMilliseconds(330);

    public LiveChartsDrawable Charts { get; } = new() { Theme = AppDashboardTheme.Instance };
    public SensorGridDrawable Drawable { get; } = new() { Theme = AppDashboardTheme.Instance };

    [ObservableProperty] double chartsHeight = 0;
    [ObservableProperty] string? selectedChart;
    [ObservableProperty] string chartAbout = "Pick a chart. Only the selected one is drawn, which keeps this tab light.";

    /// <summary>One chip per chart this car has data for.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ChartChip> Chips { get; } = [];

    [RelayCommand]
    void SelectChart(ChartChip chip)
    {
        SelectedChart = chip.Title;
        Charts.Selected = chip.Title;
        ChartAbout = LiveChartsDrawable.Describe(chip.Title).About;
        foreach (var c in Chips)
            c.IsSelected = c.Title == chip.Title;
        Measure();
        RequestFrame(force: true);
    }

    void SyncChips()
    {
        var available = Charts.Available().Select(c => c.Title).ToArray();
        if (available.SequenceEqual(Chips.Select(c => c.Title)))
            return;
        Chips.Clear();
        foreach (var title in available)
            Chips.Add(new ChartChip(title, LiveChartsDrawable.Describe(title).Chip) { IsSelected = title == SelectedChart });
        if (SelectedChart is null || !available.Contains(SelectedChart))
        {
            if (Chips.Count > 0)
                SelectChart(Chips[0]);
        }
    }
    [ObservableProperty] double gridHeight = 600;
    [ObservableProperty] int windowSeconds = 60;

    double lastWidth = 400;

    public void SetWidth(double width)
    {
        if (width <= 0)
            return;
        lastWidth = width;
        Measure();
    }

    /// <summary>Cycles the chart window 30 s → 60 s → 2 min.</summary>
    [RelayCommand]
    void CycleWindow()
    {
        WindowSeconds = WindowSeconds switch { 30 => 60, 60 => 120, _ => 30 };
        Charts.Window = TimeSpan.FromSeconds(WindowSeconds);
        RequestFrame(force: true);
    }

    void Measure()
    {
        ChartsHeight = Charts.MeasureHeight((float)lastWidth);
        GridHeight = Drawable.MeasureHeight((float)lastWidth);
    }

    protected override void Update(DashboardState state)
    {
        Charts.Theme = Drawable.Theme = AppDashboardTheme.Current;
        Charts.State = state;
        Drawable.State = state;
        SyncChips();
        if (Session.Poller is { } poller)
        {
            var derived = state.Catalog.InTier(PollTier.Derived).Select(d => d.Id).Where(state.Snapshot.Has);
            Drawable.Metrics = poller.ActiveMetrics.Concat(derived).ToHashSet();
        }
        else
        {
            Drawable.Metrics = null;
        }
        Measure();
    }
}

/// <summary>A chart picker chip on the Live tab.</summary>
public sealed partial class ChartChip(string title, string name) : ObservableObject
{
    public string Title { get; } = title;
    public string Name { get; } = name;
    [ObservableProperty] bool isSelected;
}
