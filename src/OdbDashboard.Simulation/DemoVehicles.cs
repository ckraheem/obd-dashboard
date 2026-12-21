using Shiny.Obd.Emulator;

namespace OdbDashboard.Simulation;

/// <summary>Emulator stand-ins for the profiles in <c>VehicleProfileCatalog</c>.</summary>
public static class DemoVehicles
{
    /// <summary>
    /// A 2025 Honda City GCC LX as the emulator plays it: Shiny's Civic model resized to the City's
    /// 1.5 L / 89 kW / 40 L, a CVT-like spread of ratios, and the PIDs Honda engine ECUs typically
    /// leave out (fuel rate, odometer, oil temperature, torque) switched off, so fuel flow is derived from
    /// MAF ÷ AFR exactly as it will be on a car without PID 5E. (Speed-density — the fallback for a car
    /// with no MAF either — is covered by unit tests; the emulator's manifold-pressure model is too
    /// coarse at cruise to make a believable demo from it.)
    /// </summary>
    /// <remarks>
    /// The PID set is an educated stand-in until the real car has been scanned. After the first drive,
    /// replace <see cref="EmulatedVehicle.UnsupportedPids"/> with what the car actually reported.
    /// </remarks>
    public static EmulatedVehicle HondaCity2025Gcc { get; } = VehicleCatalog.HondaCivic with
    {
        Name = "2025 Honda City LX (GCC)",
        Note = "Demo vehicle — modelled, not recorded from a real car",
        DisplacementLitres = 1.498,
        PeakPowerWatts = 89_000,
        MassKg = 1_150,
        TankLitres = 40,
        IdleRpm = 750,
        // CVT stand-in: a dense ladder (engine rpm per km/h) so engine speed rises smoothly with road speed.
        GearRatios = [110, 85, 66, 52, 41, 33, 27, 23, 20, 18],
        ShiftFloorRpm = 1_400,
        ShiftCeilingRpm = 2_600,
        DownshiftRpm = 1_200,
        UnsupportedPids = [0x5C, 0x5E, 0x61, 0x62, 0x63, 0x64, 0x7F, 0xA6]
    };
}
