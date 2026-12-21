using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

public sealed record RadialGaugeStyle
{
    public double MajorStep { get; init; }
    public double MinorStep { get; init; }

    /// <summary>Tick labels are value ÷ this (e.g. 1000 for a tachometer reading "0 1 2 … 8").</summary>
    public double LabelDivisor { get; init; } = 1;

    /// <summary>Small caption under the value, e.g. "× 1000 rpm".</summary>
    public string? Caption { get; init; }

    /// <summary>Overrides the formatted centre value (e.g. show speed while the arc shows something else).</summary>
    public string? ValueText { get; init; }

    public string? SubText { get; init; }

    /// <summary>Clean look: no title above the value, a larger value, and no minor-tick clutter.</summary>
    public bool Minimal { get; init; }
}

/// <summary>Stateless drawing primitives shared by every dashboard layout.</summary>
public static class GaugePainter
{
    const float StartAngle = 225f;
    const float Sweep = 270f;

    // ── Geometry ────────────────────────────────────────────────────────────

    static PointF Polar(float cx, float cy, float r, float degrees)
    {
        var rad = degrees * MathF.PI / 180f;
        return new PointF(cx + r * MathF.Cos(rad), cy - r * MathF.Sin(rad));
    }

    static float AngleAt(double fraction) => StartAngle - Sweep * (float)Math.Clamp(fraction, 0, 1);

    static void Arc(ICanvas canvas, float cx, float cy, float r, double fromFraction, double toFraction)
    {
        var a0 = AngleAt(fromFraction);
        var a1 = AngleAt(toFraction);
        if (Math.Abs(a0 - a1) < 0.05f)
            return;
        canvas.DrawArc(cx - r, cy - r, r * 2, r * 2, a0, a1, true, false);
    }

    // ── Panels ──────────────────────────────────────────────────────────────

    public static void Panel(ICanvas canvas, RectF rect, DashboardTheme theme, Color? accent = null)
    {
        var radius = Math.Min(rect.Height, rect.Width) * 0.12f;
        canvas.FillColor = theme.Panel;
        canvas.FillRoundedRectangle(rect, radius);
        canvas.StrokeColor = accent?.WithAlpha(0.55f) ?? theme.PanelBorder;
        canvas.StrokeSize = 1.2f;
        canvas.DrawRoundedRectangle(rect, radius);
    }

    public static void Background(ICanvas canvas, RectF rect, DashboardTheme theme)
    {
        canvas.ClipRectangle(rect);
        canvas.FillColor = theme.Background;
        canvas.FillRectangle(rect);

        // Soft glows behind where the big gauges sit: stacked translucent discs (portable across
        // every ICanvas backend, unlike radial gradient paints).
        var landscape = rect.Width > rect.Height;
        var r = (landscape ? rect.Height : rect.Width) * 0.55f;
        PointF[] centres = landscape
            ? [new(rect.Left + rect.Width * 0.17f, rect.Center.Y), new(rect.Right - rect.Width * 0.17f, rect.Center.Y)]
            : [new(rect.Center.X, rect.Top + rect.Width * 0.3f)];
        const int steps = 24;
        foreach (var c in centres)
        {
            for (var i = 0; i < steps; i++)
            {
                var t = 1f - i / (float)steps;
                canvas.FillColor = theme.BackgroundGlow.WithAlpha(0.07f);
                canvas.FillCircle(c, r * t);
            }
        }
    }

    // ── Text ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Single-line text. The box is grown to the font's line height when it is shorter, because the
    /// Skia layout silently drops a line that does not fit — big readouts would vanish otherwise.
    /// </summary>
    public static void Text(ICanvas canvas, string text, RectF rect, Font font, float size, Color color,
        HorizontalAlignment h = HorizontalAlignment.Center, VerticalAlignment v = VerticalAlignment.Center)
    {
        // Shrink to fit the width (with a little margin: Android can render a few percent wider
        // than it measures).
        var width = MeasureWidth(canvas, text, font, size);
        if (width > rect.Width * 0.92f && width > 0)
            size *= rect.Width * 0.92f / width;

        // Draw into a very wide box anchored on the alignment edge. Android lays text out in a box
        // whose width it derives from its own measurement; a tight box (or the point overload,
        // which measures slightly short on some fonts) wrapped labels — "84°" over "C", chart
        // titles broken mid-word. 10 000 units of room can never wrap.
        canvas.Font = font;
        canvas.FontSize = size;
        canvas.FontColor = color;
        const float Room = 10000f;
        var align = h == HorizontalAlignment.Justified ? HorizontalAlignment.Left : h;
        var left = align switch
        {
            HorizontalAlignment.Left => rect.X,
            HorizontalAlignment.Right => rect.Right - Room,
            _ => rect.Center.X - Room / 2
        };
        var centreY = v switch
        {
            VerticalAlignment.Top => rect.Y + size * 0.56f,
            VerticalAlignment.Bottom => rect.Bottom - size * 0.58f,
            _ => rect.Center.Y
        };
        var lineH = size * 1.6f;
        canvas.DrawString(text, left, centreY - lineH / 2, Room, lineH, align, VerticalAlignment.Center);
    }

