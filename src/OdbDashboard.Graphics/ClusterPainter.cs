using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// Drawing pieces for the "cluster" look: round dials with a gradient arc, a needle and a dark hub,
/// rounded cards, and E–F / C–H bars. Everything is plain arcs, lines and rounded rectangles, so it
/// renders identically on the phone, the Android Auto surface and the Skia preview renderer.
/// </summary>
public static class ClusterPainter
{
    const float StartAngle = 225f;
    const float Sweep = 270f;

    static PointF Polar(float cx, float cy, float r, float degrees)
    {
        var rad = degrees * MathF.PI / 180f;
        return new PointF(cx + r * MathF.Cos(rad), cy - r * MathF.Sin(rad));
    }

    static float AngleAt(double fraction) => StartAngle - Sweep * (float)Math.Clamp(fraction, 0, 1);

    static void Arc(ICanvas canvas, float cx, float cy, float r, double from, double to)
    {
        var a0 = AngleAt(from);
        var a1 = AngleAt(to);
        if (Math.Abs(a0 - a1) < 0.05f)
            return;
        canvas.DrawArc(cx - r, cy - r, r * 2, r * 2, a0, a1, true, false);
    }

    /// <summary>Colour along the dial: cyan → blue → violet, turning amber then red into the warning zones.</summary>
    public static Color ArcColor(DashboardTheme theme, double t, bool warn, bool danger)
    {
        if (danger) return theme.Danger;
        if (warn) return theme.Warning;
        return t < 0.5
            ? DashboardTheme.Lerp(theme.AccentStart, theme.ClusterMid, t * 2)
            : DashboardTheme.Lerp(theme.ClusterMid, theme.ClusterEnd, (t - 0.5) * 2);
    }

    public record DialStyle(double MajorStep, double LabelDivisor, string Title, string? Caption, string? SubText, Color? SubColor = null,
        MiniGauge? Mini = null)
    {
        /// <summary>Set by <see cref="Animated"/>: where the needle / arc is drawn (the number still shows the reading).</summary>
        public bool HasNeedleValue { get; init; }
        public double? NeedleValue { get; init; }

        /// <summary>This style with the needle eased by <paramref name="animator"/> (unchanged when null).</summary>
        public DialStyle Animated(NeedleAnimator? animator, MetricId id, MetricDefinition def, double? value) =>
            animator is null ? this : this with { HasNeedleValue = true, NeedleValue = animator.Value(id, value, def.Maximum - def.Minimum) };
    }

    /// <summary>
    /// A small second gauge in the dial's open bottom: a short arc (e.g. E → F, C → H) with its value
    /// above it. For slow values (fuel, coolant) so they need no box of their own.
    /// </summary>
    public record MiniGauge(double? Fraction, string Low, string High, string Text, bool Alert = false);

    /// <summary>The big number: the digital font in fixed-width cells when the style has one.</summary>
    public static void ValueText(ICanvas canvas, string text, RectF rect, DashboardTheme theme, float size, Color color, bool light = false)
    {
        if (theme.DigitFont is { } digits)
        {
            // Per-em sizes differ: Rajdhani is smaller than Inter, the seven-segment LCD face is taller,
            // Playfair (Vintage) about the same.
            var scale = theme.Style switch
            {
                DashboardStyle.Retro => 0.86f,
                DashboardStyle.Vintage => 1.0f,
                _ => 1.18f
            };
            GaugePainter.Digits(canvas, text, rect, digits, size * scale, color);
        }
        else
            GaugePainter.Text(canvas, text, rect, light ? theme.ValueLightFont : theme.ValueFont, size, color);
    }

