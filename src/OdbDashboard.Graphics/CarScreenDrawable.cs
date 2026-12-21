using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// The picture shown on the Android Auto screen: either two segmented gauges or a 30-second
/// speed/rpm chart. Deliberately sparse — it is read at a glance on a car display.
/// </summary>
public sealed class CarScreenDrawable : IDrawable
{
    public enum Mode { Gauges, Chart }

    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;
    public Mode View { get; set; } = Mode.Gauges;

    public void Draw(ICanvas canvas, RectF rect)
    {
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(rect);
        if (State is not { } s)
            return;

        if (View == Mode.Chart)
        {
            RealtimeChartPainter.Draw(canvas, rect.Inflate(-rect.Height * 0.03f, -rect.Height * 0.03f), new ChartSpec
            {
                Title = "SPEED · RPM · 30 s",
                Window = TimeSpan.FromSeconds(30),
                Series = [new ChartSeries(MetricId.VehicleSpeed, Theme.AccentEnd, "SPEED"), new ChartSeries(MetricId.EngineRpm, Theme.AccentStart, "RPM")]
            }, s, Theme, panel: false);
            return;
        }

        var size = Math.Min(rect.Height * 0.96f, rect.Width * 0.46f);
        var gap = rect.Width - size * 2;
        var left = new RectF(rect.X + gap * 0.25f, rect.Center.Y - size / 2, size, size);
        var right = new RectF(rect.Right - gap * 0.25f - size, left.Y, size, size);
        GaugePainter.RadialGauge(canvas, left, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], Theme,
            new RadialGaugeStyle { MajorStep = 40, MinorStep = 10, Caption = "km/h", Minimal = true });
        GaugePainter.RadialGauge(canvas, right, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm], Theme,
            new RadialGaugeStyle { MajorStep = 2000, MinorStep = 500, LabelDivisor = 1000, Caption = "rpm", Minimal = true });
    }
}
