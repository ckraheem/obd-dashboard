using OdbDashboard.App.Services;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;
using Shiny.AppFunctions;

namespace OdbDashboard.App.AppFunctions;

// Questions an assistant (Gemini on Android 16+, Siri on iOS) can ask the app. Each answers in one
// plain sentence, from the live readings while connected to the car, otherwise from what the app
// stored on the last drive. Read-only: nothing here talks to the car or changes anything.

[AppFunction("get_fuel_status", Title = "Fuel level", Description = "How much fuel is in the car's tank and the estimated driving range in kilometres")]
[AppShortcut("What's my fuel level in ${applicationName}", ShortTitle = "Fuel level", SystemImage = "fuelpump")]
public record GetFuelStatus : IAppFunction<string>;

[AppFunction("get_car_status", Title = "Car status", Description = "Current speed, engine rpm, coolant temperature, outside temperature, battery voltage and odometer of the car")]
[AppShortcut("How is my car doing in ${applicationName}", ShortTitle = "Car status", SystemImage = "car")]
public record GetCarStatus : IAppFunction<string>;

[AppFunction("get_engine_health", Title = "Engine health", Description = "Whether the car has a check-engine warning, trouble codes, misfires or a high engine temperature")]
[AppShortcut("Is my engine OK in ${applicationName}", ShortTitle = "Engine health", SystemImage = "engine.combustion")]
public record GetEngineHealth : IAppFunction<string>;

[AppFunction("get_trip_summary", Title = "Trip summary", Description = "Distance, fuel used and average fuel economy of the current drive, or of the last recorded drive")]
[AppShortcut("How was my trip in ${applicationName}", ShortTitle = "Trip summary", SystemImage = "road.lanes")]
public record GetTripSummary : IAppFunction<string>;

/// <summary>Shared wording for the answers.</summary>
static class CarAnswers
{
    public static bool Live(ObdSession s) => s.Link == LinkState.Live;

    public const string NotConnected = "The dashboard is not connected to the car right now.";

    public static string Say(AppFunctionContext context, string text)
    {
        context.Say(text);
        return text;
    }
}

public class GetFuelStatusHandler(ObdSession session) : IAppFunctionHandler<GetFuelStatus, string>
{
    public Task<string> Handle(GetFuelStatus request, AppFunctionContext context, CancellationToken ct)
    {
        var tank = session.Vehicle.FuelTankLitres;
        string text;
        if (CarAnswers.Live(session) && session.Latest[MetricId.FuelLevel] is { } percent)
        {
            var litres = percent / 100 * tank;
            var range = session.Latest[MetricId.EstimatedRange];
            var estimate = session.Poller?.FuelFromCar == true ? "" : " (estimated)";
            text = $"About {litres:0} litres of fuel, {percent:0} percent of the tank{estimate}"
                 + (range is { } r ? $", good for roughly {r:0} kilometres." : ".");
        }
        else if (session.Trips.EstimatedFuelLitres() is { } stored)
        {
            var average = session.Trips.RecentConsumption() ?? DerivedMetrics.DefaultAverageConsumption;
            text = $"{CarAnswers.NotConnected} On the last drive the tank had about {stored:0} litres, roughly {stored / average * 100:0} kilometres of range.";
        }
        else
        {
            text = $"{CarAnswers.NotConnected} No fuel reading has been stored yet.";
        }
        return Task.FromResult(CarAnswers.Say(context, text));
    }
}

public class GetCarStatusHandler(ObdSession session) : IAppFunctionHandler<GetCarStatus, string>
{
    public Task<string> Handle(GetCarStatus request, AppFunctionContext context, CancellationToken ct)
    {
        var s = session.Latest;
        var parts = new List<string>();
        if (CarAnswers.Live(session))
        {
            if (s[MetricId.VehicleSpeed] is { } speed) parts.Add(speed < 1 ? "the car is standing still" : $"speed {speed:0} kilometres per hour");
            if (s[MetricId.EngineRpm] is { } rpm) parts.Add($"engine at {rpm:0} rpm");
            if (s[MetricId.CoolantTemperature] is { } coolant) parts.Add($"coolant {coolant:0} degrees");
            if (s[MetricId.AmbientAirTemperature] is { } outside) parts.Add($"outside {outside:0} degrees");
            if (s[MetricId.ControlModuleVoltage] is { } volts) parts.Add($"battery {volts:0.0} volts");
        }
        if (session.OdometerKm is { } odo) parts.Add($"odometer {odo:0} kilometres");
        var text = CarAnswers.Live(session)
            ? parts.Count > 0 ? "Connected to the car: " + string.Join(", ", parts) + "." : "Connected to the car, but no readings yet."
            : CarAnswers.NotConnected + (parts.Count > 0 ? " Last known " + string.Join(", ", parts) + "." : "");
        return Task.FromResult(CarAnswers.Say(context, text));
    }
}

public class GetEngineHealthHandler(ObdSession session) : IAppFunctionHandler<GetEngineHealth, string>
{
    public Task<string> Handle(GetEngineHealth request, AppFunctionContext context, CancellationToken ct)
    {
        if (!CarAnswers.Live(session))
            return Task.FromResult(CarAnswers.Say(context, $"{CarAnswers.NotConnected} Engine health can only be checked while connected."));

        var s = session.Latest;
        var problems = new List<string>();
        if (session.TroubleCodeCount > 0)
            problems.Add(session.TroubleCodeCount == 1 ? "one trouble code is stored" : $"{session.TroubleCodeCount} trouble codes are stored");
        else if (session.MilOn)
            problems.Add("the check-engine light is on");
        var misfires = Enumerable.Range(0, 4).Sum(i => s[MetricId.MisfiresCylinder1 + i] ?? 0);
        if (misfires > 0)
            problems.Add($"the engine has counted {misfires:0} misfires");
        if (session.ActiveAlert is not null && s[MetricId.CoolantTemperature] is { } hot)
            problems.Add($"the engine is running hot at {hot:0} degrees");

        var coolantText = s[MetricId.CoolantTemperature] is { } c ? $" Coolant is at {c:0} degrees." : "";
        var text = problems.Count == 0
            ? $"The engine looks healthy: no trouble codes and no misfires.{coolantText}"
            : $"Attention: {string.Join(", and ", problems)}. Open the Health tab in the app for details.";
        return Task.FromResult(CarAnswers.Say(context, text));
    }
}

public class GetTripSummaryHandler(ObdSession session) : IAppFunctionHandler<GetTripSummary, string>
{
    public Task<string> Handle(GetTripSummary request, AppFunctionContext context, CancellationToken ct)
    {
        var trip = session.CurrentTrip;
        string text;
        if (trip.DistanceKm >= 0.2)
        {
            text = $"This drive: {trip.DistanceKm:0.0} kilometres in {trip.Duration.TotalMinutes:0} minutes, {trip.FuelUsedLitres:0.0} litres of fuel"
                 + (trip.AverageEconomy is { } e ? $", averaging {e:0.0} kilometres per litre." : ".");
        }
        else if (session.Trips.Trips.FirstOrDefault() is { } last)
        {
            text = $"The last drive on {last.Started.LocalDateTime:d MMMM} was {last.DistanceKm:0.0} kilometres using {last.FuelUsedLitres:0.0} litres"
                 + (last.Economy is { } e ? $", {e:0.0} kilometres per litre." : ".");
        }
        else
        {
            text = "No drive has been recorded yet.";
        }
        return Task.FromResult(CarAnswers.Say(context, text));
    }
}