    /// <summary>Draws <see cref="MiniGauge"/> centred under (cx, cy), in the gap the main arc leaves.</summary>
    static void Mini(ICanvas canvas, float cx, float cy, float outer, float radius, MiniGauge mini, DashboardTheme theme)
    {
        const float from = 246f, to = 294f;   // around the bottom (270°)
        var w = outer * 0.05f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeSize = w;
        canvas.StrokeColor = theme.Track;
        canvas.DrawArc(cx - radius, cy - radius, radius * 2, radius * 2, to, from, true, false);
        var color = mini.Alert ? theme.Danger : theme.AccentStart;
        if (mini.Fraction is { } f && f > 0)
        {
            canvas.StrokeColor = color;
            var end = from + (to - from) * (float)Math.Clamp(f, 0.02, 1);
            canvas.DrawArc(cx - radius, cy - radius, radius * 2, radius * 2, end, from, true, false);
        }
        var ls = outer * 0.075f;
        var pl = Polar(cx, cy, radius, from - 8);
        var ph = Polar(cx, cy, radius, to + 8);
        GaugePainter.Text(canvas, mini.Low, new RectF(pl.X - ls, pl.Y - ls * 0.6f, ls * 2, ls * 1.2f), theme.LabelFont, ls, theme.TextMuted);
        GaugePainter.Text(canvas, mini.High, new RectF(ph.X - ls, ph.Y - ls * 0.6f, ls * 2, ls * 1.2f), theme.LabelFont, ls, theme.TextMuted);
        var ts = outer * 0.1f;
        GaugePainter.Text(canvas, mini.Text, new RectF(cx - outer * 0.3f, cy + radius - w - ts * 1.55f, outer * 0.6f, ts * 1.2f), theme.ValueFont, ts,
            mini.Alert ? theme.Danger : theme.TextPrimary);
    }

