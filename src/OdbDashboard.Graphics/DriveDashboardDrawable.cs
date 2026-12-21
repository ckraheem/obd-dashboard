using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;

namespace OdbDashboard.Graphics;

/// <summary>
/// The main driving screen: tachometer and speedometer, an economy hero panel between them and a row
/// of vital-sign tiles. Adapts to landscape (car mount / Android Auto) and portrait (hand-held).
/// </summary>
public sealed class DriveDashboardDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;

    /// <summary>
    /// The GraphicsView's full size. MAUI passes Draw a <em>dirty</em> rect, which on Android inside a
    /// ScrollView can be just the visible slice — laying out against it shifts and repeats content.
    /// </summary>
    public SizeF? ViewSize { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var rect = ViewSize is { Width: > 0, Height: > 0 } size ? new RectF(0, 0, size.Width, size.Height) : dirtyRect;
        GaugePainter.Background(canvas, rect, Theme);
        if (State is not { } s)
            return;

        var status = new RectF(rect.X, rect.Y, rect.Width, Math.Max(36, rect.Height * (rect.Width > rect.Height ? 0.075f : 0.045f)));
        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, status.Inflate(-status.Height * 0.1f, -status.Height * 0.05f), alert, Theme, s.Clock);
        else
            StatusBarPainter.Draw(canvas, status, s, Theme);
        var body = new RectF(rect.X, status.Bottom, rect.Width, rect.Height - status.Height);

        if (body.Width >= body.Height * 1.25f)
            Landscape(canvas, body.Inflate(-body.Height * 0.025f, -body.Height * 0.02f), s);
        else
            Portrait(canvas, body.Inflate(-body.Width * 0.035f, -body.Width * 0.02f), s);
    }

    void Landscape(ICanvas canvas, RectF r, DashboardState s)
    {
        var tilesH = r.Height * 0.27f;
        var gap = r.Height * 0.03f;
        var top = new RectF(r.X, r.Y, r.Width, r.Height - tilesH - gap);
        var gaugeSize = Math.Min(top.Height, r.Width * 0.36f);
        var left = new RectF(top.X, top.Y + (top.Height - gaugeSize) / 2, gaugeSize, gaugeSize);
        var right = new RectF(top.Right - gaugeSize, left.Y, gaugeSize, gaugeSize);
        var centre = new RectF(left.Right + gap, top.Y + top.Height * 0.06f, right.Left - left.Right - gap * 2, top.Height * 0.88f);

        // Speed always on the left, on every layout.
        Speedometer(canvas, left, s);
        Tachometer(canvas, right, s);
        HeroPanel(canvas, centre, s);
        VitalTiles(canvas, new RectF(r.X, r.Bottom - tilesH, r.Width, tilesH), s, columns: 6);
    }

    void Portrait(ICanvas canvas, RectF r, DashboardState s)
    {
        var gap = r.Width * 0.03f;
        var gaugeSize = (r.Width - gap) / 2;
        Speedometer(canvas, new RectF(r.X, r.Y, gaugeSize, gaugeSize), s);
        Tachometer(canvas, new RectF(r.X + gaugeSize + gap, r.Y, gaugeSize, gaugeSize), s);

        var heroH = r.Height * 0.22f;
        var hero = new RectF(r.X, r.Y + gaugeSize + gap, r.Width, heroH);
        HeroPanel(canvas, hero, s);

        var tilesTop = hero.Bottom + gap;
        VitalTiles(canvas, new RectF(r.X, tilesTop, r.Width, r.Bottom - tilesTop), s, columns: 2);
    }

    void Tachometer(ICanvas canvas, RectF rect, DashboardState s)
    {
        var def = s.Catalog[MetricId.EngineRpm];
        var rpm = s[MetricId.EngineRpm];
        GaugePainter.RadialGauge(canvas, rect, def, rpm, Theme, new RadialGaugeStyle
        {
            MajorStep = 1000,
            MinorStep = 250,
            LabelDivisor = 1000,
            Caption = "rpm",
            SubText = s[MetricId.DriveRatio] is { } ratio ? $"{ratio.ToString("0.00", CultureInfo.InvariantCulture)} : 1" : null
        });
    }

    void Speedometer(ICanvas canvas, RectF rect, DashboardState s)
    {
        var def = s.Catalog[MetricId.VehicleSpeed];
        GaugePainter.RadialGauge(canvas, rect, def, s[MetricId.VehicleSpeed], Theme, new RadialGaugeStyle
        {
            MajorStep = 20,
            MinorStep = 10,
            Caption = "km/h",
            SubText = s.Snapshot.Trip.DistanceKm > 0.05 ? $"{s.Snapshot.Trip.DistanceKm.ToString("0.0", CultureInfo.InvariantCulture)} km" : null
        });
    }

    void HeroPanel(ICanvas canvas, RectF rect, DashboardState s)
    {
        GaugePainter.Panel(canvas, rect, Theme);
        var pad = Math.Min(rect.Width, rect.Height) * 0.08f;
        var inner = rect.Inflate(-pad, -pad);
        var portrait = rect.Width > rect.Height * 2.2f;

        var economy = s[MetricId.InstantEconomy];
        var flow = s[MetricId.FuelFlow];
        var moving = economy is not null;

        var header = moving ? "ECONOMY" : "FUEL FLOW · IDLE";
        var big = moving ? s.Catalog[MetricId.InstantEconomy].Format(economy) : s.Catalog[MetricId.FuelFlow].Format(flow);
        var unit = moving ? "km/L" : "L/h";
        var second = moving
            ? $"{s.Catalog[MetricId.InstantConsumption].Format(s[MetricId.InstantConsumption])} L/100km · {s.Catalog[MetricId.FuelFlow].Format(flow)} L/h"
            : s.Snapshot.Trip.AverageEconomy is { } avg ? $"Trip avg {avg.ToString("0.0", CultureInfo.InvariantCulture)} km/L" : "Trip average after 0.5 km";

        var left = portrait ? new RectF(inner.X, inner.Y, inner.Width * 0.5f, inner.Height) : new RectF(inner.X, inner.Y, inner.Width, inner.Height * 0.5f);
        GaugePainter.Text(canvas, header, new RectF(left.X, left.Y, left.Width, left.Height * 0.18f), Theme.LabelFont, left.Height * 0.12f, Theme.TextMuted, HorizontalAlignment.Left);
        var bigRect = new RectF(left.X, left.Y + left.Height * 0.16f, left.Width, left.Height * 0.55f);
        var bigSize = bigRect.Height * 0.95f;
        GaugePainter.Text(canvas, big, bigRect, Theme.ValueFont, bigSize, Theme.TextPrimary, HorizontalAlignment.Left);
        var bigWidth = canvas.GetStringSize(big, Theme.ValueFont, bigSize).Width;
        GaugePainter.Text(canvas, unit, new RectF(left.X + bigWidth + bigSize * 0.1f, bigRect.Y, left.Width, bigRect.Height * 0.86f),
            Theme.BodyFont, bigSize * 0.3f, Theme.AccentEnd, HorizontalAlignment.Left, VerticalAlignment.Bottom);
        GaugePainter.Text(canvas, second, new RectF(left.X, bigRect.Bottom, left.Width, left.Height * 0.2f), Theme.BodyFont, left.Height * 0.1f, Theme.TextSecondary, HorizontalAlignment.Left);

        var roomForTrip = left.Width - (bigWidth + bigSize * 1.3f) > left.Width * 0.3f;
        if (!portrait && roomForTrip)
            TripStats(canvas, new RectF(left.Right - left.Width * 0.3f, left.Y + left.Height * 0.04f, left.Width * 0.3f, left.Height * 0.9f), s);

        // Live chart: speed and rpm over the last 30 s, scrolling, right edge = now.
        var chartRect = portrait
            ? new RectF(inner.X + inner.Width * 0.52f, inner.Y, inner.Width * 0.48f, inner.Height)
            : new RectF(inner.X, inner.Y + inner.Height * 0.54f, inner.Width, inner.Height * 0.46f);
        RealtimeChartPainter.Draw(canvas, chartRect, new ChartSpec
        {
            Title = "LIVE · 30 s",
            Window = TimeSpan.FromSeconds(30),
            Series =
            [
                new ChartSeries(MetricId.VehicleSpeed, Theme.AccentEnd, "SPEED"),
                new ChartSeries(MetricId.EngineRpm, Theme.AccentStart, "RPM"),
            ]
        }, s, Theme, panel: false, compact: true);
    }

    void TripStats(ICanvas canvas, RectF rect, DashboardState s)
    {
        var trip = s.Snapshot.Trip;
        var rows = new (string Label, string Value)[]
        {
            ("TRIP AVG", trip.AverageEconomy is { } e ? $"{e.ToString("0.0", CultureInfo.InvariantCulture)} km/L" : "—"),
            ("FUEL USED", $"{trip.FuelUsedLitres.ToString("0.00", CultureInfo.InvariantCulture)} L"),
            ("0–100", trip.BestZeroToHundred is { } t ? $"{t.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s" : "—"),
        };
        var rowH = rect.Height / rows.Length;
        for (var i = 0; i < rows.Length; i++)
        {
            var row = new RectF(rect.X, rect.Y + i * rowH, rect.Width, rowH);
            GaugePainter.Text(canvas, rows[i].Label, new RectF(row.X, row.Y, row.Width, row.Height * 0.42f), Theme.LabelFont, row.Height * 0.22f, Theme.TextMuted, HorizontalAlignment.Right, VerticalAlignment.Bottom);
            GaugePainter.Text(canvas, rows[i].Value, new RectF(row.X, row.Y + row.Height * 0.42f, row.Width, row.Height * 0.5f), Theme.ValueFont, row.Height * 0.3f, Theme.TextPrimary, HorizontalAlignment.Right, VerticalAlignment.Top);
        }
    }

    void VitalTiles(ICanvas canvas, RectF rect, DashboardState s, int columns)
    {
        var range = s[MetricId.EstimatedRange];
        var tiles = new List<(MetricId Id, string? Override, string? Footnote)>
        {
            (MetricId.CoolantTemperature, null, null),
            (MetricId.IntakeAirTemperature, null, null),
            (MetricId.ControlModuleVoltage, null, null),
            (MetricId.FuelLevel, null, range is { } km ? $"≈ {km:0} km range" : null),
            (MetricId.LongTermFuelTrimBank1, null, null),
            (MetricId.TimingAdvance, null, null),
        };
        if (columns == 2)
        {
            tiles.Add((MetricId.ShortTermFuelTrimBank1, null, null));
            tiles.Add((MetricId.ManifoldVacuum, null, null));
        }

        var rowsCount = (int)Math.Ceiling(tiles.Count / (double)columns);
        var gap = Math.Min(rect.Width, rect.Height) * 0.04f;
        var tileW = (rect.Width - gap * (columns - 1)) / columns;
        var tileH = (rect.Height - gap * (rowsCount - 1)) / rowsCount;
        if (columns == 2)
            tileH = Math.Min(tileH, tileW * 0.62f);

        for (var i = 0; i < tiles.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var tile = new RectF(rect.X + col * (tileW + gap), rect.Y + row * (tileH + gap), tileW, tileH);
            var (id, valueOverride, footnote) = tiles[i];
            GaugePainter.MetricTile(canvas, tile, s.Catalog[id], s[id], Theme, s.Recent(id), valueOverride, footnote);
        }
    }
}
