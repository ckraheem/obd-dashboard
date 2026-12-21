namespace OdbDashboard.Telemetry;

/// <summary>
/// Fuel level from a Honda instrument cluster (the "meter", ECU DA60 on 29-bit CAN). The engine on
/// the 7th-generation City does not report OBD PID 2F, but the cluster answers a read-only
/// ReadDataByIdentifier request for DID 7029 with the litres the tank holds — the same number its
/// own fuel gauge and range use. See <see cref="HondaDids"/> for the other values.
/// </summary>
public static class HondaMeter
{
    /// <summary>The cluster's physical request header (29-bit, tester F1 → module 60).</summary>
    public static string Header => HondaDids.FuelLevel.Header;

    /// <summary>ReadDataByIdentifier 7029 (fuel level).</summary>
    public const string FuelLevelRequest = "227029";

    /// <summary>
    /// Litres in the tank from the adapter's reply (headers off; single line, or a multi-frame
    /// reply as "039 / 0: 62 70 29 … / 1: …"), or null when it is not a positive 7029 answer.
    /// </summary>
    public static double? ParseFuelLitres(string reply) =>
        HondaDids.FuelLevel.Parse(reply)?.GetValueOrDefault(MetricId.FuelLevel, double.NaN) is { } l && l is >= 0 and <= 200 ? l : null;
}
