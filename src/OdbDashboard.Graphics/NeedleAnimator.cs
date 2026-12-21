using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// Makes needles (and value arcs) glide to a new reading instead of jumping, like a real instrument.
/// Only the needle moves smoothly; the big number always shows the exact reading.
/// <para>
/// Each frame moves the shown value a fixed share of the way to the reading (exponential easing, so
/// it slows as it arrives). The host draws one frame per reading as before and, while
/// <see cref="IsAnimating"/> is true, a few more at its own frame rate; once the needle has arrived,
/// nothing more is drawn until the next reading.
/// </para>
/// </summary>
public sealed class NeedleAnimator
{
    readonly Dictionary<MetricId, double> shown = [];
    DateTime last = DateTime.MinValue;
    double dt;
    bool moving;

    /// <summary>Time constant: ~63 % of the way there after this long, settled after about 3×.</summary>
    public TimeSpan Smoothing { get; set; } = TimeSpan.FromMilliseconds(110);

    /// <summary>Turn off to draw readings exactly as they come (screenshots, tests).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>A needle is still travelling: the host should draw another frame soon.</summary>
    public bool IsAnimating { get; private set; }

    public void BeginFrame()
    {
        var now = DateTime.UtcNow;
        // A long gap since the last frame (screen idle until this reading) counts as one short step,
        // so the needle starts its glide from where it was instead of jumping most of the way.
        dt = last == DateTime.MinValue ? 0 : Math.Clamp((now - last).TotalSeconds, 0, 0.06);
        last = now;
        moving = false;
    }

    public void EndFrame() => IsAnimating = moving;

    /// <summary>Where to draw the needle for <paramref name="id"/> this frame.</summary>
    public double? Value(MetricId id, double? target, double range)
    {
        if (target is not { } t)
        {
            shown.Remove(id);
            return null;
        }
        if (!Enabled || !shown.TryGetValue(id, out var current))
        {
            shown[id] = t;
            return t;
        }
        var k = 1 - Math.Exp(-dt / Smoothing.TotalSeconds);
        current += (t - current) * k;
        if (Math.Abs(t - current) < Math.Max(range, 1) * 0.002)
            current = t;
        else
            moving = true;
        shown[id] = current;
        return current;
    }
}
