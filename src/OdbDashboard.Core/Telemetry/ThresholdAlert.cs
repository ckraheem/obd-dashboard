namespace OdbDashboard.Telemetry;

/// <summary>
/// "Tell me when this crosses a limit": raised once when a reading reaches the limit, active until it
/// falls a few units back below (so a needle hovering on the line does not alert every second), and
/// announced again while it stays high only after <see cref="RepeatAfter"/>.
/// </summary>
public sealed class ThresholdAlert(double hysteresis = 3)
{
    public double Limit { get; set; }
    public bool Enabled { get; set; } = true;
    public TimeSpan RepeatAfter { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>The reading is at or above the limit (and has not yet dropped back below it).</summary>
    public bool Active { get; private set; }

    /// <summary>Highest reading while active.</summary>
    public double? Peak { get; private set; }

    DateTimeOffset announcedAt = DateTimeOffset.MinValue;

    /// <summary>Feeds a reading; true when the driver should be told now.</summary>
    public bool Update(double? value, DateTimeOffset now)
    {
        if (!Enabled || value is not { } v || double.IsNaN(v))
        {
            if (!Enabled)
                Reset();
            return false;
        }
        if (Active && v < Limit - hysteresis)
        {
            Reset();
            return false;
        }
        if (!Active && v < Limit)
            return false;

        var first = !Active;
        Active = true;
        Peak = Math.Max(Peak ?? v, v);
        if (!first && now - announcedAt < RepeatAfter)
            return false;
        announcedAt = now;
        return true;
    }

    public void Reset()
    {
        Active = false;
        Peak = null;
        announcedAt = DateTimeOffset.MinValue;
    }
}