    /// <summary>
    /// A number with every digit in a cell of the same width (the widest digit), so "1173" and "1237"
    /// take the same space and the reading does not jitter sideways as it changes. Other characters
    /// (".", "%", "°", "≈") keep their own width.
    /// </summary>
    public static void Digits(ICanvas canvas, string text, RectF rect, Font font, float size, Color color)
    {
        float Cell(float s)
        {
            var w = 0f;
            for (var d = '0'; d <= '9'; d++)
                w = Math.Max(w, MeasureWidth(canvas, d.ToString(), font, s));
            return w;
        }
        float Total(float s, float cell)
        {
            var t = 0f;
            foreach (var ch in text)
                t += char.IsAsciiDigit(ch) ? cell : MeasureWidth(canvas, ch.ToString(), font, s);
            return t;
        }
        var cellW = Cell(size);
        var total = Total(size, cellW);
        if (total > rect.Width * 0.92f && total > 0)
        {
            var k = rect.Width * 0.92f / total;
            size *= k;
            cellW *= k;
            total *= k;
        }
        canvas.Font = font;
        canvas.FontSize = size;
        canvas.FontColor = color;
        var baseline = rect.Center.Y + size * 0.36f;
        var x = rect.Center.X - total / 2;
        foreach (var ch in text)
        {
            var s = ch.ToString();
            var w = char.IsAsciiDigit(ch) ? cellW : MeasureWidth(canvas, s, font, size);
            canvas.DrawString(s, x + w / 2, baseline, HorizontalAlignment.Center);
            x += w;
        }
    }

    static readonly Dictionary<(string, string?, int, int), float> widths = [];

    /// <summary>Text width, cached: labels and units repeat every frame, and measuring is not free on Android.</summary>
    static float MeasureWidth(ICanvas canvas, string text, Font font, float size)
    {
        var key = (text, font.Name, font.Weight, (int)(size * 4));
        lock (widths)
            if (widths.TryGetValue(key, out var w))
                return w;
        var measured = canvas.GetStringSize(text, font, size).Width;
        lock (widths)
        {
            if (widths.Count > 2048)
                widths.Clear();
            widths[key] = measured;
        }
        return measured;
    }

    // ── Radial gauge ────────────────────────────────────────────────────────

