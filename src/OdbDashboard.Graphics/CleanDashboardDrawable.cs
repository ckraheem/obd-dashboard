using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// The "clean" driving view: two large segmented gauges and one slim row of the values that matter,
/// nothing else. Meant for a phone in a landscape dash mount, where it is read in a glance.
/// </summary>
public sealed class CleanDashboardDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;

    /// <inheritdoc cref="DriveDashboardDrawable.ViewSize"/>
    public SizeF? ViewSize { get; set; }

    /// <summary>Draw an EXIT button in the status bar (the phone's clean view; not on the car screen).</summary>
    public bool ShowExit { get; set; }

    /// <summary>Needles glide to each reading; the host draws extra frames while <see cref="NeedleAnimator.IsAnimating"/>.</summary>
    public NeedleAnimator Needles { get; } = new();

    readonly List<(DashboardAction Action, RectF Rect)> targets = [];

    /// <summary>What is under a tap, in the drawable's own coordinates (from the last frame drawn).</summary>
    public DashboardAction HitTest(PointF point)
    {
        lock (targets)
        {
            foreach (var (action, r) in targets)
                if (r.Inflate(6, 6).Contains(point))
                    return action;
        }
        return DashboardAction.None;
    }

    void AddTarget(DashboardAction action, RectF r)
    {
        lock (targets)
            targets.Add((action, r));
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var rect = ViewSize is { Width: > 0, Height: > 0 } size ? new RectF(0, 0, size.Width, size.Height) : dirtyRect;
        canvas.SaveState();
        canvas.ClipRectangle(rect);
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(rect);

        lock (targets)
            targets.Clear();
        if (State is { } s)
        {
            Needles.BeginFrame();
            if (rect.Width >= rect.Height)
                Landscape(canvas, rect, s);
            else
                Portrait(canvas, rect, s);
            Needles.EndFrame();
        }
        canvas.RestoreState();
    }

    /// <summary>
    /// The cluster: status bar on top, tachometer and speedometer either side, three cards in the
    /// middle (fuel efficiency; range · odometer · trip; temperatures and throttle), and the fuel and
    /// coolant bars along the bottom. Laid out for a 440-unit-tall landscape canvas of any width.
    /// </summary>
    void Landscape(ICanvas canvas, RectF rect, DashboardState s)
    {
        var h = rect.Height;
        var pad = h * 0.03f;
        var top = new RectF(rect.X + pad, rect.Y + pad, rect.Width - pad * 2, h * 0.095f);
        var bottom = new RectF(rect.X + pad, rect.Bottom - pad - h * 0.1f, rect.Width - pad * 2, h * 0.1f);
        if (Theme.Style == DashboardStyle.Neon && !s.GpsMode)
        {
            // The Neon style has a layout of its own; this page adds only its buttons.
            neon.Theme = Theme;
            neon.Needles = Needles;
            neon.DrawInto(canvas, rect, s);
            NeonButtons(canvas, new RectF(rect.X + pad, rect.Y + pad, rect.Width - pad * 2, h * 0.085f), s);
            return;
        }
        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, top, alert, Theme, s.Clock);
        else
            StatusBar(canvas, top, s);
        if (s.GpsMode)
        {
            // No adapter: one big speedometer from the phone's GPS.
            var area = new RectF(rect.X, top.Bottom + pad * 0.6f, rect.Width, rect.Bottom - pad - top.Bottom - pad * 0.6f);
            var size = Math.Min(area.Height / GpsDialHeightRatio(Theme), rect.Width - pad * 2);
            GpsDial(canvas, GpsDialRect(area, size), s, Theme, Needles);
            return;
        }
        BottomBars(canvas, bottom, s);

        var y0 = top.Bottom + pad * 0.6f;
        var y1 = bottom.Y - pad * 0.6f;
        var mh = y1 - y0;
        // Dials take what is left after the middle cards get a usable width; on squarer screens
        // (car head units are often 1.5–1.7 : 1) the dials shrink rather than the cards.
        var minCentre = h * 0.56f;
        var dial = Math.Min(mh * 1.03f, rect.Width * 0.345f);
        var centreW = rect.Width - pad * 4 - dial * 2;
        if (centreW < minCentre)
        {
            dial = (rect.Width - pad * 4 - minCentre) / 2;
            centreW = minCentre;
        }
        // Speed always on the left, rpm on the right.
        var right = new RectF(rect.X + pad, y0 + (mh - dial) / 2, dial, dial);
        var left = new RectF(rect.Right - pad - dial, right.Y, dial, dial);
        var centre = new RectF(rect.X + pad * 2 + dial, y0, centreW, mh);

        var rpm = s.Catalog[MetricId.EngineRpm];
        var load = s[MetricId.EngineLoad];
        ClusterPainter.Dial(canvas, left, rpm, s[MetricId.EngineRpm], Theme,
            new ClusterPainter.DialStyle(1000, 1000, "RPM", load is { } l ? $"LOAD {F(l, "0")}%" : "× 1000", null)
                .Animated(Needles, MetricId.EngineRpm, rpm, s[MetricId.EngineRpm]));
        var maxSpeed = s.Snapshot.Trip.MaxSpeedKph;
        ClusterPainter.Dial(canvas, right, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], Theme,
            new ClusterPainter.DialStyle(40, 1, "SPEED", "KM/H", maxSpeed > 0 ? $"MAX {F(maxSpeed, "0")}" : null)
                .Animated(Needles, MetricId.VehicleSpeed, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed]));

        var gap = pad * 0.6f;
        var c1 = new RectF(centre.X, centre.Y, centre.Width, mh * 0.37f);
        var c2 = new RectF(centre.X, c1.Bottom + gap, centre.Width, mh * 0.33f - gap);
        var c3 = new RectF(centre.X, c2.Bottom + gap, centre.Width, centre.Bottom - c2.Bottom - gap);
        EfficiencyCard(canvas, c1, s);
        DistanceCard(canvas, c2, s);
        TemperatureCard(canvas, c3, s);
    }

    /// <summary>"CONNECT" button next to the link label while a remembered adapter is not connected. Returns its right edge.</summary>
    float ConnectPill(ICanvas canvas, float x, RectF r, float fs)
    {
        const string text = "CONNECT";
        var w = canvas.GetStringSize(text, Theme.LabelFont, fs).Width + r.Height * 0.8f;
        var pill = new RectF(x, r.Y + r.Height * 0.16f, w, r.Height * 0.68f);
        canvas.FillColor = Theme.AccentStart.WithAlpha(0.2f);
        canvas.FillRoundedRectangle(pill, pill.Height / 2);
        canvas.StrokeColor = Theme.AccentStart.WithAlpha(0.8f);
        canvas.StrokeSize = 1.2f;
        canvas.DrawRoundedRectangle(pill, pill.Height / 2);
        GaugePainter.Text(canvas, text, pill, Theme.LabelFont, fs, Theme.AccentStart);
        AddTarget(DashboardAction.Connect, pill);
        return pill.Right;
    }

    readonly NeonDashboardDrawable neon = new();

    /// <summary>On the Neon layout: CONNECT top left, style and EXIT top right (around its centre pill).</summary>
    void NeonButtons(ICanvas canvas, RectF r, DashboardState s)
    {
        var fs = r.Height * 0.32f;
        if (s.ConnectTarget is not null && s.Alert is null)
            ConnectPill(canvas, r.X, r, fs);
        if (!ShowExit)
            return;
        var ew = r.Height * 1.9f;
        var exit = new RectF(r.Right - ew, r.Y + r.Height * 0.12f, ew, r.Height * 0.76f);
        canvas.FillColor = Theme.Danger.WithAlpha(0.14f);
        canvas.FillRoundedRectangle(exit, exit.Height * 0.3f);
        canvas.StrokeColor = Theme.Danger.WithAlpha(0.55f);
        canvas.StrokeSize = 1;
        canvas.DrawRoundedRectangle(exit, exit.Height * 0.3f);
        GaugePainter.Text(canvas, "EXIT", exit, Theme.LabelFont, fs * 0.9f, Theme.Danger);
        AddTarget(DashboardAction.Exit, exit);
        var sb = new RectF(exit.X - r.Height * 0.3f - exit.Height, exit.Y, exit.Height, exit.Height);
        canvas.FillColor = Theme.Panel;
        canvas.FillRoundedRectangle(sb, sb.Height * 0.3f);
        canvas.StrokeColor = Theme.PanelBorder;
        canvas.DrawRoundedRectangle(sb, sb.Height * 0.3f);
        var d = sb.Height * 0.12f;
        Color[] dots = [Theme.AccentStart, Theme.ClusterMid, Theme.ClusterEnd];
        for (var i = 0; i < 3; i++)
        {
            canvas.FillColor = dots[i];
            canvas.FillCircle(sb.Center.X + (i - 1) * d * 2.4f, sb.Center.Y, d);
        }
        AddTarget(DashboardAction.CycleStyle, sb);
    }

    void StatusBar(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.3f);
        var (label, color) = s.GpsMode ? ("GPS SPEED · NO ADAPTER", Theme.AccentStart) : s.Link switch
        {
            LinkState.Live => ("OBD-II LIVE", Theme.Ok),
            LinkState.Demo => ("DEMO", Theme.Warning),
            LinkState.Connecting => ("CONNECTING", Theme.AccentStart),
            LinkState.Lost => ("SIGNAL LOST", Theme.Danger),
            _ => ("OFFLINE", Theme.TextMuted)
        };
        var x = r.X + r.Height * 0.45f;
        var dot = r.Height * 0.1f;
        canvas.SetShadow(SizeF.Zero, dot * 3, color);
        canvas.FillColor = color;
        canvas.FillCircle(x + dot, r.Center.Y, dot);
        canvas.SetShadow(SizeF.Zero, 0, null);
        x += dot * 3.5f;
        var fs = r.Height * 0.32f;
        var w = canvas.GetStringSize(label, Theme.LabelFont, fs).Width;
        GaugePainter.Text(canvas, label, new RectF(x, r.Y, w + 4, r.Height), Theme.LabelFont, fs, color, HorizontalAlignment.Left);
        x += w + fs * 1.2f;
        if (s.ConnectTarget is not null)
            x = ConnectPill(canvas, x, r, fs) + fs * 0.8f;

        // Right side, from the edge inwards: EXIT, clock, now playing (with controls), check-engine badge.
        var right = r.Right - r.Height * 0.35f;
        if (ShowExit)
        {
            var ew = r.Height * 1.9f;
            var exit = new RectF(right - ew, r.Y + r.Height * 0.18f, ew, r.Height * 0.64f);
            canvas.FillColor = Theme.Danger.WithAlpha(0.14f);
            canvas.FillRoundedRectangle(exit, exit.Height * 0.3f);
            canvas.StrokeColor = Theme.Danger.WithAlpha(0.55f);
            canvas.StrokeSize = 1;
            canvas.DrawRoundedRectangle(exit, exit.Height * 0.3f);
            GaugePainter.Text(canvas, "EXIT", exit, Theme.LabelFont, fs * 0.85f, Theme.Danger);
            AddTarget(DashboardAction.Exit, exit);
            right = exit.X - r.Height * 0.3f;

            // Style button: three dots in the current style's colours; a tap cycles Chill → Sport → Track → Vibrant.
            var sb = new RectF(right - r.Height * 0.64f, exit.Y, r.Height * 0.64f, exit.Height);
            canvas.FillColor = DashboardTheme.Lerp(Theme.Panel, Theme.Background, 0.6);
            canvas.FillRoundedRectangle(sb, sb.Height * 0.3f);
            canvas.StrokeColor = Theme.PanelBorder;
            canvas.StrokeSize = 1;
            canvas.DrawRoundedRectangle(sb, sb.Height * 0.3f);
            var d = sb.Height * 0.13f;
            Color[] dots = [Theme.AccentStart, Theme.ClusterMid, Theme.ClusterEnd];
            for (var i = 0; i < 3; i++)
            {
                canvas.FillColor = dots[i];
                canvas.FillCircle(sb.Center.X + (i - 1) * d * 2.4f, sb.Center.Y, d);
            }
            AddTarget(DashboardAction.CycleStyle, sb);
            right = sb.X - r.Height * 0.35f;
        }

        var clockW = canvas.GetStringSize("88:88", Theme.ValueFont, r.Height * 0.4f).Width + 4;
        GaugePainter.Text(canvas, s.Clock.ToString("HH:mm"), new RectF(right - clockW, r.Y, clockW, r.Height),
            Theme.ValueFont, r.Height * 0.4f, Theme.TextPrimary, HorizontalAlignment.Right);
        right -= clockW + r.Height * 0.45f;

        var left = x;
        if (s.NowPlaying is { } media)
            right = NowPlaying(canvas, r, media, left + r.Width * 0.22f, right, fs) - r.Height * 0.3f;

        if (s.MilOn || s.TroubleCodeCount > 0)
        {
            var text = s.TroubleCodeCount > 0 ? $"CHECK ENGINE · {s.TroubleCodeCount}" : "CHECK ENGINE";
            var bw = canvas.GetStringSize(text, Theme.LabelFont, fs * 0.85f).Width + r.Height * 0.6f;
            var badge = new RectF(right - bw, r.Y + r.Height * 0.2f, bw, r.Height * 0.6f);
            canvas.FillColor = Theme.Warning.WithAlpha(0.15f);
            canvas.FillRoundedRectangle(badge, badge.Height / 2);
            canvas.StrokeColor = Theme.Warning.WithAlpha(0.6f);
            canvas.StrokeSize = 1;
            canvas.DrawRoundedRectangle(badge, badge.Height / 2);
            GaugePainter.Text(canvas, text, badge, Theme.LabelFont, fs * 0.85f, Theme.Warning);
            right = badge.X - r.Height * 0.3f;
        }

        // Whatever room is left after the link label: protocol, battery, outside temperature.
        var details = new List<string>();
        if (s.NowPlaying is null && s.ProtocolLabel is { } protocol) details.Add(protocol);
        if (s[MetricId.ControlModuleVoltage] is { } volts) details.Add($"{F(volts, "0.0")} V");
        if (s[MetricId.AmbientAirTemperature] is { } outside) details.Add($"{F(outside, "0")}°C");
        if (details.Count > 0 && right - left > r.Height * 2)
            GaugePainter.Text(canvas, "·  " + string.Join("  ·  ", details), new RectF(left, r.Y, right - left, r.Height),
                Theme.BodyFont, fs * 0.9f, Theme.TextSecondary, HorizontalAlignment.Left);
    }

    /// <summary>♪ title · artist and ⏮ ⏯ ⏭, laid out leftwards from <paramref name="right"/>. Returns where it starts.</summary>
    float NowPlaying(ICanvas canvas, RectF r, NowPlayingInfo media, float minX, float right, float fs)
    {
        var b = r.Height * 0.62f;              // button size
        var y = r.Y + (r.Height - b) / 2;
        var next = new RectF(right - b, y, b, b);
        var play = new RectF(next.X - b * 1.15f, y, b, b);
        var prev = new RectF(play.X - b * 1.15f, y, b, b);
        foreach (var (action, rect) in new[] { (DashboardAction.MediaPrevious, prev), (DashboardAction.MediaPlayPause, play), (DashboardAction.MediaNext, next) })
        {
            canvas.FillColor = action == DashboardAction.MediaPlayPause ? Theme.AccentStart.WithAlpha(0.18f) : DashboardTheme.Lerp(Theme.Panel, Theme.Background, 0.6);
            canvas.FillRoundedRectangle(rect, rect.Height * 0.3f);
            canvas.StrokeColor = action == DashboardAction.MediaPlayPause ? Theme.AccentStart.WithAlpha(0.6f) : Theme.PanelBorder;
            canvas.StrokeSize = 1;
            canvas.DrawRoundedRectangle(rect, rect.Height * 0.3f);
            ClusterPainter.MediaGlyph(canvas, rect, action, media.IsPlaying, Theme);
            AddTarget(action, rect);
        }

        var textRight = prev.X - b * 0.3f;
        var text = media.Artist is { Length: > 0 } artist ? $"{media.Title}  ·  {artist}" : media.Title;
        var maxW = Math.Max(0, textRight - minX - b * 0.6f);
        var size = fs * 0.88f;
        var w = Math.Min(canvas.GetStringSize(text, Theme.BodyFont, size).Width + 4, maxW);
        if (w < b * 2)
            return prev.X;
        if (canvas.GetStringSize(text, Theme.BodyFont, size).Width > maxW)
            text = ClusterPainter.Ellipsize(canvas, text, Theme.BodyFont, size, maxW);
        GaugePainter.Text(canvas, text, new RectF(textRight - w, r.Y, w, r.Height), Theme.BodyFont, size,
            media.IsPlaying ? Theme.TextPrimary : Theme.TextSecondary, HorizontalAlignment.Right);
        // A drawn note (not a ♪ character: not every font on every phone has it).
        var nx = textRight - w - b * 0.45f;
        var u = b * 0.13f;
        canvas.FillColor = Theme.AccentEnd;
        canvas.FillEllipse(nx - u * 1.3f, r.Center.Y + u * 0.6f, u * 1.6f, u * 1.2f);
        canvas.FillRectangle(nx + u * 0.05f, r.Center.Y - u * 2.2f, u * 0.38f, u * 3.4f);
        canvas.FillRectangle(nx + u * 0.05f, r.Center.Y - u * 2.2f, u * 1.3f, u * 0.38f);
        return textRight - w - b * 0.6f;
    }


    void EfficiencyCard(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.14f);
        var p = r.Height * 0.12f;
        var inner = new RectF(r.X + p * 1.2f, r.Y + p * 0.7f, r.Width - p * 2.4f, r.Height - p * 1.4f);
        var row = inner.Height / 6f;
        var flow = s[MetricId.FuelFlow];
        GaugePainter.Text(canvas, "FUEL EFFICIENCY", new RectF(inner.X, inner.Y, inner.Width * 0.6f, row), Theme.LabelFont, row * 0.62f, Theme.TextPrimary, HorizontalAlignment.Left);
        GaugePainter.Text(canvas, flow is { } fl ? $"FLOW {F(fl, "0.0")} L/h" : "", new RectF(inner.X + inner.Width * 0.45f, inner.Y, inner.Width * 0.55f, row),
            Theme.BodyFont, row * 0.58f, Theme.TextSecondary, HorizontalAlignment.Right);

        GaugePainter.Text(canvas, "INSTANT", new RectF(inner.X, inner.Y + row * 1.3f, inner.Width / 2, row), Theme.LabelFont, row * 0.5f, Theme.TextMuted, HorizontalAlignment.Left);
        GaugePainter.Text(canvas, "TRIP AVG", new RectF(inner.Center.X, inner.Y + row * 1.3f, inner.Width / 2, row), Theme.LabelFont, row * 0.5f, Theme.TextMuted, HorizontalAlignment.Right);

        var instant = s[MetricId.InstantEconomy];
        var avg = s.Snapshot.Trip.AverageEconomy;
        var moving = s[MetricId.VehicleSpeed] is >= 3;
        var instantText = instant is { } e ? $"{F(e, "0.0")} km/L" : moving ? "—" : "IDLE";
        GaugePainter.Text(canvas, instantText, new RectF(inner.X, inner.Y + row * 2.3f, inner.Width * 0.55f, row * 1.9f), Theme.ValueFont, row * 1.25f,
            Theme.AccentEnd, HorizontalAlignment.Left);
        GaugePainter.Text(canvas, avg is { } a ? $"{F(a, "0.0")} km/L" : "—", new RectF(inner.Center.X - inner.Width * 0.05f, inner.Y + row * 2.3f, inner.Width * 0.55f, row * 1.9f),
            Theme.ValueFont, row * 1.05f, Theme.TextPrimary, HorizontalAlignment.Right);

        var bar = new RectF(inner.X, inner.Bottom - row * 0.55f, inner.Width, row * 0.45f);
        ClusterPainter.Bar(canvas, bar, instant is { } ie ? ie / 25.0 : 0, Theme.AccentStart, Theme.AccentEnd, Theme);
    }

    void DistanceCard(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.16f);
        var trip = s.Snapshot.Trip;
        var range = s[MetricId.EstimatedRange];
        var tiles = new (string Label, string Value, string Unit)[]
        {
            ("RANGE", range is { } rg ? (s.FuelEstimated ? "≈" : "") + F(rg, "0") : "—", "km"),
            ("ODOMETER", s.OdometerKm is { } odo ? F(odo, "#,0") : "—", s.OdometerKm is null ? "tap to set" : "km"),
            ("TRIP", F(trip.DistanceKm, trip.DistanceKm < 100 ? "0.0" : "0"), "km"),
        };
        var p = r.Height * 0.1f;
        var tw = (r.Width - p * 4) / 3;
        for (var i = 0; i < tiles.Length; i++)
        {
            var t = new RectF(r.X + p + i * (tw + p), r.Y + p, tw, r.Height - p * 2);
            canvas.FillColor = DashboardTheme.Lerp(Theme.Panel, Theme.Background, 0.6);
            canvas.FillRoundedRectangle(t, t.Height * 0.14f);
            canvas.StrokeColor = Theme.PanelBorder;
            canvas.StrokeSize = 1;
            canvas.DrawRoundedRectangle(t, t.Height * 0.14f);
            var (label, value, unit) = tiles[i];
            if (label == "ODOMETER")
                AddTarget(DashboardAction.SetOdometer, t);
            GaugePainter.Text(canvas, label, new RectF(t.X, t.Y + t.Height * 0.06f, t.Width, t.Height * 0.25f), Theme.LabelFont, t.Height * 0.15f, Theme.TextMuted);
            GaugePainter.Text(canvas, value, new RectF(t.X + t.Width * 0.06f, t.Y + t.Height * 0.32f, t.Width * 0.88f, t.Height * 0.38f), Theme.ValueFont, t.Height * 0.3f, Theme.TextPrimary);
            GaugePainter.Text(canvas, unit, new RectF(t.X, t.Y + t.Height * 0.72f, t.Width, t.Height * 0.22f), Theme.BodyFont, t.Height * 0.14f, Theme.TextSecondary);
        }
    }

    void TemperatureCard(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.18f);
        var throttle = s[MetricId.RelativeThrottle] ?? s[MetricId.AbsoluteThrottle];
        var throttleId = s[MetricId.RelativeThrottle] is not null ? MetricId.RelativeThrottle : MetricId.AbsoluteThrottle;
        var items = new List<(string Label, MetricId Id, string Text)>
        {
            ("COOLANT", MetricId.CoolantTemperature, Deg(s[MetricId.CoolantTemperature])),
            s[MetricId.EngineOilTemperature] is { } oil
                ? ("OIL TEMP", MetricId.EngineOilTemperature, Deg(oil))
                : ("BATTERY", MetricId.ControlModuleVoltage, s[MetricId.ControlModuleVoltage] is { } v ? $"{F(v, "0.0")} V" : "—"),
            ("INTAKE", MetricId.IntakeAirTemperature, Deg(s[MetricId.IntakeAirTemperature])),
            ("THROTTLE", throttleId, throttle is { } t ? $"{F(t, "0")}%" : "—"),
        };
        var cw = r.Width / items.Count;
        var labelSize = Math.Min(r.Height * 0.15f, cw * 0.12f);   // one size for all four labels
        for (var i = 0; i < items.Count; i++)
        {
            var c = new RectF(r.X + i * cw, r.Y, cw, r.Height);
            if (i > 0)
            {
                canvas.StrokeColor = Theme.PanelBorder;
                canvas.StrokeSize = 1;
                canvas.DrawLine(c.X, c.Y + c.Height * 0.2f, c.X, c.Bottom - c.Height * 0.2f);
            }
            var (label, id, text) = items[i];
            var level = s.Catalog[id].Evaluate(s[id]);
            var color = level is MetricLevel.Warning or MetricLevel.Danger ? Theme.ForLevel(level)
                : id is MetricId.RelativeThrottle or MetricId.AbsoluteThrottle ? Theme.AccentStart : Theme.TextPrimary;
            GaugePainter.Text(canvas, label, new RectF(c.X, c.Y + c.Height * 0.14f, c.Width, c.Height * 0.26f), Theme.LabelFont, labelSize, Theme.TextMuted);
            GaugePainter.Text(canvas, text, new RectF(c.X + c.Width * 0.06f, c.Y + c.Height * 0.42f, c.Width * 0.88f, c.Height * 0.4f), Theme.ValueFont, c.Height * 0.28f, color);
        }
    }

    void BottomBars(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.3f);
        var half = r.Width / 2;
        var fs = r.Height * 0.3f;

        // Fuel: E ━━━━ F  52% (34 L)
        var fuel = s[MetricId.FuelLevel];
        var tank = s.Catalog.Profile.FuelTankLitres;
        var fuelText = fuel is { } f ? $"{(s.FuelEstimated ? "≈" : "")}{F(f, "0")}% ({F(f / 100 * tank, "0")} L)" : s.FuelEstimated ? "tap to set" : "—";
        if (s.FuelEstimated)
            AddTarget(DashboardAction.SetFuel, new RectF(r.X, r.Y, half, r.Height));   // tap: "Filled up" / litres in tank
        var low = fuel is { } fl && fl <= s.Catalog.Profile.LowFuelWarnPercent;
        Gauge(canvas, new RectF(r.X, r.Y, half, r.Height), "FUEL", "E", "F", fuel is { } fv ? fv / 100 : null, fuelText,
            Theme.Danger, Theme.Ok, low ? Theme.Danger : Theme.AccentStart, low ? Theme.Warning : Theme.ClusterMid, low ? Theme.Danger : Theme.TextPrimary, fs);

        canvas.StrokeColor = Theme.PanelBorder;
        canvas.StrokeSize = 1;
        canvas.DrawLine(r.X + half, r.Y + r.Height * 0.25f, r.X + half, r.Bottom - r.Height * 0.25f);

        // Coolant: C ━━━━ H  92°C   (scale 50–130 °C, like a cluster needle)
        var ect = s[MetricId.CoolantTemperature];
        var level = s.Catalog[MetricId.CoolantTemperature].Evaluate(ect);
        Gauge(canvas, new RectF(r.X + half, r.Y, half, r.Height), "ECT", "C", "H", ect is { } e ? (e - 50) / 80 : null, Deg(ect),
            Theme.AccentStart, Theme.Danger, Theme.AccentStart, level is MetricLevel.Danger ? Theme.Danger : level is MetricLevel.Warning ? Theme.Warning : Theme.Ok,
            level is MetricLevel.Warning or MetricLevel.Danger ? Theme.ForLevel(level) : Theme.TextPrimary, fs);
    }

    void Gauge(ICanvas canvas, RectF r, string label, string lo, string hi, double? fraction, string text,
        Color loColor, Color hiColor, Color barFrom, Color barTo, Color textColor, float fs)
    {
        var x = r.X + r.Height * 0.45f;
        var lw = canvas.GetStringSize(label, Theme.LabelFont, fs).Width;
        GaugePainter.Text(canvas, label, new RectF(x, r.Y, lw + 2, r.Height), Theme.LabelFont, fs, Theme.TextSecondary, HorizontalAlignment.Left);
        x += lw + fs * 0.9f;
        var textW = r.Width * 0.3f;
        GaugePainter.Text(canvas, lo, new RectF(x, r.Y, fs, r.Height), Theme.ValueFont, fs, loColor, HorizontalAlignment.Left);
        x += fs * 1.2f;
        var barEnd = r.Right - textW - fs * 1.8f;
        ClusterPainter.Bar(canvas, new RectF(x, r.Center.Y - r.Height * 0.07f, Math.Max(10, barEnd - x), r.Height * 0.14f), fraction, barFrom, barTo, Theme);
        GaugePainter.Text(canvas, hi, new RectF(barEnd + fs * 0.4f, r.Y, fs, r.Height), Theme.ValueFont, fs, hiColor, HorizontalAlignment.Left);
        GaugePainter.Text(canvas, text, new RectF(r.Right - textW - r.Height * 0.3f, r.Y, textW, r.Height), Theme.ValueFont, fs * 1.05f, textColor, HorizontalAlignment.Right);
    }

    static string Deg(double? celsius) => celsius is { } c ? $"{F(c, "0")}°C" : "—";

    void Portrait(ICanvas canvas, RectF rect, DashboardState s)
    {
        var pad = rect.Width * 0.05f;
        var topH = rect.Width * 0.09f;
        var topLine = new RectF(rect.X + pad, rect.Y + pad * 0.5f, rect.Width - pad * 2, topH);
        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, topLine, alert, Theme, s.Clock);
        else
            TopLine(canvas, topLine, s);
        if (s.GpsMode)
        {
            var g = Math.Min(rect.Width - pad * 2, rect.Height - topH - pad * 2);
            GpsDial(canvas, new RectF(rect.Center.X - g / 2, rect.Y + topH + pad, g, g), s, Theme, Needles);
            return;
        }
        var size = Math.Min(rect.Width - pad * 2, (rect.Height - topH - rect.Width * 0.5f) / 2);
        var x = rect.Center.X - size / 2;
        var y = rect.Y + topH + pad;
        Speed(canvas, new RectF(x, y, size, size), s);
        Rpm(canvas, new RectF(x, y + size, size, size), s);
        ValuesRow(canvas, new RectF(rect.X + pad, y + size * 2 + pad, rect.Width - pad * 2, rect.Width * 0.5f), s, columns: 3);
    }

    /// <summary>
    /// The single GPS speedometer (no adapter connected), shared with the car screen, in the gauge
    /// face the driver picked (Classic has the gliding needle, Digital the huge number and thick arc).
    /// </summary>
    public static void GpsDial(ICanvas canvas, RectF rect, DashboardState s, DashboardTheme theme, NeedleAnimator? needles = null)
    {
        var maxSpeed = s.Snapshot.Trip.MaxSpeedKph;
        var def = s.Catalog[MetricId.VehicleSpeed];
        ClusterPainter.Dial(canvas, rect, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], theme,
            new ClusterPainter.DialStyle(20, 1, "GPS SPEED", "KM/H",
                s.GpsHasFix ? (maxSpeed > 0 ? $"MAX {F(maxSpeed, "0")}" : "phone GPS") : "no GPS signal",
                s.GpsHasFix ? null : theme.Warning).Animated(needles, MetricId.VehicleSpeed, def, s[MetricId.VehicleSpeed]));
    }

    /// <summary>
    /// The digital dial leaves its bottom open (the 270° arc ends at about 83 % of the radius below
    /// the centre), so its drawing is only about this share of its size tall: sized against this, the
    /// dial grows into that gap instead of leaving it empty.
    /// </summary>
    public static float GpsDialHeightRatio(DashboardTheme theme) => theme.Face == GaugeFace.Digital ? 0.9f : 1f;

    /// <summary>A dial of <paramref name="size"/> centred in <paramref name="area"/> (its drawing is centred on the box).</summary>
    public static RectF GpsDialRect(RectF area, float size) =>
        new(area.Center.X - size / 2, area.Center.Y - size / 2, size, size);

    void Speed(ICanvas canvas, RectF rect, DashboardState s) =>
        GaugePainter.RadialGauge(canvas, rect, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], Theme,
            new RadialGaugeStyle { MajorStep = 20, MinorStep = 10, Caption = "km/h", Minimal = true });

    void Rpm(ICanvas canvas, RectF rect, DashboardState s) =>
        GaugePainter.RadialGauge(canvas, rect, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm], Theme,
            new RadialGaugeStyle { MajorStep = 1000, MinorStep = 250, LabelDivisor = 1000, Caption = "rpm", Minimal = true });

    /// <summary>Link dot on the left, faults and clock on the right — nothing else.</summary>
    void TopLine(ICanvas canvas, RectF r, DashboardState s)
    {
        var (label, color) = s.GpsMode ? ("GPS", Theme.AccentStart) : s.Link switch
        {
            LinkState.Live => ("LIVE", Theme.Ok),
            LinkState.Demo => ("DEMO", Theme.Warning),
            LinkState.Connecting => ("CONNECTING", Theme.AccentStart),
            LinkState.Lost => ("SIGNAL LOST", Theme.Danger),
            _ => ("OFFLINE", Theme.TextMuted)
        };
        var dot = r.Height * 0.16f;
        canvas.SetShadow(SizeF.Zero, dot * 3, color);
        canvas.FillColor = color;
        canvas.FillCircle(r.X + dot, r.Center.Y, dot);
        canvas.SetShadow(SizeF.Zero, 0, null);
        GaugePainter.Text(canvas, label, new RectF(r.X + dot * 3, r.Y, r.Width * 0.3f, r.Height), Theme.LabelFont, r.Height * 0.38f, Theme.TextSecondary, HorizontalAlignment.Left);
        if (s.ConnectTarget is not null)
        {
            var lw = canvas.GetStringSize(label, Theme.LabelFont, r.Height * 0.38f).Width;
            ConnectPill(canvas, r.X + dot * 3 + lw + r.Height * 0.4f, r, r.Height * 0.38f);
        }

        GaugePainter.Text(canvas, s.Clock.ToString("HH:mm"), new RectF(r.Right - r.Width * 0.2f, r.Y, r.Width * 0.2f, r.Height), Theme.ValueFont, r.Height * 0.46f, Theme.TextPrimary, HorizontalAlignment.Right);
        if (s.MilOn || s.TroubleCodeCount > 0)
        {
            var text = s.TroubleCodeCount > 0 ? $"CHECK ENGINE · {s.TroubleCodeCount}" : "CHECK ENGINE";
            GaugePainter.Text(canvas, text, new RectF(r.Center.X - r.Width * 0.2f, r.Y, r.Width * 0.4f, r.Height), Theme.LabelFont, r.Height * 0.38f, Theme.Warning);
        }
    }

    /// <summary>
    /// Five readouts, text only, divided by hairlines: coolant, fuel + range, km/L, trip, odometer.
    /// Colour appears only when a value is out of range.
    /// </summary>
    void ValuesRow(ICanvas canvas, RectF r, DashboardState s, int columns = 5)
    {
        var trip = s.Snapshot.Trip;
        var economy = s[MetricId.InstantEconomy];
        var items = new List<(string Label, MetricId? Id, string Value, string Unit)>
        {
            ("COOLANT", MetricId.CoolantTemperature, s.Catalog[MetricId.CoolantTemperature].Format(s[MetricId.CoolantTemperature]), "°C"),
            ("FUEL", MetricId.FuelLevel, s.Catalog[MetricId.FuelLevel].Format(s[MetricId.FuelLevel]),
                s[MetricId.EstimatedRange] is { } range ? $"% · {F(range, "0")} km" : "%"),
            economy is not null
                ? ("KM/L", MetricId.InstantEconomy, F(economy.Value, "0.0"), trip.AverageEconomy is { } avg ? $"avg {F(avg, "0.0")}" : "")
                : ("KM/L · TRIP", null, trip.AverageEconomy is { } avg2 ? F(avg2, "0.0") : "—", ""),
            ("TRIP", null, F(trip.DistanceKm, trip.DistanceKm < 100 ? "0.0" : "0"), "km"),
            ("ODO", null, s.OdometerKm is { } odo ? F(odo, "#,0") : "—", s.OdometerKm is null ? "set in Trip" : "km"),
        };

        var rows = (int)Math.Ceiling(items.Count / (double)columns);
        var cellW = r.Width / columns;
        var cellH = r.Height / rows;
        for (var i = 0; i < items.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var cell = new RectF(r.X + col * cellW, r.Y + row * cellH, cellW, cellH);
            var (label, id, value, unit) = items[i];
            var level = id is { } metric ? s.Catalog[metric].Evaluate(s[metric]) : MetricLevel.Normal;
            var valueColor = level is MetricLevel.Warning or MetricLevel.Danger ? Theme.ForLevel(level) : Theme.TextPrimary;

            if (col > 0)
            {
                canvas.StrokeColor = Theme.PanelBorder;
                canvas.StrokeSize = 1;
                canvas.DrawLine(cell.X, cell.Y + cell.Height * 0.18f, cell.X, cell.Bottom - cell.Height * 0.12f);
            }

            GaugePainter.Text(canvas, label, new RectF(cell.X, cell.Y, cell.Width, cell.Height * 0.36f), Theme.LabelFont, cell.Height * 0.2f, Theme.TextMuted);

            // Value centred, unit underneath: never side by side, so nothing has to squeeze or wrap.
            var inset = cell.Width * 0.06f;
            GaugePainter.Text(canvas, value, new RectF(cell.X + inset, cell.Y + cell.Height * 0.32f, cell.Width - inset * 2, cell.Height * 0.42f),
                Theme.ValueFont, cell.Height * 0.38f, valueColor);
            if (!string.IsNullOrEmpty(unit))
                GaugePainter.Text(canvas, unit, new RectF(cell.X + inset, cell.Y + cell.Height * 0.76f, cell.Width - inset * 2, cell.Height * 0.22f),
                    Theme.BodyFont, cell.Height * 0.15f, Theme.TextMuted);
        }
    }

    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
}
