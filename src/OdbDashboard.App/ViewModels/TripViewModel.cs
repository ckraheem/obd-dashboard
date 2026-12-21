using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OdbDashboard.App.Services;
using OdbDashboard.Telemetry;

namespace OdbDashboard.App.ViewModels;

public sealed record TripStat(string Label, string Value, string? Unit);

public sealed record TripRow(TripRecord Trip)
{
    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
    public string When => Trip.Started.LocalDateTime.ToString("ddd d MMM · HH:mm");
    public string Distance => $"{F(Trip.DistanceKm, "0.0")} km";
    public string Economy => Trip.Economy is { } e ? $"{F(e, "0.0")} km/L" : "—";
    public string Detail =>
        $"{Trip.DrivingTime:h\\:mm} h · {F(Trip.FuelUsedLitres, "0.00")} L · avg {(Trip.AverageSpeedKph is { } v ? F(v, "0") : "—")} km/h · top {F(Trip.MaxSpeedKph, "0")} km/h";
}

public sealed partial class TripViewModel : ObservableObject
{
    readonly ObdSession session;
    DateTime lastUpdate;

    public TripViewModel(ObdSession session)
    {
        this.session = session;
        session.SnapshotUpdated += (_, _) =>
        {
            if (DateTime.UtcNow - lastUpdate < TimeSpan.FromSeconds(1))
                return;
            lastUpdate = DateTime.UtcNow;
            MainThread.BeginInvokeOnMainThread(Refresh);
        };
        session.Trips.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
        Refresh();
    }

    public ObservableCollection<TripRow> History { get; } = [];

    [ObservableProperty] string headline = "—";
    [ObservableProperty] string headlineUnit = "km/L";
    [ObservableProperty] string odometer = "Not set";
    [ObservableProperty] string odometerNote = "Enter the reading from your instrument cluster once; the app adds every kilometre it measures.";
    [ObservableProperty] string fuel = "Not set";
    [ObservableProperty] string fuelNote = "Your car does not report the fuel level. Tap \"Filled up\" at the pump; the app then counts down the fuel it measures.";
    [ObservableProperty] bool fuelEstimated = true;
    [ObservableProperty] IReadOnlyList<TripStat> stats = [];
    [ObservableProperty] IReadOnlyList<TripStat> totals = [];