    public static void Dial(ICanvas canvas, RectF bounds, MetricDefinition def, double? value, DashboardTheme theme, DialStyle style)
    {
        if (theme.Face == GaugeFace.Digital)
        {
            DigitalDial(canvas, bounds, def, value, theme, style);
            return;
        }
        var size = Math.Min(bounds.Width, bounds.Height);
        var cx = bounds.Center.X;
        var cy = bounds.Center.Y + size * 0.02f;
        var outer = size / 2f;
        var r = outer * 0.84f;               // main arc radius
        var arcWidth = outer * 0.075f;
        var frac = (style.HasNeedleValue ? style.NeedleValue : value) is { } v ? def.Fraction(v) : -1;
        var level = def.Evaluate(value);

        canvas.SaveState();

        // Bezel: dark disc with a faint rim.
        canvas.FillColor = theme.DialFace;
        canvas.FillCircle(cx, cy, outer * 0.98f);
        canvas.StrokeColor = theme.PanelBorder;
        canvas.StrokeSize = 1.2f;
        canvas.DrawCircle(cx, cy, outer * 0.98f);

        // Track, then the zone tint so the redline is always visible.
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeSize = arcWidth;
        canvas.StrokeColor = theme.Track;
        Arc(canvas, cx, cy, r, 0, 1);
        if (def.DangerHigh is { } dh && dh < def.Maximum)
        {
            canvas.StrokeColor = theme.Danger.WithAlpha(0.35f);
            canvas.StrokeLineCap = LineCap.Butt;
            Arc(canvas, cx, cy, r, def.Fraction(dh), 1);
            canvas.StrokeLineCap = LineCap.Round;
        }

        // Track style: LED segments with gaps, each lit in its zone colour.
        if (frac > 0 && theme.SegmentedArcs)
        {
            const int leds = 36;
            canvas.StrokeLineCap = LineCap.Butt;
            canvas.StrokeSize = arcWidth * 1.15f;
            for (var i = 0; i < leds; i++)
            {
                var f0 = (double)i / leds;
                var f1 = (i + 0.72) / leds;
                var val = def.Minimum + (f0 + f1) / 2 * (def.Maximum - def.Minimum);
                var danger = val >= def.DangerHigh;
                var warn = !danger && val >= def.WarnHigh;
                var lit = f0 < frac;
                canvas.StrokeColor = lit ? ArcColor(theme, (f0 + f1) / 2, warn, danger) : theme.Track;
                Arc(canvas, cx, cy, r, f0, f1);
            }
        }
        // Value arc in short slices so it can carry a gradient (portable across canvas backends).
        else if (frac > 0)
        {
            const int slices = 24;
            var end = frac;
            canvas.StrokeLineCap = LineCap.Butt;
            for (var i = 0; i < slices; i++)
            {
                var f0 = end * i / slices;
                var f1 = end * (i + 1) / slices + 0.012;
                var val = def.Minimum + (f0 + f1) / 2 * (def.Maximum - def.Minimum);
                var danger = val >= def.DangerHigh;
                var warn = !danger && val >= def.WarnHigh;
                canvas.StrokeColor = ArcColor(theme, (f0 + f1) / 2, warn, danger);
                Arc(canvas, cx, cy, r, f0, Math.Min(f1, end));
            }
            // Soft glow at the head.
            var head = ArcColor(theme, end, level == MetricLevel.Warning, level == MetricLevel.Danger);
            if (theme.Glow > 0) canvas.SetShadow(SizeF.Zero, arcWidth * 1.6f * theme.Glow, head);
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeColor = head;
            Arc(canvas, cx, cy, r, Math.Max(0, end - 0.01), end);
            canvas.SetShadow(SizeF.Zero, 0, null);
        }

        // Inner thin ring and ticks.
        var ringR = r - arcWidth * 1.6f;
        canvas.StrokeLineCap = LineCap.Butt;
        canvas.StrokeColor = theme.Tick;
        canvas.StrokeSize = Math.Max(1, outer * 0.008f);
        Arc(canvas, cx, cy, ringR, 0, 1);

        if (style.MajorStep > 0)
        {
            var minor = style.MajorStep / 2;
            var count = (int)Math.Round((def.Maximum - def.Minimum) / minor);
            for (var i = 0; i <= count; i++)
            {
                var tickValue = def.Minimum + i * minor;
                var major = i % 2 == 0;
                var angle = AngleAt(def.Fraction(tickValue));
                var hot = def.DangerHigh is { } d && tickValue >= d;
                var len = major ? outer * 0.07f : outer * 0.035f;
                canvas.StrokeColor = hot ? theme.Danger : major ? theme.TickMajor : theme.Tick;
                canvas.StrokeSize = major ? outer * 0.014f : outer * 0.008f;
                canvas.DrawLine(Polar(cx, cy, ringR, angle), Polar(cx, cy, ringR - len, angle));
                if (major)
                {
                    var p = Polar(cx, cy, ringR - len - outer * 0.085f, angle);
                    var ls = outer * 0.09f;
                    GaugePainter.Text(canvas, (tickValue / style.LabelDivisor).ToString("0"),
                        new RectF(p.X - ls * 1.5f, p.Y - ls * 0.7f, ls * 3f, ls * 1.4f), theme.LabelFont, ls,
                        hot ? theme.Danger : theme.TextSecondary);
                }
            }
        }

        // Needle from the hub edge to the arc.
        var hubR = outer * 0.46f;
        if (frac >= 0)
        {
            var angle = AngleAt(frac);
            var color = level is MetricLevel.Warning or MetricLevel.Danger ? theme.ForLevel(level) : theme.Needle;
            if (theme.Glow > 0) canvas.SetShadow(SizeF.Zero, outer * 0.04f * theme.Glow, color.WithAlpha(0.8f));
            canvas.StrokeColor = color;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeSize = Math.Max(2f, outer * 0.022f);
            canvas.DrawLine(Polar(cx, cy, hubR * 0.98f, angle), Polar(cx, cy, r + arcWidth * 0.2f, angle));
            canvas.SetShadow(SizeF.Zero, 0, null);
        }

        // Hub with the readout.
        canvas.FillColor = theme.Background;
        canvas.FillCircle(cx, cy, hubR);
        canvas.StrokeColor = theme.PanelBorder;
        canvas.StrokeSize = 1.5f;
        canvas.DrawCircle(cx, cy, hubR);

        GaugePainter.Text(canvas, style.Title, new RectF(cx - hubR, cy - hubR * 0.74f, hubR * 2, hubR * 0.28f), theme.LabelFont, hubR * 0.16f, theme.TextMuted);
        var text = def.Format(value);
        ValueText(canvas, text, new RectF(cx - hubR * 0.96f, cy - hubR * 0.5f, hubR * 1.92f, hubR * 0.8f), theme,
            hubR * (text.Length > 3 ? 0.58f : 0.72f), level is MetricLevel.Warning or MetricLevel.Danger ? theme.ForLevel(level) : theme.TextPrimary,
            theme.LightDialNumbers);
        if (style.Caption is { } caption)
            GaugePainter.Text(canvas, caption, new RectF(cx - hubR, cy + hubR * 0.34f, hubR * 2, hubR * 0.24f), theme.LabelFont, hubR * 0.17f, theme.AccentStart);
        if (style.SubText is { } sub)
            GaugePainter.Text(canvas, sub, new RectF(cx - hubR * 0.9f, cy + hubR * 0.6f, hubR * 1.8f, hubR * 0.26f), theme.LabelFont, hubR * 0.2f, style.SubColor ?? theme.TextSecondary);
        if (style.Mini is { } mini)
            Mini(canvas, cx, cy, outer, r, mini, theme);

        canvas.RestoreState();
    }

