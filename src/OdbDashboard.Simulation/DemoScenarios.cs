using Shiny.Obd.Emulator;

namespace OdbDashboard.Simulation;

/// <summary>Driving scenarios shaped like everyday GCC driving, for demo mode and tests.</summary>
public static class DemoScenarios
{
    /// <summary>
    /// A loop around town and onto a 120 km/h highway: lights, a roundabout, a highway merge and cruise.
    /// Pulls away within a second so a demo is moving straight away.
    /// </summary>
    public static DrivingScenario GccCommute { get; } = new()
    {
        Name = "GCC commute",
        Summary = "Lights, roundabout, highway merge to 120 km/h, cruise, exit, traffic",
        Loops = true,
        Steps =
        [
            new("Pulling away", DrivingAction.Accelerate, 60, 9),
            new("Into the roundabout", DrivingAction.Brake, 30, 4),
            new("Round the roundabout", DrivingAction.Cruise, 30, 5),
            new("Merging onto the highway", DrivingAction.Accelerate, 120, 14),
            new("Cruising at 120", DrivingAction.Cruise, 120, 45),
            new("Lifting off for the exit", DrivingAction.Coast, 80, 10),
            new("Exit ramp", DrivingAction.Brake, 50, 6),
            new("Service road", DrivingAction.Cruise, 50, 15),
            new("Red light", DrivingAction.Brake, 0, 6),
            new("Waiting at the light", DrivingAction.Idle, 0, 12),
        ]
    };

    /// <summary>Standing start to 100 km/h and back — for the 0–100 timer.</summary>
    public static DrivingScenario Launch { get; } = new()
    {
        Name = "Launch",
        Summary = "Full-throttle 0–100 km/h, then brake to a stop",
        Loops = true,
        Steps =
        [
            new("Staged", DrivingAction.Idle, 0, 2),
            new("Full throttle", DrivingAction.Accelerate, 105, 12),
            new("Braking", DrivingAction.Brake, 0, 6),
        ]
    };

    public static IReadOnlyList<DrivingScenario> All { get; } =
        [GccCommute, Launch, DrivingScenarioCatalog.CityDriving, DrivingScenarioCatalog.BusyHighway, DrivingScenarioCatalog.WarmIdle];
}
