using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// The Android Auto "Full" view: everything worth a glance on one wide screen.
/// <list type="bullet">
/// <item>Top: status, odometer, outside temperature and the A/C and VTEC lamps (or the red warning
/// banner when the engine runs hot).</item>
/// <item>Middle: speedometer and tachometer, with economy, fuel litres and range between them.</item>
/// <item>Bottom: six tiles — coolant, intake air, battery, outside, trip, engine (misfires / codes).</item>
/// </list>
/// Laid out on the same 440-unit-tall canvas as the other car layouts.
/// </summary>
public sealed class CarFullDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;
    public SizeF? ViewSize { get; set; }

    /// <summary>Needles glide to each reading; the host draws extra frames while <see cref="NeedleAnimator.IsAnimating"/>.</summary>
    public NeedleAnimator Needles { get; } = new();

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var r = ViewSize is { Width: > 0, Height: > 0 } size ? new RectF(0, 0, size.Width, size.Height) : dirtyRect;
        canvas.SaveState();
        canvas.ClipRectangle(r);
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(r);
        if (State is { } s)
        {
            Needles.BeginFrame();
            Layout(canvas, r, s);
            Needles.EndFrame();
        }
        canvas.RestoreState();
    }

    void Layout(ICanvas canvas, RectF r, DashboardState s)
    {
        var pad = r.Height * 0.025f;
        var topH = r.Height * (s.Alert is null ? 0.1f : 0.15f);
        var tilesH = r.Height * 0.23f;
        var top = new RectF(r.X + pad, r.Y + pad, r.Width - pad * 2, topH);
        var tiles = new RectF(r.X + pad, r.Bottom - pad - tilesH, r.Width - pad * 2, tilesH);
        var main = new RectF(r.X + pad, top.Bottom + pad * 0.6f, r.Width - pad * 2, tiles.Y - top.Bottom - pad * 1.2f);

        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, top, alert, Theme, s.Clock);
        else
            TopBar(canvas, top, s);

        var dial = Math.Min(main.Height, main.Width * 0.34f);
        var y = main.Y + (main.Height - dial) / 2;
        var speed = new RectF(main.X, y, dial, dial);
        var rpm = new RectF(main.Right - dial, y, dial, dial);
        Speed(canvas, speed, s);
        Rpm(canvas, rpm, s);
        Centre(canvas, new RectF(speed.Right + pad, main.Y + main.Height * 0.04f, rpm.X - speed.Right - pad * 2, main.Height * 0.92f), s);

        Tiles(canvas, tiles, s);
    }

    // ── Top bar ─────────────────────────────────────────────────────────────

    void TopBar(ICanvas canvas, RectF r, DashboardState s)
    {
        var x = r.X;
        var h = r.Height * 0.78f;
        var cy = r.Center.Y;
        var fs = h * 0.42f;

        float Chip(string text, Color fg, Color bg, Color? dot = null)
        {
            var w = canvas.GetStringSize(text, Theme.LabelFont, fs).Width + h * (dot is null ? 0.8f : 1.25f);
            var chip = new RectF(x, cy - h / 2, w, h);
            canvas.FillColor = bg;
            canvas.FillRoundedRectangle(chip, h / 2);
            var tx = chip.X + h * 0.4f;
            if (dot is { } d)
            {
                canvas.FillColor = d;
                canvas.FillCircle(chip.X + h * 0.45f, cy, h * 0.13f);
                tx = chip.X + h * 0.8f;
            }
            GaugePainter.Text(canvas, text, new RectF(tx, chip.Y, w, h), Theme.LabelFont, fs, fg, HorizontalAlignment.Left);
            x = chip.Right + h * 0.3f;
            return chip.Right;
        }

        var (status, color) = Status(s);
        Chip(status, color, color.WithAlpha(0.14f), color);

        if (s.OdometerKm is { } odo)
            Chip($"ODO {F(odo, "#,0")} km", Theme.TextSecondary, Theme.Panel);

        // Lamps: lit when on, dim outline when off, absent when the car does not report them.
        Lamp(s[MetricId.AcCompressor], "A/C");
        Lamp(s[MetricId.VtecEngaged], "VTEC");

        void Lamp(double? value, string label)
        {
            if (value is not { } v)
                return;
            var on = v > 0;
            Chip(label, on ? Theme.Background : Theme.TextMuted, on ? (label == "VTEC" ? Theme.Warning : Theme.AccentEnd) : Theme.Panel);
        }
    }

    (string, Color) Status(DashboardState s)
    {
        if (s.MilOn || s.TroubleCodeCount > 0)
            return (s.TroubleCodeCount > 0 ? $"CHECK ENGINE · {s.TroubleCodeCount}" : "CHECK ENGINE", Theme.Warning);
        return s.Link switch
        {
            LinkState.Live => ("LIVE", Theme.Ok),
            LinkState.Demo => ("DEMO", Theme.Warning),
            LinkState.Connecting => ("CONNECTING", Theme.TextSecondary),
            LinkState.Lost when s.ConnectTarget is not null => ("SIGNAL LOST · TAP SCREEN, THEN CONNECT", Theme.Danger),
            LinkState.Lost => ("SIGNAL LOST", Theme.Danger),
            _ when s.ConnectTarget is not null => ("NOT CONNECTED · TAP SCREEN, THEN CONNECT", Theme.AccentStart),
            _ => ("NOT CONNECTED", Theme.TextSecondary)
        };
    }

    // ── Dials ───────────────────────────────────────────────────────────────

    void Speed(ICanvas canvas, RectF r, DashboardState s) =>
        ClusterPainter.Dial(canvas, r, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], Theme,
            new ClusterPainter.DialStyle(40, 1, "SPEED", "KM/H", null)
                .Animated(Needles, MetricId.VehicleSpeed, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed]));

    void Rpm(ICanvas canvas, RectF r, DashboardState s) =>
        ClusterPainter.Dial(canvas, r, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm], Theme,
            new ClusterPainter.DialStyle(1000, 1000, "RPM", "× 1000", null)
                .Animated(Needles, MetricId.EngineRpm, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm]));

    // ── Centre: economy, fuel, range ────────────────────────────────────────

    void Centre(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Width * 0.08f);
        var p = r.Width * 0.08f;
        var x = r.X + p;
        var w = r.Width - p * 2;
        var y = r.Y + r.Height * 0.06f;

        // Economy: live km/L while moving, else the trip average.
        var live = s[MetricId.InstantEconomy];
        var avg = s.Snapshot.Trip.AverageEconomy;
        var label = live is null ? "KM/L · TRIP AVG" : "KM/L";
        var big = live ?? avg;
        GaugePainter.Text(canvas, label, new RectF(x, y, w, r.Height * 0.08f), Theme.LabelFont, r.Height * 0.06f, Theme.TextMuted, HorizontalAlignment.Left);
        y += r.Height * 0.09f;
        var bs = Math.Min(r.Height * 0.2f, w * 0.34f);
        GaugePainter.Text(canvas, big is { } b ? F(b, "0.0") : "—", new RectF(x, y, w, bs * 1.15f), Theme.ValueFont, bs,
            live is null ? Theme.TextPrimary : Theme.AccentEnd, HorizontalAlignment.Left);
        y += bs * 1.2f;
        var sub = live is not null && avg is { } a ? $"trip avg {F(a, "0.0")} km/L" : s[MetricId.FuelFlow] is { } flow ? $"{F(flow, "0.00")} L/h" : null;
        if (sub is not null)
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, sub, Theme.BodyFont, r.Height * 0.055f, w), new RectF(x, y, w, r.Height * 0.07f),
                Theme.BodyFont, r.Height * 0.055f, Theme.TextSecondary, HorizontalAlignment.Left);
        y += r.Height * 0.1f;

        canvas.StrokeColor = Theme.PanelBorder;
        canvas.StrokeSize = 1;
        canvas.DrawLine(x, y, x + w, y);
        y += r.Height * 0.05f;

        // Fuel: litres from the car (Honda cluster) or %, bar, range.
        var level = s[MetricId.FuelLevel];
        var low = level is { } lv && lv <= s.Catalog.Profile.LowFuelWarnPercent;
        var tank = s.Catalog.Profile.FuelTankLitres;
        var fuelText = level is { } f
            ? s.FuelEstimated ? $"≈{F(f, "0")}%" : $"{F(f / 100 * tank, "0.0")} L"
            : "—";
        GaugePainter.Text(canvas, "FUEL", new RectF(x, y, w * 0.4f, r.Height * 0.08f), Theme.LabelFont, r.Height * 0.06f, Theme.TextMuted, HorizontalAlignment.Left);
        if (level is { } pct && !s.FuelEstimated)
            GaugePainter.Text(canvas, $"{F(pct, "0")}%", new RectF(x, y, w, r.Height * 0.08f), Theme.LabelFont, r.Height * 0.06f, Theme.TextMuted, HorizontalAlignment.Right);
        y += r.Height * 0.09f;
        var fs = Math.Min(r.Height * 0.11f, w * 0.2f);
        GaugePainter.Text(canvas, fuelText, new RectF(x, y, w, fs * 1.2f), Theme.ValueFont, fs, low ? Theme.Danger : Theme.TextPrimary, HorizontalAlignment.Left);
        y += fs * 1.3f;
        ClusterPainter.Bar(canvas, new RectF(x, y, w, r.Height * 0.035f), level / 100, low ? Theme.Danger : Theme.AccentStart, low ? Theme.Danger : Theme.ClusterMid, Theme);
        y += r.Height * 0.075f;
        if (s[MetricId.EstimatedRange] is { } range)
            GaugePainter.Text(canvas, $"RANGE ≈ {F(range, "0")} km", new RectF(x, y, w, r.Height * 0.08f), Theme.LabelFont, r.Height * 0.06f,
                low ? Theme.Danger : Theme.TextSecondary, HorizontalAlignment.Left);
    }

    // ── Tiles ───────────────────────────────────────────────────────────────

    void Tiles(ICanvas canvas, RectF r, DashboardState s)
    {
        var items = new List<(string Label, string Value, string? Foot, Color Color, double? Bar)>();

        var coolant = s[MetricId.CoolantTemperature];
        var cLevel = s.Catalog[MetricId.CoolantTemperature].Evaluate(coolant);
        var hot = s.Alert is not null || cLevel is MetricLevel.Warning or MetricLevel.Danger;
        items.Add(("COOLANT", coolant is { } c ? $"{F(c, "0")}°C" : "—", null, hot ? Theme.Danger : Theme.TextPrimary,
            coolant is { } cc ? Math.Clamp((cc - 40) / 90, 0, 1) : null));

        var iat = s[MetricId.IntakeAirTemperature];
        items.Add(("INTAKE AIR", iat is { } i ? $"{F(i, "0")}°C" : "—", null, Theme.TextPrimary, null));

        var volts = s[MetricId.ControlModuleVoltage];
        var vLevel = s.Catalog[MetricId.ControlModuleVoltage].Evaluate(volts);
        items.Add(("BATTERY", volts is { } v ? $"{F(v, "0.0")} V" : "—", volts is { } vv ? vv >= 13.2 ? "charging" : vv >= 12.2 ? "OK" : "low" : null,
            vLevel is MetricLevel.Warning or MetricLevel.Danger ? Theme.ForLevel(vLevel) : Theme.TextPrimary, null));

        var outside = s[MetricId.AmbientAirTemperature];
        var ac = s[MetricId.AcCompressor];
        items.Add(("OUTSIDE", outside is { } o ? $"{F(o, "0")}°C" : "—", ac is { } a ? a > 0 ? "A/C on" : "A/C off" : null, Theme.TextPrimary, null));

        var trip = s.Snapshot.Trip;
        items.Add(("TRIP", $"{F(trip.DistanceKm, "0.0")} km", trip.AverageEconomy is { } e ? $"{F(e, "0.0")} km/L avg" : null, Theme.TextPrimary, null));

        items.Add(Engine(s));

        var gap = r.Height * 0.12f;
        var w = (r.Width - gap * (items.Count - 1)) / items.Count;
        for (var n = 0; n < items.Count; n++)
        {
            var cell = new RectF(r.X + n * (w + gap), r.Y, w, r.Height);
            var (label, value, foot, color, bar) = items[n];
            ClusterPainter.Card(canvas, cell, Theme, cell.Height * 0.16f);
            if (label == "COOLANT" && hot)
            {
                canvas.StrokeColor = Theme.Danger;
                canvas.StrokeSize = 2;
                canvas.DrawRoundedRectangle(cell, cell.Height * 0.16f);
            }
            var px = cell.Width * 0.1f;
            var inner = new RectF(cell.X + px, cell.Y, cell.Width - px * 2, cell.Height);
            GaugePainter.Text(canvas, label, new RectF(inner.X, cell.Y + cell.Height * 0.08f, inner.Width, cell.Height * 0.24f),
                Theme.LabelFont, Math.Min(cell.Height * 0.15f, inner.Width * 0.11f), Theme.TextMuted, HorizontalAlignment.Left);
            var vs = Math.Min(cell.Height * 0.32f, inner.Width * 0.24f);
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, value, Theme.ValueFont, vs, inner.Width), new RectF(inner.X, cell.Y + cell.Height * 0.32f, inner.Width, cell.Height * 0.38f),
                Theme.ValueFont, vs, color, HorizontalAlignment.Left);
            if (bar is { } fraction)
                ClusterPainter.Bar(canvas, new RectF(inner.X, cell.Y + cell.Height * 0.8f, inner.Width, cell.Height * 0.07f), fraction,
                    hot ? Theme.Danger : Theme.AccentStart, hot ? Theme.Danger : Theme.ClusterEnd, Theme);
            else if (foot is not null)
                GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, foot, Theme.BodyFont, cell.Height * 0.13f, inner.Width),
                    new RectF(inner.X, cell.Y + cell.Height * 0.7f, inner.Width, cell.Height * 0.22f), Theme.BodyFont, cell.Height * 0.13f, Theme.TextSecondary, HorizontalAlignment.Left);
        }
    }

    /// <summary>Engine health at a glance: trouble codes first, then the Honda misfire counters.</summary>
    (string, string, string?, Color, double?) Engine(DashboardState s)
    {
        if (s.MilOn || s.TroubleCodeCount > 0)
            return ("ENGINE", "CHECK", s.TroubleCodeCount > 0 ? $"{s.TroubleCodeCount} code{(s.TroubleCodeCount == 1 ? "" : "s")}" : "warning lamp on", Theme.Warning, null);
        var counts = Enumerable.Range(0, 4).Select(i => s[MetricId.MisfiresCylinder1 + i]).ToArray();
        if (counts.All(c => c is null))
            return ("ENGINE", s.Link == LinkState.Live ? "OK" : "—", s.Link == LinkState.Live ? "no fault codes" : null, s.Link == LinkState.Live ? Theme.Ok : Theme.TextPrimary, null);
        var total = counts.Sum(c => c ?? 0);
        if (total == 0)
            return ("ENGINE", "OK", "0 misfires", Theme.Ok, null);
        var worst = Array.IndexOf(counts, counts.Max()) + 1;
        return ("MISFIRES", F(total, "0"), $"most on cyl {worst}", Theme.Warning, null);
    }

    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
}