    /// <summary>
    /// Digital face: a thick arc and one very large number — readable in daylight at a glance. Only the
    /// ends of the scale are labelled; the redline is a tinted band.
    /// </summary>
    static void DigitalDial(ICanvas canvas, RectF bounds, MetricDefinition def, double? value, DashboardTheme theme, DialStyle style)
    {
        var size = Math.Min(bounds.Width, bounds.Height);
        var cx = bounds.Center.X;
        var cy = bounds.Center.Y + size * 0.03f;
        var outer = size / 2f;
        var r = outer * 0.86f;
        var arcWidth = outer * 0.13f;
        var frac = (style.HasNeedleValue ? style.NeedleValue : value) is { } v ? def.Fraction(v) : -1;
        var level = def.Evaluate(value);

        canvas.SaveState();
        canvas.StrokeLineCap = LineCap.Butt;
        canvas.StrokeSize = arcWidth;
        canvas.StrokeColor = theme.Track;
        Arc(canvas, cx, cy, r, 0, 1);
        if (def.DangerHigh is { } dh && dh < def.Maximum)
        {
            canvas.StrokeColor = theme.Danger.WithAlpha(0.3f);
            Arc(canvas, cx, cy, r, def.Fraction(dh), 1);
        }

        if (frac > 0)
        {
            if (theme.SegmentedArcs)
            {
                const int leds = 30;
                for (var i = 0; i < leds && i / (double)leds < frac; i++)
                {
                    var f0 = (double)i / leds;
                    var f1 = (i + 0.75) / leds;
                    var val = def.Minimum + (f0 + f1) / 2 * (def.Maximum - def.Minimum);
                    canvas.StrokeColor = ArcColor(theme, (f0 + f1) / 2, !(val >= def.DangerHigh) && val >= def.WarnHigh, val >= def.DangerHigh);
                    Arc(canvas, cx, cy, r, f0, f1);
                }
            }
            else
            {
                const int slices = 24;
                for (var i = 0; i < slices; i++)
                {
                    var f0 = frac * i / slices;
                    var f1 = Math.Min(frac, frac * (i + 1) / slices + 0.02);
                    var val = def.Minimum + (f0 + f1) / 2 * (def.Maximum - def.Minimum);
                    canvas.StrokeColor = ArcColor(theme, (f0 + f1) / 2, !(val >= def.DangerHigh) && val >= def.WarnHigh, val >= def.DangerHigh);
                    Arc(canvas, cx, cy, r, f0, f1);
                }
                var head = ArcColor(theme, frac, level == MetricLevel.Warning, level == MetricLevel.Danger);
                if (theme.Glow > 0) canvas.SetShadow(SizeF.Zero, arcWidth * theme.Glow, head);
                canvas.StrokeColor = head;
                Arc(canvas, cx, cy, r, Math.Max(0, frac - 0.008), frac);
                canvas.SetShadow(SizeF.Zero, 0, null);
            }
        }

        // Scale ends only.
        var ls = outer * 0.12f;
        var p0 = Polar(cx, cy, r, AngleAt(0));
        var p1 = Polar(cx, cy, r, AngleAt(1));
        GaugePainter.Text(canvas, (def.Minimum / style.LabelDivisor).ToString("0"), new RectF(p0.X - ls * 1.5f, p0.Y + arcWidth * 0.6f, ls * 3, ls * 1.4f), theme.LabelFont, ls, theme.TextMuted);
        GaugePainter.Text(canvas, (def.Maximum / style.LabelDivisor).ToString("0"), new RectF(p1.X - ls * 1.5f, p1.Y + arcWidth * 0.6f, ls * 3, ls * 1.4f), theme.LabelFont, ls, theme.TextMuted);

        var color = level is MetricLevel.Warning or MetricLevel.Danger ? theme.ForLevel(level) : theme.TextPrimary;
        var text = def.Format(value);
        var inner = r - arcWidth;
        GaugePainter.Text(canvas, style.Title, new RectF(cx - inner, cy - inner * 0.62f, inner * 2, inner * 0.22f), theme.LabelFont, inner * 0.13f, theme.TextMuted);
        ValueText(canvas, text, new RectF(cx - inner * 0.95f, cy - inner * 0.42f, inner * 1.9f, inner * 0.8f), theme,
            inner * (text.Length > 3 ? 0.56f : 0.7f), color);
        // The digital number is the real value, so a "× 1000" scale caption would be wrong here.
        var caption = style.Caption is { } c && !c.StartsWith('×') ? c : style.LabelDivisor > 1 ? null : style.Caption ?? def.Unit;
        if (caption is not null && !caption.Equals(style.Title, StringComparison.OrdinalIgnoreCase))
            GaugePainter.Text(canvas, caption, new RectF(cx - inner, cy + inner * 0.36f, inner * 2, inner * 0.2f), theme.LabelFont, inner * 0.13f, theme.AccentStart);
        if (style.SubText is { } sub)
            GaugePainter.Text(canvas, sub, new RectF(cx - inner * 0.9f, cy + inner * 0.55f, inner * 1.8f, inner * 0.2f), theme.LabelFont, inner * 0.15f, style.SubColor ?? theme.TextSecondary);
        if (style.Mini is { } mini)
            Mini(canvas, cx, cy, outer, r - arcWidth * 0.45f, mini, theme);
        canvas.RestoreState();
    }

