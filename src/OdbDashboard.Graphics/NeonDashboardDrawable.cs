using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// The "Neon" layout: two tall glowing arcs at the screen edges (speed left, rpm right) with their
/// readings drawn the same way, a perspective grid with a glowing road and a Honda City-style
/// sedan between them, a status pill with the drive mode on top and fuel · odometer · coolant
/// along the bottom. The grid scrolls with the distance driven.
/// </summary>
public sealed class NeonDashboardDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.ForStyle(DashboardStyle.Neon);
    public SizeF? ViewSize { get; set; }

    /// <summary>Arcs glide to each reading; shared with the host's animation loop.</summary>
    public NeedleAnimator Needles { get; set; } = new();

    static readonly Color Cyan = Color.FromArgb("#21E6FF");
    static readonly Color CyanDim = Color.FromArgb("#0E8FB0");
    static readonly Color Green = Color.FromArgb("#3DFF8A");
    static readonly Color Yellow = Color.FromArgb("#FFE14D");
    static readonly Color Magenta = Color.FromArgb("#FF3EC8");
    static readonly Color Violet = Color.FromArgb("#9B5CFF");
    static readonly Color Orange = Color.FromArgb("#FF9A2E");
    static readonly Color GridBlue = Color.FromArgb("#2E7BFF");

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var r = ViewSize is { Width: > 0, Height: > 0 } size ? new RectF(0, 0, size.Width, size.Height) : dirtyRect;
        canvas.SaveState();
        canvas.ClipRectangle(r);
        Background(canvas, r);
        if (State is { } s)
        {
            Needles.BeginFrame();
            Layout(canvas, r, s);
            Needles.EndFrame();
        }
        canvas.RestoreState();
    }

    /// <summary>Draws the layout into <paramref name="r"/> (for hosts that already started the frame).</summary>
    public void DrawInto(ICanvas canvas, RectF r, DashboardState s)
    {
        Background(canvas, r);
        Layout(canvas, r, s);
    }

    void Background(ICanvas canvas, RectF r)
    {
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(r);
        // A soft blue haze behind the road.
        var haze = new RadialGradientPaint
        {
            StartColor = Theme.BackgroundGlow,
            EndColor = Theme.Background,
            Center = new Point(0.5, 0.55),
            Radius = 0.6
        };
        // Gradient fills are wrapped in Save/Restore: on Android the gradient otherwise stays on the
        // paint and every later fill (road, tail lights, pills) is drawn with it.
        canvas.SaveState();
        canvas.SetFillPaint(haze, r);
        canvas.FillRectangle(r);
        canvas.RestoreState();
    }

    void Layout(ICanvas canvas, RectF r, DashboardState s)
    {
        var h = r.Height;
        var w = r.Width;
        var top = new RectF(r.Center.X - w * 0.3f, r.Y + h * 0.03f, w * 0.6f, h * 0.1f);
        var bottom = new RectF(r.X + w * 0.03f, r.Bottom - h * 0.135f, w * 0.94f, h * 0.105f);

        // Arcs: one circle per side, sized so each spans most of the height.
        const double theta = 58 * Math.PI / 180;
        var arcTop = top.Bottom + h * 0.05f;
        var arcBottom = bottom.Y - h * 0.035f;
        var cy = (arcTop + arcBottom) / 2;
        var radius = (float)((arcBottom - arcTop) / 2 / Math.Sin(theta));
        var stroke = h * 0.06f;
        var leftCx = r.X + w * 0.035f + stroke + radius;
        var rightCx = r.Right - w * 0.035f - stroke - radius;

        // Speed on the left, rpm on the right; both drawn the same way.
        var speedDef = s.Catalog[MetricId.VehicleSpeed];
        var speed = s[MetricId.VehicleSpeed];
        var speedShown = Needles.Value(MetricId.VehicleSpeed, speed, speedDef.Maximum - speedDef.Minimum);
        // The arc lags the reading, so a reading well below it means the car is slowing down.
        var braking = speed is { } now && speedShown is { } was && was - now > 1.5;
        Road(canvas, r, top.Bottom + h * 0.09f, bottom.Y - h * 0.02f, s, braking);

        Arc(canvas, leftCx, cy, radius, theta, stroke, left: true, speedShown is { } sv ? speedDef.Fraction(sv) : 0, Accent(speedDef.Evaluate(speed)));

        var rpmDef = s.Catalog[MetricId.EngineRpm];
        var rpm = s[MetricId.EngineRpm];
        var rpmShown = Needles.Value(MetricId.EngineRpm, rpm, rpmDef.Maximum - rpmDef.Minimum);
        Arc(canvas, rightCx, cy, radius, theta, stroke, left: false, rpmShown is { } rv ? rpmDef.Fraction(rv) : 0, Accent(rpmDef.Evaluate(rpm)));

        // Scale ends.
        var endSize = h * 0.042f;
        var dy = (float)(radius * Math.Sin(theta));
        var dx = (float)(radius * Math.Cos(theta));
        Label(canvas, F(speedDef.Maximum, "0"), leftCx - dx + stroke * 1.7f, cy - dy, endSize, Theme.TextMuted);
        Label(canvas, "0", leftCx - dx + stroke * 1.4f, cy + dy, endSize, Theme.TextMuted);
        Label(canvas, $"{F(rpmDef.Maximum / 1000, "0")}k", rightCx + dx - stroke * 1.5f, cy - dy, endSize, Theme.TextMuted);
        Label(canvas, "0", rightCx + dx - stroke * 1.4f, cy + dy, endSize, Theme.TextMuted);

        var bw = w * 0.26f;
        var lx = leftCx - radius + stroke * 1.9f;
        var rx = rightCx + radius - stroke * 1.9f;
        Reading(canvas, new RectF(lx, cy, bw, 0), h, speed is { } sp ? F(sp, "0") : "—", "km/h", Accent(speedDef.Evaluate(speed))[1], HorizontalAlignment.Left,
            s.Snapshot[MetricId.InstantEconomy] is { } kml ? ($"{F(kml, "0.0")} km/L", Theme.TextSecondary) : null);
        Reading(canvas, new RectF(rx - bw, cy, bw, 0), h, rpm is { } rr ? F(rr, "0") : "—", "rpm", Accent(rpmDef.Evaluate(rpm))[1], HorizontalAlignment.Right,
            s[MetricId.EngineLoad] is { } load ? ($"LOAD {F(load, "0")}%", Theme.TextSecondary) : null);

        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, new RectF(r.X + w * 0.03f, r.Y + h * 0.025f, w * 0.94f, h * 0.12f), alert, Theme, s.Clock);
        else
            TopPill(canvas, top, s);
        BottomBar(canvas, bottom, s);
    }

    /// <summary>One accent colour everywhere; amber / red only when a value needs attention.</summary>
    Color[] Accent(MetricLevel level) => level switch
    {
        MetricLevel.Danger => [Theme.Danger, Theme.Danger],
        MetricLevel.Warning => [Orange, Orange],
        _ => [CyanDim, Cyan]
    };

    /// <summary>A big glowing number centred on <c>r.Y</c>, its unit under it and an optional extra line.</summary>
    void Reading(ICanvas canvas, RectF r, float h, string value, string unit, Color color, HorizontalAlignment align, (string Text, Color Color)? extra)
    {
        var size = h * 0.235f;
        var font = Theme.DigitFont ?? Theme.ValueFont;
        var box = new RectF(r.X, r.Y - size * 0.72f, r.Width, size * 1.1f);
        canvas.SaveState();
        if (Theme.Glow > 0) canvas.SetShadow(SizeF.Zero, size * 0.16f * Theme.Glow, color.WithAlpha(0.75f));
        GaugePainter.Text(canvas, value, box, font, size, color, align);
        canvas.RestoreState();
        // Drawn twice more, a hair apart, for a heavier stroke than the font's own bold.
        var nudge = size * 0.012f;
        GaugePainter.Text(canvas, value, new RectF(box.X - nudge, box.Y, box.Width, box.Height), font, size, color, align);
        GaugePainter.Text(canvas, value, new RectF(box.X + nudge, box.Y, box.Width, box.Height), font, size, color, align);
        GaugePainter.Text(canvas, unit, new RectF(r.X, box.Bottom - h * 0.01f, r.Width, h * 0.065f), Theme.LabelFont, h * 0.052f, Theme.TextSecondary, align);
        if (extra is { } e)
            GaugePainter.Text(canvas, e.Text, new RectF(r.X, box.Bottom + h * 0.055f, r.Width, h * 0.06f), Theme.LabelFont, h * 0.044f, e.Color, align);
    }

    // ── Pieces ───────────────────────────────────────────────────────────────

    /// <summary>A tall arc at the screen edge, filled from the bottom by <paramref name="fraction"/>.</summary>
    void Arc(ICanvas canvas, float cx, float cy, float radius, double theta, float stroke, bool left, double fraction, Color[] colors)
    {
        const int slices = 48;
        PointF At(double t)
        {
            // t: 0 = bottom end, 1 = top end.
            var a = -theta + t * 2 * theta;
            var x = (float)(radius * Math.Cos(a));
            return new PointF(left ? cx - x : cx + x, cy - (float)(radius * Math.Sin(a)));
        }

        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeSize = stroke;
        canvas.StrokeColor = DashboardTheme.Lerp(Theme.Track, colors[0], 0.18);
        var track = new PathF(At(0));
        for (var i = 1; i <= slices; i++) track.LineTo(At((double)i / slices));
        canvas.DrawPath(track);

        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0.002)
            return;
        var n = Math.Max(2, (int)(slices * fraction));
        if (Theme.Glow > 0)
        {
            // One blurred pass under the whole lit part (cheap), then the crisp gradient on top.
            var lit = new PathF(At(0));
            for (var i = 1; i <= n; i++) lit.LineTo(At(fraction * i / n));
            canvas.SaveState();
            canvas.SetShadow(SizeF.Zero, stroke * 1.4f * Theme.Glow, Gradient(colors, fraction).WithAlpha(0.85f));
            canvas.StrokeColor = Gradient(colors, fraction * 0.6);
            canvas.DrawPath(lit);
            canvas.RestoreState();
        }
        canvas.StrokeLineCap = LineCap.Butt;
        for (var i = 0; i < n; i++)
        {
            var t0 = fraction * i / n;
            var t1 = fraction * (i + 1) / n;
            canvas.StrokeColor = Gradient(colors, (t0 + t1) / 2);
            canvas.DrawLine(At(t0), At(Math.Min(1, t1 + 0.004)));
        }
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Gradient(colors, fraction);
        canvas.DrawLine(At(Math.Max(0, fraction - 0.005)), At(fraction));
    }

    static Color Gradient(Color[] colors, double t)
    {
        t = Math.Clamp(t, 0, 1) * (colors.Length - 1);
        var i = Math.Min((int)t, colors.Length - 2);
        return DashboardTheme.Lerp(colors[i], colors[i + 1], t - i);
    }

    /// <summary>Perspective grid, a glowing road bending to the horizon, and the car.</summary>
    void Road(ICanvas canvas, RectF r, float horizon, float ground, DashboardState s, bool braking)
    {
        var w = r.Width;
        var cx = r.Center.X;
        var groundHalf = w * 0.36f;
        var horizonHalf = w * 0.07f;

        canvas.SaveState();
        var clip = new PathF();
        clip.MoveTo(cx - horizonHalf * 1.6f, horizon);
        clip.LineTo(cx + horizonHalf * 1.6f, horizon);
        clip.LineTo(cx + groundHalf, ground);
        clip.LineTo(cx - groundHalf, ground);
        clip.Close();
        canvas.ClipPath(clip);

        // Grid: rays from the vanishing point, and cross lines that scroll with the distance driven.
        canvas.StrokeSize = 1f;
        canvas.StrokeColor = GridBlue.WithAlpha(0.28f);
        for (var i = -9; i <= 9; i++)
        {
            var bx = cx + i * groundHalf / 6;
            var tx = cx + i * horizonHalf / 6;
            canvas.DrawLine(tx, horizon, bx, ground);
        }
        var phase = (float)(s.Snapshot.Trip.DistanceKm * 1000 / 6 % 1);
        const int rows = 9;
        for (var k = 0; k < rows; k++)
        {
            var t = (k + phase) / rows;
            var y = horizon + (ground - horizon) * t * t;
            var half = horizonHalf + (groundHalf - horizonHalf) * t * t;
            canvas.StrokeColor = GridBlue.WithAlpha(0.12f + 0.22f * t);
            canvas.DrawLine(cx - half * 1.6f, y, cx + half * 1.6f, y);
        }

        // Road: a band bending gently to the right as it nears the horizon.
        const int steps = 24;
        var left = new List<PointF>();
        var right = new List<PointF>();
        for (var i = 0; i <= steps; i++)
        {
            var t = (float)i / steps;                       // 0 = near (bottom), 1 = horizon
            var y = ground - (ground - horizon) * (1 - (1 - t) * (1 - t));
            var bend = w * 0.09f * t * t;
            var half = w * 0.075f * (1 - t) + w * 0.004f;
            left.Add(new PointF(cx + bend - half, y));
            right.Add(new PointF(cx + bend + half, y));
        }
        var band = new PathF(left[0]);
        foreach (var p in left.Skip(1)) band.LineTo(p);
        for (var i = right.Count - 1; i >= 0; i--) band.LineTo(right[i]);
        band.Close();
        canvas.FillColor = Cyan.WithAlpha(0.13f);
        canvas.FillPath(band);
        if (Theme.Glow > 0) canvas.SetShadow(SizeF.Zero, 10 * Theme.Glow, Cyan);
        canvas.StrokeColor = Cyan.WithAlpha(0.9f);
        canvas.StrokeSize = 2f;
        foreach (var edge in new[] { left, right })
        {
            var path = new PathF(edge[0]);
            foreach (var p in edge.Skip(1)) path.LineTo(p);
            canvas.DrawPath(path);
        }
        canvas.SetShadow(SizeF.Zero, 0, null);
        canvas.RestoreState();

        Car(canvas, cx, ground - (ground - horizon) * 0.05f, w * 0.15f, braking);
    }

    /// <summary>
    /// A rear view of a Honda City-style sedan in neon outline (sloped rear glass, short boot lid,
    /// slim tail lamps joined by a bar, plate recess), centred on <paramref name="cx"/>, standing on
    /// <paramref name="baseY"/>. The tail lamps brighten while the car is slowing down.
    /// </summary>
    void Car(ICanvas canvas, float cx, float baseY, float width, bool braking)
    {
        var W = width;
        var H = width * 0.7f;
        var x0 = cx - W / 2;
        var y0 = baseY - H;
        PointF P(float fx, float fy) => new(x0 + W * fx, y0 + H * fy);
        RectF R(float fx, float fy, float fw, float fh) => new(x0 + W * fx, y0 + H * fy, W * fw, H * fh);
        PathF Poly(params float[] xy)
        {
            var path = new PathF(P(xy[0], xy[1]));
            for (var i = 2; i < xy.Length; i += 2) path.LineTo(P(xy[i], xy[i + 1]));
            path.Close();
            return path;
        }

        var body = Color.FromArgb("#0A1428");
        var line = Math.Max(1.5f, W * 0.014f);
        var red = Color.FromArgb("#FF2A4A");

        canvas.SaveState();
        // Shadow on the road and the tyres under the body.
        canvas.FillColor = Color.FromArgb("#000000").WithAlpha(0.45f);
        canvas.FillEllipse(R(-0.02f, 0.88f, 1.04f, 0.16f));
        canvas.FillColor = Color.FromArgb("#05080F");
        canvas.FillRoundedRectangle(R(0.07f, 0.8f, 0.15f, 0.2f), H * 0.04f);
        canvas.FillRoundedRectangle(R(0.78f, 0.8f, 0.15f, 0.2f), H * 0.04f);

        if (Theme.Glow > 0) canvas.SetShadow(SizeF.Zero, W * 0.06f * Theme.Glow, Cyan);
        canvas.StrokeColor = Cyan;
        canvas.StrokeSize = line;
        canvas.StrokeLineJoin = LineJoin.Round;

        // Cabin: roof curving into sloped C-pillars.
        var cabin = new PathF(P(0.13f, 0.44f));
        cabin.LineTo(P(0.25f, 0.1f));
        cabin.QuadTo(P(0.5f, 0.0f), P(0.75f, 0.1f));
        cabin.LineTo(P(0.87f, 0.44f));
        cabin.Close();
        canvas.FillColor = body;
        canvas.FillPath(cabin);
        canvas.DrawPath(cabin);

        // Mirrors.
        canvas.FillColor = body;
        foreach (var m in new[] { R(-0.04f, 0.33f, 0.11f, 0.07f), R(0.93f, 0.33f, 0.11f, 0.07f) })
        {
            canvas.FillRoundedRectangle(m, H * 0.02f);
            canvas.DrawRoundedRectangle(m, H * 0.02f);
        }

        // Body: shoulders, boot and bumper.
        var shell = Poly(0.03f, 0.44f, 0.97f, 0.44f, 0.995f, 0.56f, 0.98f, 0.84f, 0.9f, 0.9f, 0.1f, 0.9f, 0.02f, 0.84f, 0.005f, 0.56f);
        canvas.FillColor = body;
        canvas.FillPath(shell);
        canvas.DrawPath(shell);
        canvas.SetShadow(SizeF.Zero, 0, null);

        // Rear glass with a faint reflection.
        var glass = Poly(0.22f, 0.41f, 0.3f, 0.14f, 0.7f, 0.14f, 0.78f, 0.41f);
        canvas.FillColor = Color.FromArgb("#12305A");
        canvas.FillPath(glass);
        canvas.StrokeColor = Cyan.WithAlpha(0.55f);
        canvas.StrokeSize = Math.Max(1f, W * 0.008f);
        canvas.DrawPath(glass);
        canvas.StrokeColor = Color.FromArgb("#FFFFFF").WithAlpha(0.18f);
        canvas.DrawLine(P(0.36f, 0.36f), P(0.44f, 0.18f));

        // Boot lid edge, bumper crease and lower diffuser.
        canvas.StrokeColor = Cyan.WithAlpha(0.7f);
        canvas.DrawLine(P(0.16f, 0.47f), P(0.84f, 0.47f));
        canvas.DrawLine(P(0.06f, 0.75f), P(0.94f, 0.75f));
        canvas.FillColor = Color.FromArgb("#04070D");
        canvas.FillRoundedRectangle(R(0.26f, 0.8f, 0.48f, 0.07f), H * 0.02f);

        // Plate recess on the boot lid.
        var plate = R(0.37f, 0.6f, 0.26f, 0.12f);
        canvas.FillColor = Color.FromArgb("#E8EEF5").WithAlpha(0.85f);
        canvas.FillRoundedRectangle(plate, H * 0.015f);

        // Chrome bar between the lamps, a plain oval badge and the model name.
        canvas.FillColor = Color.FromArgb("#C9D6E3");
        canvas.FillRoundedRectangle(R(0.3f, 0.515f, 0.4f, 0.03f), H * 0.015f);
        canvas.StrokeColor = Color.FromArgb("#C9D6E3");
        canvas.StrokeSize = Math.Max(1f, W * 0.008f);
        canvas.DrawEllipse(R(0.465f, 0.455f, 0.07f, 0.05f));
        GaugePainter.Text(canvas, "CITY", R(0.68f, 0.58f, 0.22f, 0.08f), Theme.LabelFont, H * 0.07f, Color.FromArgb("#C9D6E3"));

        // Slim tail lamps wrapping round the corners into the boot lid.
        canvas.SetShadow(SizeF.Zero, W * (braking ? 0.1f : 0.05f), red);
        canvas.FillColor = braking ? Color.FromArgb("#FF5A70") : red;
        canvas.FillPath(Poly(0.01f, 0.5f, 0.31f, 0.495f, 0.31f, 0.56f, 0.12f, 0.575f, 0.03f, 0.63f));
        canvas.FillPath(Poly(0.99f, 0.5f, 0.69f, 0.495f, 0.69f, 0.56f, 0.88f, 0.575f, 0.97f, 0.63f));
        // Bumper reflectors.
        canvas.SetShadow(SizeF.Zero, W * 0.03f, red);
        canvas.FillColor = red.WithAlpha(0.8f);
        canvas.FillRoundedRectangle(R(0.05f, 0.77f, 0.08f, 0.025f), 1);
        canvas.FillRoundedRectangle(R(0.87f, 0.77f, 0.08f, 0.025f), 1);
        canvas.RestoreState();
    }

    void TopPill(ICanvas canvas, RectF r, DashboardState s)
    {
        var parts = new List<string> { s.Clock.ToString("HH:mm", CultureInfo.InvariantCulture) };
        if (s[MetricId.AmbientAirTemperature] is { } outside) parts.Add($"{F(outside, "0")}°C");
        if (s[MetricId.ControlModuleVoltage] is { } volts) parts.Add($"{F(volts, "0.0")} V");
        var (status, color) = s.Link switch
        {
            LinkState.Live => ("LIVE", Theme.Ok),
            LinkState.Demo => ("DEMO", Theme.Warning),
            LinkState.Connecting => ("CONNECTING", Cyan),
            LinkState.Lost => ("SIGNAL LOST", Theme.Danger),
            _ => ("OFFLINE", Theme.TextMuted)
        };
        var (mode, _) = Mode(s);
        var modeColor = Cyan;
        var showMode = mode != "—";
        var fs = r.Height * 0.46f;
        var text = string.Join("   ", parts);
        var statusW = canvas.GetStringSize(status, Theme.LabelFont, fs).Width;
        var textW = canvas.GetStringSize(text, Theme.LabelFont, fs).Width;
        var modeW = showMode ? canvas.GetStringSize(mode, Theme.LabelFont, fs).Width + r.Height * 0.8f : 0;
        var total = textW + r.Height * 0.9f + statusW + (showMode ? r.Height * 0.5f + modeW : 0);
        // The pill hugs its content instead of a fixed width.
        var pill = new RectF(r.Center.X - total / 2 - r.Height * 0.8f, r.Y, total + r.Height * 1.6f, r.Height);
        canvas.FillColor = Theme.Panel.WithAlpha(0.9f);
        canvas.FillRoundedRectangle(pill, pill.Height / 2);
        canvas.StrokeColor = Cyan.WithAlpha(0.35f);
        canvas.StrokeSize = 1;
        canvas.DrawRoundedRectangle(pill, pill.Height / 2);
        var x = r.Center.X - total / 2;
        if (showMode)
        {
            // Drive mode as a coloured tag at the start of the pill.
            var tag = new RectF(x, r.Y + r.Height * 0.16f, modeW, r.Height * 0.68f);
            canvas.FillColor = modeColor.WithAlpha(0.18f);
            canvas.FillRoundedRectangle(tag, tag.Height / 2);
            canvas.StrokeColor = modeColor.WithAlpha(0.8f);
            canvas.DrawRoundedRectangle(tag, tag.Height / 2);
            GaugePainter.Text(canvas, mode, tag, Theme.LabelFont, fs, modeColor);
            x += modeW + r.Height * 0.5f;
        }
        GaugePainter.Text(canvas, text, new RectF(x, r.Y, textW + 4, r.Height), Theme.LabelFont, fs, Theme.TextPrimary, HorizontalAlignment.Left);
        x += textW + r.Height * 0.45f;
        canvas.FillColor = color;
        canvas.FillCircle(x + r.Height * 0.1f, r.Center.Y, r.Height * 0.1f);
        GaugePainter.Text(canvas, status, new RectF(x + r.Height * 0.3f, r.Y, statusW + 4, r.Height), Theme.LabelFont, fs, color, HorizontalAlignment.Left);
        if (s.MilOn || s.TroubleCodeCount > 0)
            GaugePainter.Text(canvas, "CHECK ENGINE", new RectF(pill.Right + r.Height * 0.3f, r.Y, r.Width * 0.4f, r.Height), Theme.LabelFont, fs, Theme.Warning, HorizontalAlignment.Left);
    }

    void BottomBar(ICanvas canvas, RectF r, DashboardState s)
    {
        var h = r.Height;
        var fs = h * 0.4f;

        // Centre pill: odometer, trip, range — as wide as its text.
        var odo = s.OdometerKm is { } o ? $"{F(o, "#,0")} km" : "— km";
        var range = s[MetricId.EstimatedRange] is { } rg ? $"RANGE {F(rg, "0")} km" : null;
        var line = $"{odo}   ·   TRIP {F(s.Snapshot.Trip.DistanceKm, "0.0")} km" + (range is null ? "" : $"   ·   {range}");
        var ts = h * 0.39f;
        var textW = canvas.GetStringSize(line, Theme.LabelFont, ts).Width;
        var midW = Math.Min(textW + h * 1.2f, r.Width * 0.56f);
        var mid = new RectF(r.Center.X - midW / 2, r.Y, midW, h);
        canvas.FillColor = Theme.Panel.WithAlpha(0.9f);
        canvas.FillRoundedRectangle(mid, h / 2);
        canvas.StrokeColor = Cyan.WithAlpha(0.3f);
        canvas.StrokeSize = 1;
        canvas.DrawRoundedRectangle(mid, h / 2);
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, line, Theme.LabelFont, ts, mid.Width - h), mid, Theme.LabelFont, ts, Theme.TextPrimary);

        var gap = h * 0.5f;
        var side = (r.Width - midW) / 2 - gap;

        // Fuel, left.
        var fuel = s[MetricId.FuelLevel];
        var low = fuel is { } fl && fl <= s.Catalog.Profile.LowFuelWarnPercent;
        Bar(canvas, new RectF(r.X, r.Y, side, h), "E", "F", fuel / 100, low ? [Theme.Danger, Theme.Danger] : [CyanDim, Cyan], fs,
            fuel is { } f ? s.FuelEstimated ? $"≈{F(f, "0")}%" : $"{F(f / 100 * s.Catalog.Profile.FuelTankLitres, "0")} L" : "—");

        // Coolant, right.
        var coolant = s[MetricId.CoolantTemperature];
        var hot = s.Alert is not null || s.Catalog[MetricId.CoolantTemperature].Evaluate(coolant) is MetricLevel.Warning or MetricLevel.Danger;
        Bar(canvas, new RectF(r.Right - side, r.Y, side, h), "C", "H", coolant is { } c ? (c - 40) / 90 : null, hot ? [Theme.Danger, Theme.Danger] : [CyanDim, Cyan], fs,
            coolant is { } t ? $"{F(t, "0")}°C" : "—");
    }

    void Bar(ICanvas canvas, RectF r, string low, string high, double? fraction, Color[] colors, float fs, string value)
    {
        var lw = fs * 1.1f;
        var vw = canvas.GetStringSize(value, Theme.ValueFont, fs * 1.1f).Width + fs;
        GaugePainter.Text(canvas, low, new RectF(r.X, r.Y, lw, r.Height), Theme.LabelFont, fs, Theme.TextSecondary);
        var bar = new RectF(r.X + lw, r.Center.Y - r.Height * 0.15f, r.Width - lw * 2 - vw, r.Height * 0.3f);
        canvas.FillColor = Theme.Track;
        canvas.FillRoundedRectangle(bar, bar.Height / 2);
        if (fraction is { } f && f > 0)
        {
            var fill = new RectF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * (float)Math.Clamp(f, 0, 1)), bar.Height);
            canvas.SaveState();
            canvas.SetFillPaint(new LinearGradientPaint { StartColor = colors[0], EndColor = colors[^1], StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) }, fill);
            canvas.FillRoundedRectangle(fill, bar.Height / 2);
            canvas.RestoreState();
        }
        GaugePainter.Text(canvas, high, new RectF(bar.Right, r.Y, lw, r.Height), Theme.LabelFont, fs, Theme.TextSecondary);
        GaugePainter.Text(canvas, value, new RectF(bar.Right + lw, r.Y, vw, r.Height), Theme.ValueFont, fs * 1.1f, Theme.TextPrimary, HorizontalAlignment.Right);
    }

    /// <summary>The drive-mode tag: idle, eco (light load), cruise, or sport (high rpm / throttle).</summary>
    (string, Color) Mode(DashboardState s)
    {
        if (s.Link is not (LinkState.Live or LinkState.Demo))
            return ("—", Theme.TextMuted);
        var speed = s[MetricId.VehicleSpeed] ?? 0;
        var rpm = s[MetricId.EngineRpm] ?? 0;
        var throttle = s[MetricId.AcceleratorPedal] ?? s[MetricId.RelativeThrottle] ?? 0;
        if (speed < 2)
            return ("IDLE", Theme.TextSecondary);
        if (rpm >= 3500 || throttle >= 60)
            return ("SPORT", Orange);
        if (s[MetricId.InstantEconomy] is { } kml && kml >= 18)
            return ("ECO", Green);
        return ("CRUISE", Cyan);
    }

    void Label(ICanvas canvas, string text, float x, float y, float size, Color color) =>
        GaugePainter.Text(canvas, text, new RectF(x - size * 2, y - size, size * 4, size * 2), Theme.LabelFont, size, color);

    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
}
