using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OdbDashboard.App.Services;
using OdbDashboard.Diagnostics;
using OdbDashboard.Graphics;
using Shiny.Obd.Commands;

namespace OdbDashboard.App.ViewModels;

public sealed record CodeRow(string Code, string Kind, string Description, string System, Color KindColor);
public sealed record MonitorRow(string Name, bool Complete)
{
    public string State => Complete ? "Ready" : "Not ready";
    public Color StateColor => Complete ? Color.FromArgb("#2EE59D") : Color.FromArgb("#FFB020");
}
public sealed record InfoRow(string Label, string Value);

public sealed partial class DiagnosticsViewModel : ObservableObject
{
    readonly ObdSession session;
    readonly AppSettings settings;

    public DiagnosticsViewModel(ObdSession session, AppSettings settings)
    {
        this.session = session;
        this.settings = settings;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObdSession.Link))
            {
                OnPropertyChanged(nameof(CanRead));
                UpdateMisfires();
            }
        };
    }

    public ObservableCollection<CodeRow> Codes { get; } = [];
    public ObservableCollection<MonitorRow> Monitors { get; } = [];
    public ObservableCollection<InfoRow> Info { get; } = [];

    [ObservableProperty] bool isBusy;
    [ObservableProperty] string summary = "Connect and tap Read to scan for trouble codes.";
    [ObservableProperty] string? readinessNote;
    [ObservableProperty] bool milOn;
    [ObservableProperty] bool hasReport;

    public bool CanRead => !session.IsDisplayMode && session.Link is LinkState.Live or LinkState.Demo;

    /// <summary>The Clear button only exists when the user switched off read-only mode in Settings.</summary>
    public bool ClearAllowed => settings.AllowClearCodes;

    [ObservableProperty] bool hasMisfires;
    [ObservableProperty] string? misfireText;
    [ObservableProperty] string? misfireNote;
    [ObservableProperty] Color misfireColor = Color.FromArgb("#2EE59D");

    /// <summary>Called when the page appears, so a Settings change shows up straight away.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(ClearAllowed));
        UpdateMisfires();
    }

    /// <summary>The Honda engine's misfire counters per cylinder (read every 30 s while connected).</summary>
    void UpdateMisfires()
    {
        var latest = session.Latest;
        var counts = Enumerable.Range(0, 4).Select(i => latest[Telemetry.MetricId.MisfiresCylinder1 + i]).ToArray();
        HasMisfires = counts.Any(c => c is not null);
        if (!HasMisfires)
            return;
        MisfireText = string.Join("   ", counts.Select((c, i) => $"Cyl {i + 1}: {(c is { } v ? v.ToString("0") : "–")}"));
        var total = counts.Sum(c => c ?? 0);
        MisfireColor = Color.FromArgb(total == 0 ? "#2EE59D" : "#FFB020");
        MisfireNote = total == 0
            ? "No misfires counted. Read live from the engine ECU."
            : "The engine has counted misfires. A few on a cold start can be normal; one cylinder that keeps counting usually means a spark plug, coil or injector — have it checked.";
    }

    [RelayCommand]
    async Task Read()
    {
        if (!CanRead || IsBusy)
            return;
        IsBusy = true;
        try
        {
            Apply(await session.ReadHealthReport());
        }
        catch (Exception ex)
        {
            Summary = $"Could not read the car: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            UpdateMisfires();
        }
    }

    [RelayCommand]
    async Task Clear()
    {
        if (!CanRead || IsBusy || !ClearAllowed)
            return;

        var confirmed = await Shell.Current.DisplayAlertAsync(
            "Clear trouble codes?",
            "This turns off the check-engine light and erases the freeze frame — and it also resets every emissions readiness monitor. " +
            "Until the car completes several drive cycles it will FAIL an emissions / registration inspection. " +
            "Clearing does not fix anything: if the fault is still there the code comes back.",
            "Clear codes", "Cancel");
        if (!confirmed)
            return;

        IsBusy = true;
        try
        {
            var ok = await session.ClearTroubleCodes(userConfirmedReadinessReset: true);
            Summary = ok ? "Codes cleared. Readiness monitors will re-run over the next drives." : "The car did not confirm the clear.";
            Apply(await session.ReadHealthReport());
        }
        catch (Exception ex)
        {
            Summary = $"Clear failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    void Apply(VehicleHealthReport r)
    {
        HasReport = true;
        MilOn = r.MilOn;

        Codes.Clear();
        foreach (var c in r.TroubleCodes)
        {
            var (kind, color) = c.Kind switch
            {
                DtcKind.Stored => ("Confirmed", Color.FromArgb("#FF3B4E")),
                DtcKind.Pending => ("Pending", Color.FromArgb("#FFB020")),
                _ => ("Permanent", Color.FromArgb("#93A1B2"))
            };
            var description = c.Description ?? (c.IsManufacturerSpecific ? "Honda-specific code — look up in the service manual" : "No description on file");
            Codes.Add(new CodeRow(c.Code, kind, description, c.System, color));
        }

        Monitors.Clear();
        if (r.Monitors is { } m)
        {
            foreach (var monitor in m.Monitors)
                Monitors.Add(new MonitorRow(Describe(monitor.Monitor), monitor.Complete));
        }

        var stored = r.TroubleCodes.Count(x => x.Kind == DtcKind.Stored);
        var pending = r.TroubleCodes.Count(x => x.Kind == DtcKind.Pending);
        Summary = (stored, pending) switch
        {
            (0, 0) => r.MilOn ? "Check-engine light is on but no codes were returned." : "No trouble codes. All clear.",
            (0, _) => $"{pending} pending code{(pending == 1 ? "" : "s")} — seen once, not confirmed yet.",
            _ => $"{stored} confirmed code{(stored == 1 ? "" : "s")}" + (pending > 0 ? $", {pending} pending." : ".")
        };

        ReadinessNote = r.Monitors?.IsReadyForInspection switch
        {
            true => "All supported readiness monitors are complete — ready for inspection.",
            false when r.RecentlyCleared => "Some monitors are not ready, but codes were cleared recently — this is normal for the next few drive cycles.",
            false => "Some monitors are not ready. Drive normally (mixed city + highway) and check again.",
            _ => null
        };

        Info.Clear();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                Info.Add(new InfoRow(label, value));
        }
        Add("VIN", r.Vin);
        Add("Fuel type", r.FuelType);
        Add("OBD standard", r.ObdStandard);
        Add("ECU", r.EcuName);
        Add("Calibration ID", string.Join(", ", r.CalibrationIds));
        Add("CVN", string.Join(", ", r.CalibrationVerificationNumbers));
        Add("Since codes cleared", r.DistanceSinceCodesClearedKm is { } d ? $"{d} km" : null);
        Add("Warm-ups since cleared", r.WarmUpsSinceCodesCleared?.ToString());
        Add("Time since cleared", r.TimeSinceCodesCleared is { } t ? $"{(int)t.TotalHours} h {t.Minutes} min" : null);
        Add("Distance with MIL on", r.DistanceWithMilOnKm is { } md ? $"{md} km" : null);
        if (r.FreezeFrame is { } ff)
            Add("Freeze frame", $"{ff.CausalCode} at {ff.Rpm} rpm, {ff.SpeedKph} km/h, coolant {ff.CoolantCelsius} °C, load {ff.EngineLoadPercent:0} %");
        if (r.Unavailable.Count > 0)
            Add("Not reported by this car", string.Join(", ", r.Unavailable));
    }

    static string Describe(EmissionMonitor monitor) => monitor switch
    {
        EmissionMonitor.EgrOrVvtSystem => "EGR / VVT system",
        EmissionMonitor.EvaporativeSystem => "Evaporative (EVAP) system",
        EmissionMonitor.OxygenSensorHeater => "O₂ sensor heater",
        EmissionMonitor.OxygenSensor => "O₂ sensor",
        EmissionMonitor.HeatedCatalyst => "Heated catalyst",
        EmissionMonitor.SecondaryAirSystem => "Secondary air",
        EmissionMonitor.GasolineParticulateFilter => "Particulate filter",
        EmissionMonitor.FuelSystem => "Fuel system",
        _ => monitor.ToString()
    };
}