    public static void RadialGauge(ICanvas canvas, RectF bounds, MetricDefinition def, double? value, DashboardTheme theme, RadialGaugeStyle style)
    {
        var size = Math.Min(bounds.Width, bounds.Height);
        var cx = bounds.Center.X;
        var cy = bounds.Center.Y + size * 0.03f;
        var r = size / 2f * 0.9f;
        var segmentWidth = r * 0.12f;
        var level = def.Evaluate(value);

        canvas.SaveState();

        // ── Segmented outer arc ──────────────────────────────────────────────
        // Two segments per minor tick so segment edges line up with the scale; ~48 when no ticks.
        var segments = style.MinorStep > 0
            ? Math.Clamp((int)Math.Round((def.Maximum - def.Minimum) / style.MinorStep) * 2, 16, 72)
            : 48;
        var gapDegrees = Math.Clamp(270f / segments * 0.28f, 0.8f, 2.4f);
        var frac = value is { } v0 ? def.Fraction(v0) : -1;

        double Zone(double fraction, out bool warn, out bool danger)
        {
            var val = def.Minimum + fraction * (def.Maximum - def.Minimum);
            danger = val >= def.DangerHigh || val <= def.DangerLow;
            warn = !danger && (val >= def.WarnHigh || val <= def.WarnLow);
            return fraction;
        }

        canvas.StrokeLineCap = LineCap.Butt;
        canvas.StrokeSize = segmentWidth;
        var segFrac = 1.0 / segments;
        var gapFrac = gapDegrees / 270.0;
        for (var i = 0; i < segments; i++)
        {
            var f0 = i * segFrac + gapFrac / 2;
            var f1 = (i + 1) * segFrac - gapFrac / 2;
            var mid = (f0 + f1) / 2;
            Zone(mid, out var warn, out var danger);

            // Unlit: dim track, with the warning / redline zones faintly tinted so they are always visible.
            canvas.SetShadow(SizeF.Zero, 0, null);
            canvas.StrokeColor = danger ? theme.Danger.WithAlpha(0.28f) : warn ? theme.Warning.WithAlpha(0.22f) : theme.Track;
            Arc(canvas, cx, cy, r, f0, f1);

            if (frac <= f0)
                continue;

            // Lit (fully, or partially for the segment the value falls in).
            var litTo = Math.Min(f1, frac);
            var color = danger ? theme.Danger : warn ? theme.Warning : theme.Accent(mid / Math.Max(frac, 0.08));
            var isHead = frac < f1 + segFrac;   // the leading segment glows hardest
            canvas.SetShadow(SizeF.Zero, r * (isHead ? 0.16f : 0.07f), color.WithAlpha(isHead ? 0.9f : 0.5f));
            canvas.StrokeColor = color;
            Arc(canvas, cx, cy, r, f0, litTo);
        }
        canvas.SetShadow(SizeF.Zero, 0, null);

        // ── Inner scale ring, ticks and labels ───────────────────────────────
        var ringR = r - segmentWidth * 0.95f;
        canvas.StrokeColor = theme.Tick;
        canvas.StrokeSize = Math.Max(1, r * 0.008f);
        Arc(canvas, cx, cy, ringR, 0, 1);

        // Inner progress hairline: a thin bright line along the ring up to the value.
        if (frac > 0)
        {
            canvas.StrokeColor = theme.ForLevel(level == MetricLevel.Unknown ? MetricLevel.Normal : level).WithAlpha(0.85f);
            canvas.StrokeSize = Math.Max(1.5f, r * 0.014f);
            Arc(canvas, cx, cy, ringR, 0, frac);
        }

        if (style.MinorStep > 0)
        {
            var count = (int)Math.Round((def.Maximum - def.Minimum) / style.MinorStep);
            for (var i = 0; i <= count; i++)
            {
                var v = def.Minimum + i * style.MinorStep;
                var isMajor = style.MajorStep > 0 && Math.Abs(Math.IEEERemainder(v - def.Minimum, style.MajorStep)) < style.MinorStep * 0.01;
                if (style.Minimal && !isMajor)
                    continue;
                var angle = AngleAt(def.Fraction(v));
                var length = isMajor ? r * 0.07f : r * 0.035f;
                var passed = frac >= def.Fraction(v);
                canvas.StrokeColor = isMajor ? (passed ? theme.TextPrimary : theme.TickMajor) : theme.Tick;
                canvas.StrokeSize = isMajor ? r * 0.016f : r * 0.008f;
                canvas.DrawLine(Polar(cx, cy, ringR, angle), Polar(cx, cy, ringR - length, angle));

                if (isMajor)
                {
                    var labelPos = Polar(cx, cy, ringR - length - r * 0.1f, angle);
                    var labelSize = r * 0.1f;
                    var hot = def.DangerHigh is { } d && v >= d;
                    Text(canvas, (v / style.LabelDivisor).ToString("0"),
                        new RectF(labelPos.X - labelSize * 1.4f, labelPos.Y - labelSize * 0.7f, labelSize * 2.8f, labelSize * 1.4f),
                        theme.LabelFont, labelSize, hot ? theme.Danger : passed ? theme.TextPrimary : theme.TextSecondary);
                }
            }
        }

        // ── Pointer: a short bright bar across the segment ring at the value ──
        if (frac >= 0)
        {
            var angle = AngleAt(frac);
            var glow = theme.ForLevel(level == MetricLevel.Unknown ? MetricLevel.Normal : level);
            canvas.SetShadow(SizeF.Zero, r * 0.1f, glow);
            canvas.StrokeColor = Colors.White;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeSize = Math.Max(2.5f, r * 0.028f);
            canvas.DrawLine(Polar(cx, cy, r + segmentWidth * 0.62f, angle), Polar(cx, cy, r - segmentWidth * 0.62f, angle));
            canvas.SetShadow(SizeF.Zero, 0, null);
        }

        // Centre readout
        var valueText = style.ValueText ?? def.Format(value);
        var valueSize = r * (valueText.Length > 4 ? 0.36f : 0.46f) * (style.Minimal ? 1.22f : 1f);
        if (!style.Minimal)
            Text(canvas, def.ShortLabel, new RectF(cx - r, cy - r * 0.52f, r * 2, r * 0.16f), theme.LabelFont, r * 0.1f, theme.TextMuted);
        var valueTop = style.Minimal ? cy - r * 0.42f : cy - r * 0.36f;
        Text(canvas, valueText, new RectF(cx - r, valueTop, r * 2, r * 0.56f * (style.Minimal ? 1.2f : 1f)), style.Minimal ? theme.ValueLightFont : theme.ValueFont, valueSize,
            level is MetricLevel.Warning or MetricLevel.Danger ? theme.ForLevel(level) : theme.TextPrimary);
        Text(canvas, style.Caption ?? def.Unit, new RectF(cx - r, cy + r * (style.Minimal ? 0.26f : 0.2f), r * 2, r * 0.16f), theme.BodyFont, r * 0.11f, theme.TextSecondary);
        if (style.SubText is { } sub)
            Text(canvas, sub, new RectF(cx - r, cy + r * 0.52f, r * 2, r * 0.2f), theme.ValueFont, r * 0.15f, theme.TextPrimary);

        canvas.RestoreState();
    }

