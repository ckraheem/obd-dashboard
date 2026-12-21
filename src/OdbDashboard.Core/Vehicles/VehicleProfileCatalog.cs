namespace OdbDashboard.Vehicles;

/// <summary>
/// Built-in vehicle profiles. Phase 1 ships the Honda City 2025 GCC LX; add a new car by adding a
/// <see cref="VehicleProfile"/> here (or loading one from JSON) — nothing else in the app is car-specific.
/// </summary>
public static class VehicleProfileCatalog
{
    /// <summary>
    /// 2025 Honda City sedan, GCC specification, LX trim.
    /// </summary>
    /// <remarks>
    /// Figures from GCC dealer/listing spec sheets (Kuwait, KSA, UAE), which agree on 1.5 L / 4 cyl /
    /// CVT / FWD / 40 L tank and quote 119–121 hp with 145 N·m. Confirm against the owner's manual and
    /// the tyre placard on the B-pillar: the tyre size in particular varies by trim and market.
    /// OBD-II is ISO 15765-4 CAN at 500 kbaud; the address width (11-bit protocol 6 or 29-bit protocol 7) is detected on first connect and remembered.
    /// </remarks>
    public static VehicleProfile HondaCity2025GccLx { get; } = new()
    {
        Id = "honda-city-2025-gcc-lx",
        Make = "Honda",
        Model = "City",
        ModelYear = 2025,
        Trim = "LX",
        Market = "GCC",

        EngineCode = "1.5 L DOHC i-VTEC (L15)",
        DisplacementLitres = 1.498,
        Cylinders = 4,
        IsTurbocharged = false,
        PeakPowerKw = 89,          // 121 PS
        PeakPowerRpm = 6600,
        PeakTorqueNm = 145,
        PeakTorqueRpm = 4300,
        IdleRpm = 750,
        RedlineRpm = 6500,
        TachometerMaxRpm = 8000,
        SpeedometerMaxKph = 220,

        FuelTankLitres = 40,
        StoichiometricAfr = 14.7,
        FuelDensityGramsPerLitre = 745,
        VolumetricEfficiency = 0.85,

        Transmission = TransmissionKind.Cvt,
        TyreSize = "185/60 R15",
        // π × (15 in × 25.4 + 2 × 0.60 × 185 mm) ≈ 1.894 m, less ~3 % for a loaded tyre.
        TyreRollingCircumferenceMetres = 1.84,

        // Confirmed on the car: ISO 15765-4 CAN 29-bit 500 kbaud (ELM protocol 7; engine ECU address 10).
        // Pinned so the adapter does not search; if the car stays silent the app alternates with a search.
        ObdProtocol = "7",

        CoolantWarnCelsius = 105,
        CoolantDangerCelsius = 112,
        FuelTrimWarnPercent = 10,
        FuelTrimDangerPercent = 20,
        LowFuelWarnPercent = 15,

        Notes =
        [
            "Confirmed on the car (Nov 2026, Vgate iCar Pro 2S over classic Bluetooth): ISO 15765-4 CAN 29-bit 500 kbaud (ELM protocol 7), engine ECU address 10, about 20 live values.",
            "Several modules (engine, CVT, …) answer each broadcast request; negative replies from the others are filtered out so the engine's answer is used.",
            "Coolant, intake air and MAF come only through the multi-sensor PIDs 67 / 68 / 66 — the engine does not answer the classic 05 / 0F / 10.",
            "Fuel level (PID 2F) is not reported: the dashboard estimates it from the last \"Filled up\" on the Trip tab minus the fuel it measures.",
            "Honda engine ECUs commonly do not answer fuel rate (015E) or odometer (01A6); the dashboard derives fuel flow from MAF or manifold pressure instead.",
            "The upstream sensor is a wide-band air/fuel sensor, so it is read as lambda (PID 24–2B / 34–3B), not as 0–1 V narrowband.",
            "Tyre size is assumed 185/60 R15 — check the door-pillar placard and adjust if your car has 16-inch wheels.",
            "CVT fluid temperature and other Honda-specific values need mode 22 requests to the transmission ECU and are not part of phase 1."
        ]
    };

    /// <summary>
    /// Any OBD-II car (petrol, 2008 or newer for CAN). Nothing is pinned: the adapter searches for the
    /// protocol on the first connect and the app remembers what worked. Which values appear depends
    /// only on what the car answers. Tank size, engine size and redline are entered by the driver
    /// (<see cref="Customize"/>); the defaults suit a typical 1.5–2.0 L family car.
    /// </summary>
    public static VehicleProfile Generic { get; } = new()
    {
        Id = "generic",
        Make = "Other car",
        Model = "(any OBD-II)",
        ModelYear = 0,
        IsGeneric = true,
        EngineCode = "Engine size and tank entered by you",
        DisplacementLitres = 1.6,
        Cylinders = 4,
        IdleRpm = 750,
        RedlineRpm = 6500,
        TachometerMaxRpm = 8000,
        SpeedometerMaxKph = 240,
        FuelTankLitres = 50,
        Transmission = TransmissionKind.Automatic,
        TyreRollingCircumferenceMetres = 1.95,
        ObdProtocol = null,
        Notes =
        [
            "Works with any OBD-II petrol car: the app reads whatever standard values the car reports.",
            "Enter the tank size and engine size so fuel use, km/L and range are right.",
            "Brand-specific values (gearbox temperature, tyre pressures, real fuel level on some cars) need brand profiles and are not included."
        ]
    };

    /// <summary>The generic profile with the driver's own figures (anything null keeps the default).</summary>
    public static VehicleProfile Customize(VehicleProfile profile, double? tankLitres, double? displacementLitres, int? redlineRpm)
    {
        var redline = redlineRpm is >= 3000 and <= 10000 ? redlineRpm.Value : profile.RedlineRpm;
        return profile with
        {
            FuelTankLitres = tankLitres is >= 10 and <= 200 ? tankLitres.Value : profile.FuelTankLitres,
            DisplacementLitres = displacementLitres is >= 0.6 and <= 8 ? displacementLitres.Value : profile.DisplacementLitres,
            RedlineRpm = redline,
            TachometerMaxRpm = Math.Max(profile.TachometerMaxRpm, (int)Math.Ceiling((redline + 1000) / 1000.0) * 1000)
        };
    }

    public static IReadOnlyList<VehicleProfile> All { get; } = [HondaCity2025GccLx, Generic];

    public static VehicleProfile Default => HondaCity2025GccLx;

    public static VehicleProfile? Find(string? id) => All.FirstOrDefault(x => x.Id == id);
}
