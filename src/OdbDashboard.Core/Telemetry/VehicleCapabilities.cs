using Shiny.Obd.Commands;

namespace OdbDashboard.Telemetry;

/// <summary>
/// What this particular car answers, learned once per connection. Polling only ever asks for PIDs in
/// <see cref="SupportedPids"/>; an unsupported PID would just burn a round trip on NO DATA.
/// </summary>
public sealed class VehicleCapabilities
{
    public required IReadOnlySet<byte> SupportedPids { get; init; }

    /// <summary>Null when the car answers neither 0113 nor 011D.</summary>
    public OxygenSensorLayout? OxygenSensorLayout { get; init; }

    /// <summary>Mode 01 PID for the upstream (B1S1) wide-band reading, if the car has one.</summary>
    public byte? UpstreamLambdaPid { get; init; }

    /// <summary>Sensor index (1–8) of the upstream sensor.</summary>
    public int? UpstreamSensorIndex { get; init; }

    /// <summary>Sensor index (1–8) of the downstream (B1S2) narrow-band sensor.</summary>
    public int? DownstreamSensorIndex { get; init; }

    /// <summary>Engine reference torque in N·m (0163). Constant; read once.</summary>
    public int? ReferenceTorqueNm { get; init; }

    /// <summary>J1979 fuel-type name (0151), or null when the car does not say.</summary>
    public string? FuelType { get; init; }

    /// <summary>The ELM protocol number the adapter settled on — persist it and pin it next time.</summary>
    public string? NegotiatedProtocol { get; init; }

    /// <summary>ATSH header requests go to when only the engine is addressed (e.g. "DA10F1"); null = broadcast.</summary>
    public string? EngineHeader { get; init; }

    /// <summary>The adapter command that goes back to broadcasting to every module (for trouble codes).</summary>
    public string? BroadcastHeaderCommand => EngineHeader is null ? null : EngineHeader.Length == 3 ? "ATSH7DF" : "ATSHDB33F1";

    public bool Supports(byte pid) => SupportedPids.Contains(pid);

    public static VehicleCapabilities None { get; } = new() { SupportedPids = new HashSet<byte>() };
}