    // ── Tiles ───────────────────────────────────────────────────────────────

    /// <summary>A compact tile: label, value + unit, and either a sparkline or a range bar.</summary>
    public static void MetricTile(ICanvas canvas, RectF rect, MetricDefinition def, double? value, DashboardTheme theme,
        IReadOnlyList<double>? history = null, string? valueOverride = null, string? footnote = null)
    {
        var level = def.Evaluate(value);
        var accent = level is MetricLevel.Warning or MetricLevel.Danger ? theme.ForLevel(level) : (Color?)null;
        Panel(canvas, rect, theme, accent);

        var pad = Math.Min(rect.Width, rect.Height) * 0.11f;
        var inner = rect.Inflate(-pad, -pad);
        var labelH = inner.Height * 0.2f;

        // Status pip
        canvas.FillColor = theme.ForLevel(level);
        canvas.FillCircle(inner.Right - labelH * 0.3f, inner.Top + labelH * 0.5f, labelH * 0.2f);

        Text(canvas, def.ShortLabel, new RectF(inner.X, inner.Y, inner.Width - labelH, labelH), theme.LabelFont, labelH * 0.78f, theme.TextSecondary, HorizontalAlignment.Left);

        var valueText = valueOverride ?? def.Format(value);
        var valueRect = new RectF(inner.X, inner.Y + labelH * 1.05f, inner.Width, inner.Height * 0.44f);
        var valueSize = valueRect.Height * 0.9f;
        canvas.Font = theme.ValueFont;
        canvas.FontSize = valueSize;
        var measured = canvas.GetStringSize(valueText, theme.ValueFont, valueSize);
        var maxValueWidth = inner.Width * 0.7f;
        if (measured.Width > maxValueWidth)
        {
            valueSize *= maxValueWidth / measured.Width;
            measured = canvas.GetStringSize(valueText, theme.ValueFont, valueSize);
        }
        Text(canvas, valueText, valueRect, theme.ValueFont, valueSize, accent ?? theme.TextPrimary, HorizontalAlignment.Left, VerticalAlignment.Bottom);
        if (!string.IsNullOrEmpty(def.Unit) && valueOverride is null)
        {
            var unitX = valueRect.X + measured.Width + valueSize * 0.12f;
            Text(canvas, def.Unit, new RectF(unitX, valueRect.Y, inner.Right - unitX, valueRect.Height - valueSize * 0.06f),
                theme.BodyFont, valueSize * 0.34f, theme.TextMuted, HorizontalAlignment.Left, VerticalAlignment.Bottom);
        }

        var lowerRect = new RectF(inner.X, inner.Y + inner.Height * 0.72f, inner.Width, inner.Height * 0.28f);
        if (footnote is not null)
        {
            Text(canvas, footnote, lowerRect, theme.BodyFont, lowerRect.Height * 0.55f, theme.TextMuted, HorizontalAlignment.Left);
        }
        else if (history is { Count: > 2 })
        {
            Sparkline(canvas, lowerRect, def, history, theme, theme.ForLevel(level == MetricLevel.Unknown ? MetricLevel.Normal : level));
        }
        else
        {
            var barRect = new RectF(lowerRect.X, lowerRect.Center.Y - lowerRect.Height * 0.12f, lowerRect.Width, lowerRect.Height * 0.24f);
            if (def.Minimum < 0 && def.Maximum > 0)
                CenteredBar(canvas, barRect, def, value, theme);
            else
                Bar(canvas, barRect, def, value, theme);
        }
    }

