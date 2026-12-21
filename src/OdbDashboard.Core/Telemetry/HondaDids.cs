using System.Globalization;
using System.Text.RegularExpressions;

namespace OdbDashboard.Telemetry;

/// <summary>One value inside a Honda ReadDataByIdentifier answer.</summary>
/// <param name="Bit">First bit, counted MSB-first from the first data byte after "62 DID DID".</param>
/// <param name="Length">Width in bits.</param>
/// <param name="NullAbove">A raw (signed) value above this means "not available".</param>
public sealed record HondaSignal(
    MetricId Metric, int Bit, int Length,
    double Multiply = 1, double Divide = 1, double Add = 0,
    bool Signed = false, double? NullAbove = null)
{
    public double? Decode(IReadOnlyList<byte> data)
    {
        if ((Bit + Length + 7) / 8 > data.Count)
            return null;
        long raw = 0;
        for (var i = Bit; i < Bit + Length; i++)
            raw = (raw << 1) | (uint)((data[i / 8] >> (7 - i % 8)) & 1);
        if (Signed && Length > 1 && (raw & (1L << (Length - 1))) != 0)
            raw -= 1L << Length;
        if (NullAbove is { } max && raw > max)
            return null;
        return raw * Multiply / Divide + Add;
    }
}

/// <summary>
/// A read-only Honda module read (UDS service 22, ReadDataByIdentifier) on 29-bit CAN.
/// </summary>
/// <param name="Name">For the log.</param>
/// <param name="Module">Module address: 10 engine, 28 VSA (brakes), 60 instrument cluster.</param>
/// <param name="Did">Data identifier, 4 hex digits.</param>
/// <param name="Every">How often it is read.</param>
/// <param name="Core">Read on every screen; otherwise only while the Live tab is open.</param>
public sealed record HondaRead(string Name, string Module, string Did, TimeSpan Every, bool Core, IReadOnlyList<HondaSignal> Signals)
{
    /// <summary>Physical request header: priority DA, module, tester F1.</summary>
    public string Header => $"DA{Module}F1";

    /// <summary>The request as sent ("22" + DID).</summary>
    public string Request => "22" + Did;

    /// <summary>Decoded values, or null when the reply is not a positive answer to this DID.</summary>
    public IReadOnlyDictionary<MetricId, double>? Parse(string reply)
    {
        if (HondaDids.Data(reply, Did) is not { } data)
            return null;
        var values = new Dictionary<MetricId, double>();
        foreach (var signal in Signals)
            if (signal.Decode(data) is { } v && double.IsFinite(v))
                values[signal.Metric] = v;
        return values;
    }
}

/// <summary>
/// Extra values a Honda (7th-generation City, 2020+) shares beyond standard OBD-II: the cluster's fuel
/// level, odometer and outside temperature, VTEC, misfire counters, A/C, alternator, brake pressure.
/// Every read is a service 22 request for a fixed identifier — nothing is written or changed.
/// <para>
/// Source: OBDb Honda-City signal set (CC BY-SA 4.0), checked against the responses recorded from
/// a 2023 City. A read the car does not answer is dropped after a few tries.
/// </para>
/// </summary>
public static partial class HondaDids
{
    const string Engine = "10", Brakes = "28", Meter = "60";

    public static HondaRead FuelLevel { get; } = new("fuel level", Meter, "7029", TimeSpan.FromSeconds(20), true,
        [new(MetricId.FuelLevel, 96, 16, Divide: 100)]);   // litres (converted to % by the poller)

    public static HondaRead Odometer { get; } = new("odometer", Meter, "7022", TimeSpan.FromMinutes(1), true,
        [new(MetricId.Odometer, 48, 24)]);

    public static HondaRead OutsideTemperature { get; } = new("outside temperature", Meter, "7028", TimeSpan.FromSeconds(30), true,
        [new(MetricId.AmbientAirTemperature, 132, 12, Signed: true, NullAbove: 141)]);

    public static HondaRead Misfires { get; } = new("misfire counters", Engine, "2663", TimeSpan.FromSeconds(30), true,
    [
        new(MetricId.MisfiresCylinder1, 272, 16), new(MetricId.MisfiresCylinder2, 288, 16),
        new(MetricId.MisfiresCylinder3, 304, 16), new(MetricId.MisfiresCylinder4, 320, 16)
    ]);

    public static HondaRead Vtec { get; } = new("VTEC", Engine, "2612", TimeSpan.FromSeconds(1), false,
        [new(MetricId.VtecEngaged, 175, 1)]);

    // Not decoded: alternator (2610 bit 184 — 0 in every recording and on a 2025 City with the A/C
    // running) and knock control (2662 bit 80 — unit unknown, 0.5 at idle on a 2025 City).
    public static HondaRead AirCon { get; } = new("A/C", Engine, "2610", TimeSpan.FromSeconds(3), false,
        [new(MetricId.AcCompressor, 262, 1)]);

    public static HondaRead CamTiming { get; } = new("VTC", Engine, "2662", TimeSpan.FromSeconds(2), false,
        [new(MetricId.VtcDuty, 224, 8, Multiply: 100, Divide: 255)]);

    public static HondaRead BrakePressure { get; } = new("brake pressure", Brakes, "4005", TimeSpan.FromSeconds(1), false,
        [new(MetricId.BrakePressure, 56, 16, Add: -25)]);

    /// <summary>Everything, in priority order.</summary>
    public static IReadOnlyList<HondaRead> All { get; } =
        [FuelLevel, Odometer, OutsideTemperature, Misfires, Vtec, AirCon, BrakePressure, CamTiming];

    /// <summary>The service 22 requests the app may send (for the read-only guard).</summary>
    public static IReadOnlySet<string> Requests { get; } = All.Select(r => r.Request).ToHashSet(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"^[0-9A-F]:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex FrameIndex();

    /// <summary>
    /// The data bytes after "62 DID DID" in an adapter reply with headers off — a single line, or a
    /// multi-frame reply as "039 / 0: 62 70 29 … / 1: …" — or null when it is not a positive answer.
    /// </summary>
    public static IReadOnlyList<byte>? Data(string reply, string did)
    {
        var hi = byte.Parse(did[..2], NumberStyles.HexNumber);
        var lo = byte.Parse(did[2..4], NumberStyles.HexNumber);
        var bytes = new List<byte>();
        int? expected = null;
        foreach (var raw in reply.Split(['\r', '\n', '⏎', '>'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var line = raw.Trim();
            // The byte-count line of a multi-frame reply ("039").
            if (line.Length == 3 && !line.Contains(' ') && int.TryParse(line, NumberStyles.HexNumber, null, out var count))
            {
                expected = count;
                continue;
            }
            line = FrameIndex().Replace(line, "");
            foreach (var token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Length != 2 || !byte.TryParse(token, NumberStyles.HexNumber, null, out var b))
                    return null;   // NO DATA, CAN ERROR, "?" …
                bytes.Add(b);
            }
        }
        if (expected is { } n && n < bytes.Count)
            bytes.RemoveRange(n, bytes.Count - n);   // padding in the last frame
        for (var i = 0; i + 2 < bytes.Count; i++)
            if (bytes[i] == 0x62 && bytes[i + 1] == hi && bytes[i + 2] == lo)
                return bytes.GetRange(i + 3, bytes.Count - i - 3);
        return null;
    }
}