    /// <summary>
    /// A warning the driver must not miss: solid red band, warning triangle, title and one line of
    /// detail. The red pulses once a second (<paramref name="now"/>) so it catches the eye.
    /// </summary>
    public static void AlertBanner(ICanvas canvas, RectF r, DashboardAlert alert, DashboardTheme theme, DateTimeOffset now)
    {
        var pulse = 0.78f + 0.22f * (float)Math.Abs(Math.Cos(now.TimeOfDay.TotalSeconds * Math.PI));
        var radius = Math.Min(r.Height * 0.3f, 18);
        canvas.FillColor = theme.Danger.WithAlpha(pulse);
        canvas.FillRoundedRectangle(r, radius);

        var h = r.Height;
        var tri = Math.Min(h * 0.62f, r.Width * 0.12f);
        var tx = r.X + h * 0.28f;
        var ty = r.Center.Y;
        var path = new PathF();
        path.MoveTo(tx + tri / 2, ty - tri * 0.46f);
        path.LineTo(tx + tri, ty + tri * 0.42f);
        path.LineTo(tx, ty + tri * 0.42f);
        path.Close();
        canvas.FillColor = Colors.White;
        canvas.FillPath(path);
        GaugePainter.Text(canvas, "!", new RectF(tx, ty - tri * 0.3f, tri, tri * 0.72f), theme.ValueFont, tri * 0.58f, theme.Danger);

        var x = tx + tri + h * 0.25f;
        var w = r.Right - x - h * 0.25f;
        if (w <= 0)
            return;
        var wide = r.Width / r.Height > 7;
        if (wide)
        {
            var ts = h * 0.42f;
            var title = Ellipsize(canvas, alert.Title, theme.ValueFont, ts, w);
            var tw = canvas.GetStringSize(title, theme.ValueFont, ts).Width;
            GaugePainter.Text(canvas, title, new RectF(x, r.Y, tw + 4, h), theme.ValueFont, ts, Colors.White, HorizontalAlignment.Left);
            var dx = x + tw + h * 0.4f;
            if (r.Right - dx > h * 2)
                GaugePainter.Text(canvas, Ellipsize(canvas, alert.Detail, theme.BodyFont, h * 0.26f, r.Right - dx - h * 0.3f),
                    new RectF(dx, r.Y, r.Right - dx - h * 0.3f, h), theme.BodyFont, h * 0.26f, Colors.White.WithAlpha(0.92f), HorizontalAlignment.Left);
        }
        else
        {
            var ts = h * 0.3f;
            GaugePainter.Text(canvas, Ellipsize(canvas, alert.Title, theme.ValueFont, ts, w), new RectF(x, r.Y + h * 0.1f, w, h * 0.45f),
                theme.ValueFont, ts, Colors.White, HorizontalAlignment.Left);
            GaugePainter.Text(canvas, Ellipsize(canvas, alert.Detail, theme.BodyFont, h * 0.17f, w), new RectF(x, r.Y + h * 0.52f, w, h * 0.38f),
                theme.BodyFont, h * 0.17f, Colors.White.WithAlpha(0.92f), HorizontalAlignment.Left);
        }
    }

