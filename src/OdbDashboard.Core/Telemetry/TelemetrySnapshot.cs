using System.Collections.ObjectModel;
using Shiny.Obd.Commands;

namespace OdbDashboard.Telemetry;

/// <summary>
/// One immutable view of the car after a poll cycle. A metric missing from <see cref="Values"/> is
/// <em>unknown</em> (unsupported, not yet read, or failed) — never zero.
/// </summary>
public sealed class TelemetrySnapshot
{
    public static TelemetrySnapshot Empty { get; } = new(DateTimeOffset.MinValue, 0, new Dictionary<MetricId, double>(), TripSummary.Empty, null);

    public TelemetrySnapshot(
        DateTimeOffset timestamp,
        long cycle,
        IDictionary<MetricId, double> values,
        TripSummary trip,
        FuelSystemState? fuelSystemState)
    {
        Timestamp = timestamp;
        Cycle = cycle;
        Values = new ReadOnlyDictionary<MetricId, double>(new Dictionary<MetricId, double>(values));
        Trip = trip;
        FuelSystemState = fuelSystemState;
    }

    public DateTimeOffset Timestamp { get; }
    public long Cycle { get; }
    public IReadOnlyDictionary<MetricId, double> Values { get; }
    public TripSummary Trip { get; }
    public FuelSystemState? FuelSystemState { get; }

    public double? this[MetricId id] => Values.TryGetValue(id, out var v) ? v : null;

    public bool Has(MetricId id) => Values.ContainsKey(id);

    public bool EngineRunning => this[MetricId.EngineRpm] > 300;

    public static string Describe(FuelSystemState? state) => state switch
    {
        Shiny.Obd.Commands.FuelSystemState.ClosedLoop => "Closed loop",
        Shiny.Obd.Commands.FuelSystemState.ClosedLoopWithFault => "Closed loop (fault)",
        Shiny.Obd.Commands.FuelSystemState.OpenLoopEngineCold => "Open loop · warming up",
        Shiny.Obd.Commands.FuelSystemState.OpenLoopLoadOrDeceleration => "Open loop · load / fuel cut",
        Shiny.Obd.Commands.FuelSystemState.OpenLoopSystemFailure => "Open loop · fault",
        Shiny.Obd.Commands.FuelSystemState.Off => "Off",
        _ => "—"
    };
}
