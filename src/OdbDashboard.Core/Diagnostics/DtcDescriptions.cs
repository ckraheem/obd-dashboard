namespace OdbDashboard.Diagnostics;

/// <summary>
/// Plain-language text for the codes a petrol Honda most commonly sets. Unknown codes get null —
/// the UI then shows the code with its system and a "look up" link rather than inventing a meaning.
/// </summary>
public static class DtcDescriptions
{
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        // Fuel & air metering
        ["P0101"] = "Mass air flow sensor range/performance",
        ["P0102"] = "Mass air flow sensor circuit low",
        ["P0106"] = "Manifold absolute pressure sensor range/performance",
        ["P0107"] = "Manifold absolute pressure sensor circuit low",
        ["P0108"] = "Manifold absolute pressure sensor circuit high",
        ["P0112"] = "Intake air temperature sensor circuit low",
        ["P0113"] = "Intake air temperature sensor circuit high",
        ["P0116"] = "Engine coolant temperature sensor range/performance",
        ["P0117"] = "Engine coolant temperature sensor circuit low",
        ["P0118"] = "Engine coolant temperature sensor circuit high",
        ["P0122"] = "Throttle position sensor A circuit low",
        ["P0123"] = "Throttle position sensor A circuit high",
        ["P0128"] = "Coolant below thermostat regulating temperature (thermostat stuck open)",
        ["P0134"] = "O₂ sensor no activity (bank 1 sensor 1)",
        ["P0137"] = "O₂ sensor circuit low voltage (bank 1 sensor 2)",
        ["P0138"] = "O₂ sensor circuit high voltage (bank 1 sensor 2)",
        ["P0139"] = "O₂ sensor slow response (bank 1 sensor 2)",
        ["P0171"] = "System too lean (bank 1) — vacuum leak, dirty MAF/MAP or weak fuel delivery",
        ["P0172"] = "System too rich (bank 1)",
        ["P0221"] = "Throttle position sensor B range/performance",
        ["P0222"] = "Throttle position sensor B circuit low",
        ["P0223"] = "Throttle position sensor B circuit high",

        // Ignition & misfire
        ["P0300"] = "Random/multiple cylinder misfire",
        ["P0301"] = "Cylinder 1 misfire",
        ["P0302"] = "Cylinder 2 misfire",
        ["P0303"] = "Cylinder 3 misfire",
        ["P0304"] = "Cylinder 4 misfire",
        ["P0325"] = "Knock sensor circuit (bank 1)",
        ["P0335"] = "Crankshaft position sensor A circuit",
        ["P0340"] = "Camshaft position sensor A circuit",
        ["P0341"] = "Camshaft position sensor A range/performance",
        ["P0351"] = "Ignition coil A primary/secondary circuit",
        ["P0352"] = "Ignition coil B primary/secondary circuit",
        ["P0353"] = "Ignition coil C primary/secondary circuit",
        ["P0354"] = "Ignition coil D primary/secondary circuit",

        // Emissions
        ["P0420"] = "Catalyst efficiency below threshold (bank 1)",
        ["P0441"] = "EVAP system incorrect purge flow",
        ["P0451"] = "EVAP pressure sensor range/performance",
        ["P0455"] = "EVAP system large leak — often a loose fuel cap",
        ["P0456"] = "EVAP system very small leak",
        ["P0496"] = "EVAP high purge flow",
        ["P0497"] = "EVAP low purge flow",

        // Idle, speed, electrical
        ["P0500"] = "Vehicle speed sensor A",
        ["P0505"] = "Idle air control system",
        ["P0506"] = "Idle speed lower than expected",
        ["P0507"] = "Idle speed higher than expected",
        ["P0562"] = "System voltage low",
        ["P0563"] = "System voltage high",
        ["P0601"] = "ECU internal control module memory checksum error",
        ["P0700"] = "Transmission control system malfunction — read the transmission ECU",
        ["P0715"] = "Input/turbine speed sensor A circuit",
        ["P0720"] = "Output speed sensor circuit",
        ["P0740"] = "Torque converter clutch circuit",
        ["P0847"] = "Transmission fluid pressure sensor/switch B circuit low",
        ["P0848"] = "Transmission fluid pressure sensor/switch B circuit high",

        // VVT / cam timing (i-VTEC / VTC)
        ["P0010"] = "Intake camshaft position actuator circuit (VTC)",
        ["P0011"] = "Intake camshaft timing over-advanced (VTC)",
        ["P0014"] = "Exhaust camshaft timing over-advanced",
        ["P0016"] = "Crankshaft/camshaft position correlation",
        ["P2646"] = "Rocker arm actuator system performance (VTEC) — check oil level and VTEC solenoid screen",
        ["P2647"] = "Rocker arm actuator system stuck on (VTEC)",

        // Network
        ["U0001"] = "High-speed CAN communication bus",
        ["U0100"] = "Lost communication with engine ECU",
        ["U0101"] = "Lost communication with transmission ECU",
        ["U0121"] = "Lost communication with ABS module",
        ["U0155"] = "Lost communication with instrument cluster",
    };

    public static string? Describe(string code) => Known.TryGetValue(code, out var d) ? d : null;
}