    public static void Card(ICanvas canvas, RectF r, DashboardTheme theme, float? radius = null)
    {
        var rad = radius ?? Math.Min(r.Height, r.Width) * 0.16f;
        canvas.FillColor = theme.Panel;
        canvas.FillRoundedRectangle(r, rad);
        canvas.StrokeColor = theme.PanelBorder;
        canvas.StrokeSize = 1.2f;
        canvas.DrawRoundedRectangle(r, rad);
    }

    /// <summary>A thin horizontal bar, filled to <paramref name="fraction"/> with a two-colour gradient.</summary>
    public static void Bar(ICanvas canvas, RectF r, double? fraction, Color from, Color to, DashboardTheme theme)
    {
        canvas.FillColor = theme.Track;
        canvas.FillRoundedRectangle(r, r.Height / 2);
        if (fraction is not { } f || f <= 0)
            return;
        var width = Math.Max(r.Height, r.Width * (float)Math.Clamp(f, 0, 1));
        var filled = new RectF(r.X, r.Y, width, r.Height);
        // One gradient paint (no slices, so no seams). Save/Restore keeps the paint from leaking into
        // later fills on Android.
        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, from), new PaintGradientStop(1, to)], new Point(0, 0.5), new Point(1, 0.5)), filled);
        canvas.FillRoundedRectangle(filled, r.Height / 2);
        canvas.RestoreState();
    }

    static PathF RoundedRect(RectF r, float radius)
    {
        var p = new PathF();
        p.AppendRoundedRectangle(r, radius);
        return p;
    }

    /// <summary>⏮ / ⏯ / ⏭ drawn as shapes (no font glyphs: not every phone font has them).</summary>
    public static void MediaGlyph(ICanvas canvas, RectF r, DashboardAction action, bool playing, DashboardTheme theme)
    {
        var c = r.Center;
        var u = Math.Min(r.Width, r.Height) * 0.16f;
        canvas.FillColor = theme.TextPrimary;
        PathF Triangle(float x, float dir)   // dir 1 = pointing right
        {
            var p = new PathF();
            p.MoveTo(x - u * dir, c.Y - u * 1.1f);
            p.LineTo(x + u * dir, c.Y);
            p.LineTo(x - u * dir, c.Y + u * 1.1f);
            p.Close();
            return p;
        }
        switch (action)
        {
            case DashboardAction.MediaPlayPause when playing:
                canvas.FillRectangle(c.X - u * 1.0f, c.Y - u * 1.1f, u * 0.7f, u * 2.2f);
                canvas.FillRectangle(c.X + u * 0.3f, c.Y - u * 1.1f, u * 0.7f, u * 2.2f);
                break;
            case DashboardAction.MediaPlayPause:
                canvas.FillPath(Triangle(c.X + u * 0.2f, 1));
                break;
            case DashboardAction.MediaNext:
                canvas.FillPath(Triangle(c.X - u * 0.3f, 1));
                canvas.FillRectangle(c.X + u * 0.75f, c.Y - u * 1.1f, u * 0.4f, u * 2.2f);
                break;
            case DashboardAction.MediaPrevious:
                canvas.FillPath(Triangle(c.X + u * 0.3f, -1));
                canvas.FillRectangle(c.X - u * 1.15f, c.Y - u * 1.1f, u * 0.4f, u * 2.2f);
                break;
        }
    }

    static readonly Dictionary<(string, string?, int, int), string> ellipsized = [];

    /// <summary>Trims text to fit, with "…". Cached: titles do not change between frames, and measuring
    /// a long title one character at a time every frame is costly.</summary>
    public static string Ellipsize(ICanvas canvas, string text, Font font, float size, float maxW)
    {
        var key = (text, font.Name, (int)(size * 10), (int)maxW);
        lock (ellipsized)
            if (ellipsized.TryGetValue(key, out var hit))
                return hit;
        var result = EllipsizeUncached(canvas, text, font, size, maxW);
        lock (ellipsized)
        {
            if (ellipsized.Count > 256)
                ellipsized.Clear();
            ellipsized[key] = result;
        }
        return result;
    }

    static string EllipsizeUncached(ICanvas canvas, string text, Font font, float size, float maxW)
    {
        if (canvas.GetStringSize(text, font, size).Width <= maxW)
            return text;
        for (var n = text.Length - 1; n > 1; n--)
        {
            var t = text[..n].TrimEnd() + "…";
            if (canvas.GetStringSize(t, font, size).Width <= maxW)
                return t;
        }
        return "…";
    }

    /// <summary>A turn arrow (straight, left, right, U-turn, roundabout, arrive) drawn as strokes.</summary>
    public static void TurnGlyph(ICanvas canvas, RectF r, TurnArrow arrow, Color color)
    {
        var size = Math.Min(r.Width, r.Height);
        var u = size / 10f;
        var cx = r.Center.X;
        var bottom = r.Center.Y + u * 4f;
        var mid = r.Center.Y + u * 0.5f;
        canvas.SaveState();
        canvas.StrokeColor = color;
        canvas.FillColor = color;
        canvas.StrokeSize = u * 1.3f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;

        void Head(PointF tip, float angle)   // angle: direction of travel, radians (0 = up)
        {
            var len = u * 2.4f;
            var half = u * 1.7f;
            var dx = MathF.Sin(angle);
            var dy = -MathF.Cos(angle);
            var bx = tip.X - dx * len;
            var by = tip.Y - dy * len;
            var p = new PathF();
            p.MoveTo(tip.X + dx * u * 0.4f, tip.Y + dy * u * 0.4f);
            p.LineTo(bx - dy * half, by + dx * half);
            p.LineTo(bx + dy * half, by - dx * half);
            p.Close();
            canvas.FillPath(p);
        }

        void Bend(float degrees)
        {
            var a = degrees * MathF.PI / 180f;
            var reach = u * 3.6f;
            var end = new PointF(cx + MathF.Sin(a) * reach, mid - MathF.Cos(a) * reach);
            var path = new PathF();
            path.MoveTo(cx, bottom);
            path.LineTo(cx, mid);
            path.LineTo(end.X, end.Y);
            canvas.DrawPath(path);
            Head(end, a);
        }

        switch (arrow)
        {
            case TurnArrow.SlightLeft: Bend(-45); break;
            case TurnArrow.Left: Bend(-90); break;
            case TurnArrow.SharpLeft: Bend(-135); break;
            case TurnArrow.SlightRight: Bend(45); break;
            case TurnArrow.Right: Bend(90); break;
            case TurnArrow.SharpRight: Bend(135); break;
            case TurnArrow.UTurn:
            {
                var right = cx + u * 1.8f;
                var left = cx - u * 1.8f;
                var top = r.Center.Y - u * 2.2f;
                var p = new PathF();
                p.MoveTo(right, bottom);
                p.LineTo(right, top + u * 1.8f);
                p.QuadTo(right, top - u * 0.2f, cx, top - u * 0.2f);
                p.QuadTo(left, top - u * 0.2f, left, top + u * 1.8f);
                p.LineTo(left, mid + u * 1.2f);
                canvas.DrawPath(p);
                Head(new PointF(left, mid + u * 2.6f), MathF.PI);
                break;
            }
            case TurnArrow.Roundabout:
            {
                var ry = r.Center.Y - u * 1.2f;
                canvas.DrawCircle(cx, ry, u * 1.8f);
                canvas.DrawLine(cx, bottom, cx, ry + u * 1.8f);
                var a = 45f * MathF.PI / 180f;
                var start = new PointF(cx + MathF.Sin(a) * u * 1.8f, ry - MathF.Cos(a) * u * 1.8f);
                var end = new PointF(start.X + MathF.Sin(a) * u * 2f, start.Y - MathF.Cos(a) * u * 2f);
                canvas.DrawLine(start, end);
                Head(end, a);
                break;
            }
            case TurnArrow.Arrive:
                canvas.FillCircle(cx, r.Center.Y - u * 1.2f, u * 2.2f);
                canvas.DrawLine(cx, r.Center.Y + u * 0.8f, cx, bottom);
                break;
            default:
                canvas.DrawLine(cx, bottom, cx, r.Center.Y - u * 2.2f);
                Head(new PointF(cx, r.Center.Y - u * 3.4f), 0);
                break;
        }
        canvas.RestoreState();
    }

    /// <summary>A small music note, drawn.</summary>
    public static void Note(ICanvas canvas, float x, float centerY, float u, Color color)
    {
        canvas.FillColor = color;
        canvas.FillEllipse(x - u * 1.3f, centerY + u * 0.6f, u * 1.6f, u * 1.2f);
        canvas.FillRectangle(x + u * 0.05f, centerY - u * 2.2f, u * 0.38f, u * 3.4f);
        canvas.FillRectangle(x + u * 0.05f, centerY - u * 2.2f, u * 1.3f, u * 0.38f);
    }
}
