using System.Globalization;

namespace OdbDashboard.Telemetry;

/// <summary>How one metric is labelled, scaled on a gauge and judged.</summary>
public sealed record MetricDefinition
{
    public required MetricId Id { get; init; }
    public required string Label { get; init; }
    public required string ShortLabel { get; init; }
    public required string Unit { get; init; }
    public required MetricCategory Category { get; init; }
    public required PollTier Tier { get; init; }

    /// <summary>Gauge range. Values outside are clamped on the gauge only, never in the data.</summary>
    public required double Minimum { get; init; }
    public required double Maximum { get; init; }
    public int Decimals { get; init; }

    public double? WarnLow { get; init; }
    public double? WarnHigh { get; init; }
    public double? DangerLow { get; init; }
    public double? DangerHigh { get; init; }

    /// <summary>The mode 01 PID this is read from; null for derived metrics.</summary>
    public byte? Pid { get; init; }

    /// <summary>For on/off values: the text for 0, 1, … instead of a number.</summary>
    public IReadOnlyList<string>? States { get; init; }

    /// <summary>The state text for an on/off value, or null for an ordinary number.</summary>
    public string? StateText(double? value) =>
        States is { } states && value is { } v && v >= 0 && v < states.Count ? states[(int)v] : null;

    /// <summary>One-line explanation for the detail sheet.</summary>
    public string? Description { get; init; }

    public MetricLevel Evaluate(double? value)
    {
        if (value is not { } v || double.IsNaN(v))
            return MetricLevel.Unknown;

        if (v >= DangerHigh || v <= DangerLow)
            return MetricLevel.Danger;

        if (v >= WarnHigh || v <= WarnLow)
            return MetricLevel.Warning;

        return MetricLevel.Normal;
    }

    /// <summary>Position of the value across the gauge range, 0..1 (clamped).</summary>
    public double Fraction(double value)
    {
        if (Maximum <= Minimum)
            return 0;
        return Math.Clamp((value - Minimum) / (Maximum - Minimum), 0, 1);
    }

    /// <summary>Formats a reading; an absent reading is an em dash, never "0".</summary>
    public string Format(double? value) => value is { } v && !double.IsNaN(v)
        ? v.ToString("F" + Decimals, CultureInfo.InvariantCulture)
        : "—";
}