    static string F(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    public void Refresh()
    {
        var t = session.CurrentTrip;
        Headline = t.AverageEconomy is { } e ? F(e, "0.0") : "—";
        Stats =
        [
            new("Distance", F(t.DistanceKm, "0.0"), "km"),
            new("Driving time", t.Duration.ToString(t.Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"), null),
            new("Fuel used", F(t.FuelUsedLitres, "0.00"), "L"),
            new("Average consumption", t.AverageConsumption is { } c ? F(c, "0.0") : "—", "L/100km"),
            new("Average speed", t.AverageSpeedKph is { } v ? F(v, "0") : "—", "km/h"),
            new("Top speed", F(t.MaxSpeedKph, "0"), "km/h"),
            new("Highest rpm", F(t.MaxRpm, "0"), "rpm"),
            new("Idle share", t.IdleShare is { } i ? F(i * 100, "0") : "—", "%"),
            new("Best 0–100 km/h", t.BestZeroToHundred is { } z ? F(z.TotalSeconds, "0.0") : "—", "s"),
            new("Hottest coolant", t.MaxCoolantCelsius > 0 ? F(t.MaxCoolantCelsius, "0") : "—", "°C"),
        ];

        if (session.Latest[MetricId.Odometer] is { } reported)
        {
            Odometer = $"{F(reported, "#,0")} km";
            OdometerNote = "Reported by the car.";
        }
        else if (session.OdometerKm is { } estimated)
        {
            Odometer = $"{F(estimated, "#,0")} km";
            OdometerNote = $"Estimated: set to {F(session.Trips.OdometerBaseKm ?? 0, "#,0")} km on {session.Trips.OdometerSetAt?.LocalDateTime:d MMM}, plus {F(session.Trips.DrivenSinceOdometerSetKm + t.DistanceKm, "0")} km measured since. Re-set it now and then to stay exact.";
        }

        var tank = session.Vehicle.FuelTankLitres;
        FuelEstimated = session.Poller?.FuelFromCar != true;
        if (!FuelEstimated && session.Latest[MetricId.FuelLevel] is { } level)
        {
            Fuel = $"{F(level, "0")} % · ≈ {F(level / 100 * tank, "0")} L";
            FuelNote = "Reported by the car.";
        }
        else if (session.Trips.EstimatedFuelLitres(t.FuelUsedLitres) is { } left)
        {
            Fuel = $"≈ {F(left, "0.0")} L · {F(left / tank * 100, "0")} %";
            FuelNote = $"Estimated: filled on {session.Trips.FilledAt?.LocalDateTime:d MMM HH:mm}, minus the fuel measured since. Tap \"Filled up\" at every full tank to keep it exact.";
        }

        var today = DateTimeOffset.Now.Date;
        TripStat Total(string label, TripTotals x) =>
            new(label, $"{F(x.DistanceKm, "0")} km · {(x.Economy is { } ec ? F(ec, "0.0") + " km/L" : "— km/L")}", $"{x.Trips} trip{(x.Trips == 1 ? "" : "s")} · {F(x.FuelUsedLitres, "0.0")} L");
        Totals =
        [
            Total("Today", session.Trips.Totals(new DateTimeOffset(today))),
            Total("Last 7 days", session.Trips.Totals(new DateTimeOffset(today.AddDays(-6)))),
            Total("All trips", session.Trips.Totals()),
        ];

        var trips = session.Trips.Trips;
        if (History.Count != trips.Count || (trips.Count > 0 && History[0].Trip != trips[0]))
        {
            History.Clear();
            foreach (var trip in trips.Take(100))
                History.Add(new TripRow(trip));
        }
    }

    [RelayCommand]
    async Task SetOdometer()
    {
        var current = session.OdometerKm is { } km ? F(km, "0") : "";
        var text = await Shell.Current.DisplayPromptAsync("Set odometer",
            "Enter the odometer reading shown on your instrument cluster (km).",
            "Save", "Cancel", placeholder: "e.g. 12345", maxLength: 7, keyboard: Keyboard.Numeric, initialValue: current);
        if (string.IsNullOrWhiteSpace(text))
            return;
        if (!double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value < 0 || value > 2_000_000)
        {
            await Shell.Current.DisplayAlertAsync("Set odometer", "That doesn't look like an odometer reading.", "OK");
            return;
        }
        // The trip in progress is already part of the cluster reading the driver just typed.
        session.Trips.SetOdometer(value - session.CurrentTrip.DistanceKm, DateTimeOffset.Now);
        Refresh();
    }

    [RelayCommand]
    async Task FilledUp()
    {
        var tank = session.Vehicle.FuelTankLitres;
        var choice = await Shell.Current.DisplayActionSheetAsync("Fuel", "Cancel", null,
            $"Filled to full ({F(tank, "0")} L)", "Enter litres in the tank…");
        double litres;
        if (choice?.StartsWith("Filled") == true)
        {
            litres = tank;
        }
        else if (choice?.StartsWith("Enter") == true)
        {
            var text = await Shell.Current.DisplayPromptAsync("Fuel in the tank", $"About how many litres are in the tank now (0–{F(tank, "0")})?",
                "Save", "Cancel", maxLength: 4, keyboard: Keyboard.Numeric);
            if (string.IsNullOrWhiteSpace(text) ||
                !double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out litres) || litres < 0 || litres > tank * 1.1)
                return;
        }
        else
        {
            return;
        }
        // The trip in progress is subtracted again as it goes on, so start from the amount before it.
        session.Trips.SetFuel(litres + session.CurrentTrip.FuelUsedLitres, DateTimeOffset.Now);
        Refresh();
    }

    [RelayCommand]
    async Task Reset()
    {
        if (!await Shell.Current.DisplayAlertAsync("End trip", "Save this trip and start a new one?", "End trip", "Cancel"))
            return;
        session.EndTrip();
        Refresh();
    }
}