    public static void Bar(ICanvas canvas, RectF rect, MetricDefinition def, double? value, DashboardTheme theme)
    {
        var radius = rect.Height / 2;
        canvas.FillColor = theme.Track;
        canvas.FillRoundedRectangle(rect, radius);
        if (value is not { } v)
            return;
        var width = Math.Max(rect.Height, rect.Width * (float)def.Fraction(v));
        var fill = new RectF(rect.X, rect.Y, width, rect.Height);
        var level = def.Evaluate(v);
        // Save/restore around every gradient: on Android a paint shader otherwise survives later
        // FillColor assignments and tints the next panels drawn.
        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint(
            [new PaintGradientStop(0, theme.AccentStart), new PaintGradientStop(1, level is MetricLevel.Normal ? theme.AccentEnd : theme.ForLevel(level))],
            new Point(0, 0.5), new Point(1, 0.5)), fill);
        canvas.FillRoundedRectangle(fill, radius);
        canvas.RestoreState();
    }

    /// <summary>A bar that grows left or right from zero — for signed values like fuel trims.</summary>
    public static void CenteredBar(ICanvas canvas, RectF rect, MetricDefinition def, double? value, DashboardTheme theme)
    {
        var radius = rect.Height / 2;
        canvas.FillColor = theme.Track;
        canvas.FillRoundedRectangle(rect, radius);
        var zeroX = rect.X + rect.Width * (float)def.Fraction(0);
        canvas.StrokeColor = theme.TickMajor;
        canvas.StrokeSize = 1.5f;
        canvas.DrawLine(zeroX, rect.Y - rect.Height * 0.6f, zeroX, rect.Bottom + rect.Height * 0.6f);
        if (value is not { } v)
            return;
        var x = rect.X + rect.Width * (float)def.Fraction(v);
        var fill = new RectF(Math.Min(zeroX, x), rect.Y, Math.Max(2, Math.Abs(x - zeroX)), rect.Height);
        canvas.FillColor = theme.ForLevel(def.Evaluate(v));
        canvas.FillRoundedRectangle(fill, radius);
    }

    public static void Sparkline(ICanvas canvas, RectF rect, MetricDefinition def, IReadOnlyList<double> history, DashboardTheme theme, Color color)
    {
        var min = history.Min();
        var max = history.Max();
        if (max - min < (def.Maximum - def.Minimum) * 0.02)
        {
            var mid = (max + min) / 2;
            var half = (def.Maximum - def.Minimum) * 0.01;
            min = mid - half;
            max = mid + half;
        }

        var path = new PathF();
        var fillPath = new PathF();
        for (var i = 0; i < history.Count; i++)
        {
            var x = rect.X + rect.Width * i / (history.Count - 1);
            var y = rect.Bottom - rect.Height * (float)((history[i] - min) / (max - min));
            if (i == 0) { path.MoveTo(x, y); fillPath.MoveTo(x, rect.Bottom); fillPath.LineTo(x, y); }
            else { path.LineTo(x, y); fillPath.LineTo(x, y); }
        }
        fillPath.LineTo(rect.Right, rect.Bottom);
        fillPath.Close();

        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint(
            [new PaintGradientStop(0, color.WithAlpha(0.28f)), new PaintGradientStop(1, color.WithAlpha(0f))],
            new Point(0.5, 0), new Point(0.5, 1)), rect);
        canvas.FillPath(fillPath);
        canvas.RestoreState();

        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.8f;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(path);
    }
}
