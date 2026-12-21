using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// Stacked real-time charts, one per system. A chart appears only when the car reports at least one
/// of its series. Two columns on wide screens, one on phones.
/// </summary>
public sealed class LiveChartsDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Extra series colours beyond the two accent colours.</summary>
    public static readonly Color Violet = Color.FromArgb("#9B8CFF");
    public static readonly Color Pink = Color.FromArgb("#FF6FB5");
    public static readonly Color Orange = Color.FromArgb("#FF9F43");

    public IReadOnlyList<ChartSpec> Charts()
    {
        var t = Theme;
        return
        [
            new() { Title = "ENGINE & ROAD SPEED", Window = Window, Series = [new(MetricId.EngineRpm, t.AccentStart), new(MetricId.VehicleSpeed, t.AccentEnd)] },
            new()
            {
                Title = "DRIVER INPUT", Window = Window, SharedScale = true, FixedRange = (0, 100),
                Series = [new(MetricId.AcceleratorPedal, t.AccentEnd), new(MetricId.RelativeThrottle, t.AccentStart), new(MetricId.AbsoluteThrottle, t.AccentStart), new(MetricId.EngineLoad, Violet)]
            },
            new() { Title = "FUEL", Window = Window, Series = [new(MetricId.FuelFlow, Orange), new(MetricId.InstantEconomy, t.AccentEnd)] },
            new()
            {
                Title = "MIXTURE · FUEL TRIMS", Window = Window, SharedScale = true, ZeroLine = true,
                Series = [new(MetricId.ShortTermFuelTrimBank1, t.AccentStart), new(MetricId.LongTermFuelTrimBank1, Pink)]
            },
            new()
            {
                Title = "TEMPERATURES", Window = Window, SharedScale = true,
                Series = [new(MetricId.CoolantTemperature, Orange), new(MetricId.IntakeAirTemperature, t.AccentStart), new(MetricId.EngineOilTemperature, Pink)]
            },
            new() { Title = "AIR & IGNITION", Window = Window, Series = [new(MetricId.IntakeManifoldPressure, t.AccentStart), new(MetricId.TimingAdvance, Violet)] },
            new() { Title = "OXYGEN SENSORS", Window = Window, Series = [new(MetricId.UpstreamLambda, t.AccentEnd), new(MetricId.DownstreamO2Voltage, Violet)] },
            new() { Title = "ELECTRICAL", Window = Window, Series = [new(MetricId.ControlModuleVoltage, t.AccentEnd)] },
        ];
    }

    /// <summary>Charts this car has data for.</summary>
    public IReadOnlyList<ChartSpec> Available() => State is { } s ? Charts().Where(c => RealtimeChartPainter.HasData(c, s)).ToArray() : [];

    /// <summary>
    /// On-demand mode: only the chart with this title is drawn (large). Null draws every available
    /// chart stacked. History is recorded either way, so a chart opened later is already filled.
    /// </summary>
    public string? Selected { get; set; }

    IReadOnlyList<ChartSpec> Visible()
    {
        var all = Available();
        return Selected is null ? all : all.Where(c => c.Title == Selected).Take(1).ToArray();
    }

    /// <summary>Short chip name and one-line explanation for each chart.</summary>
    public static (string Chip, string About) Describe(string title) => title switch
    {
        "ENGINE & ROAD SPEED" => ("Engine", "Engine rpm against road speed: shows the CVT keeping revs low at a steady speed."),
        "DRIVER INPUT" => ("Pedal", "Your pedal, the throttle the ECU opens, and how hard the engine works (load)."),
        "FUEL" => ("Fuel", "Fuel flow (L/h) and instant economy (km/L)."),
        "MIXTURE · FUEL TRIMS" => ("Trims", "How much the ECU corrects the fuel mixture. Near 0 is healthy; beyond ±10 % long-term means look for a vacuum leak or dirty sensor."),
        "TEMPERATURES" => ("Temps", "Coolant and intake air. Coolant should settle around 85–95 °C."),
        "AIR & IGNITION" => ("Air", "Manifold pressure and spark timing. Timing dropping under load can mean knock (low-octane fuel)."),
        "OXYGEN SENSORS" => ("O₂", "Upstream air/fuel sensor and downstream O₂: downstream should stay steady if the catalyst is healthy."),
        "ELECTRICAL" => ("Battery", "System voltage: 13.5–14.7 V with the engine running is normal."),
        _ => (title, "")
    };

    (int Columns, float ChartHeight, float Gap) Layout(float width)
    {
        if (Selected is not null)
            return (1, Math.Clamp(width * 0.62f, 220, 380), 12f);
        var columns = width >= 820 ? 2 : 1;
        var gap = 12f;
        var chartW = (width - gap * (columns + 1)) / columns;
        return (columns, Math.Clamp(chartW * 0.5f, 170, 300), gap);
    }

    public float MeasureHeight(float width)
    {
        var count = Visible().Count;
        if (count == 0)
            return 0;
        var (columns, h, gap) = Layout(width);
        var rows = (int)Math.Ceiling(count / (double)columns);
        return rows * (h + gap) + gap;
    }

    /// <summary>
    /// The GraphicsView's full size. MAUI passes Draw a <em>dirty</em> rect, which on Android inside a
    /// ScrollView can be just the visible slice — laying out against it shifts and repeats content.
    /// </summary>
    public SizeF? ViewSize { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var rect = ViewSize is { Width: > 0, Height: > 0 } size ? new RectF(0, 0, size.Width, size.Height) : dirtyRect;
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(rect);
        if (State is not { } s)
            return;

        var charts = Visible();
        var (columns, h, gap) = Layout(rect.Width);
        var w = (rect.Width - gap * (columns + 1)) / columns;
        for (var i = 0; i < charts.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var r = new RectF(rect.X + gap + col * (w + gap), rect.Y + gap + row * (h + gap), w, h);
            RealtimeChartPainter.Draw(canvas, r, charts[i], s, Theme);
        }
    }
}
