using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>One line on a real-time chart.</summary>
public sealed record ChartSeries(MetricId Id, Color Color, string? Label = null);

/// <summary>What a real-time chart plots.</summary>
public sealed record ChartSpec
{
    public required string Title { get; init; }
    public required IReadOnlyList<ChartSeries> Series { get; init; }

    /// <summary>How much history is visible; the right edge is "now".</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// True: every series shares the first series' axis (same unit, e.g. three percentages).
    /// False: the first series owns the left axis, the second the right axis, each scaled on its own.
    /// </summary>
    public bool SharedScale { get; init; }

    /// <summary>Draw a zero line (signed values such as fuel trims).</summary>
    public bool ZeroLine { get; init; }

    /// <summary>Fixed axis range; null = auto-zoom to the visible data within the metric's range.</summary>
    public (double Min, double Max)? FixedRange { get; init; }
}

/// <summary>
/// Scrolling time-series chart: smooth gradient-filled lines on a time axis that ends at "now",
/// with a glowing live marker on each line, live values in the legend and gaps where data stopped.
/// </summary>
public static class RealtimeChartPainter
{
    /// <summary>A sample gap longer than this breaks the line instead of drawing a straight bridge.</summary>
    static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(3);

    public static bool HasData(ChartSpec spec, DashboardState s) =>
        s.History is not null && spec.Series.Any(x => s.Snapshot.Has(x.Id));

    public static void Draw(ICanvas canvas, RectF rect, ChartSpec spec, DashboardState s, DashboardTheme theme,
        bool panel = true, bool compact = false)
    {
        canvas.SaveState();
        if (panel)
            GaugePainter.Panel(canvas, rect, theme);

        var pad = compact ? 0 : Math.Min(rect.Width, rect.Height) * 0.07f;
        var inner = rect.Inflate(-pad, -pad);
        var headerH = compact ? Math.Max(14, inner.Height * 0.16f) : Math.Clamp(inner.Height * 0.24f, 30, 54);

        var series = spec.Series.Where(x => s.Snapshot.Has(x.Id) || s.Samples(x.Id, spec.Window).Count > 0).ToArray();
        DrawHeader(canvas, new RectF(inner.X, inner.Y, inner.Width, headerH), spec, series, s, theme, compact);

        var axisFont = compact ? 10f : Math.Clamp(headerH * 0.28f, 9, 13);
        var dual = !spec.SharedScale && series.Length > 1;
        var leftAxisW = compact ? 0 : axisFont * 3.2f;
        var rightAxisW = compact || !dual ? axisFont * 0.6f : axisFont * 3.2f;
        var timeAxisH = compact ? 0 : axisFont * 1.8f;
        var gapH = compact ? headerH * 0.4f : headerH * 0.25f;
        var plot = new RectF(inner.X + leftAxisW, inner.Y + headerH + gapH,
            inner.Width - leftAxisW - rightAxisW, inner.Height - headerH - gapH - timeAxisH);
        if (plot.Width < 20 || plot.Height < 20)
        {
            canvas.RestoreState();
            return;
        }

        var now = s.Now;
        var samples = series.ToDictionary(x => x.Id, x => s.Samples(x.Id, spec.Window));

        // Scales: one shared, or left = series[0], right = series[1], others share the left.
        var scales = new Dictionary<MetricId, (double Min, double Max)>();
        if (series.Length > 0)
        {
            var bounds = spec.SharedScale
                ? (series.Min(x => s.Catalog[x.Id].Minimum), series.Max(x => s.Catalog[x.Id].Maximum))
                : (s.Catalog[series[0].Id].Minimum, s.Catalog[series[0].Id].Maximum);
            var first = Scale(spec, bounds, spec.SharedScale ? series.SelectMany(x => samples[x.Id]) : samples[series[0].Id]);
            foreach (var x in series)
                scales[x.Id] = first;
            if (dual)
                scales[series[1].Id] = Scale(spec, (s.Catalog[series[1].Id].Minimum, s.Catalog[series[1].Id].Maximum), samples[series[1].Id]);
        }

        DrawGrid(canvas, plot, spec, series, scales, s, theme, axisFont, compact, dual);

        // Lines: back to front so the primary series sits on top.
        canvas.ClipRectangle(plot.Inflate(2, 4));
        for (var i = series.Length - 1; i >= 0; i--)
        {
            var x = series[i];
            DrawSeries(canvas, plot, samples[x.Id], scales[x.Id], now, spec.Window, x.Color, fill: i == 0, theme);
        }
        canvas.RestoreState();
    }

    // ── Pieces ──────────────────────────────────────────────────────────────

    static void DrawHeader(ICanvas canvas, RectF rect, ChartSpec spec, ChartSeries[] series, DashboardState s, DashboardTheme theme, bool compact)
    {
        RectF legend;
        if (compact)
        {
            legend = rect;
        }
        else
        {
            var titleRow = new RectF(rect.X, rect.Y, rect.Width, rect.Height * 0.42f);
            GaugePainter.Text(canvas, spec.Title, titleRow, theme.LabelFont, titleRow.Height * 0.78f, theme.TextMuted, HorizontalAlignment.Left);
            legend = new RectF(rect.X, rect.Y + rect.Height * 0.46f, rect.Width, rect.Height * 0.54f);
        }

        // Legend chips, left to right in series order: ● LABEL  value unit
        var x = legend.X;
        var valueSize = legend.Height * 0.86f;
        var labelSize = legend.Height * 0.5f;
        foreach (var item in series)
        {
            var def = s.Catalog[item.Id];
            var label = item.Label ?? def.ShortLabel;
            var value = def.Format(s[item.Id]);
            var unit = def.Unit;

            var unitW = string.IsNullOrEmpty(unit) ? 0 : canvas.GetStringSize(unit, theme.BodyFont, labelSize).Width + 2;
            var valueW = canvas.GetStringSize(value, theme.ValueFont, valueSize).Width + 2;
            var labelW = canvas.GetStringSize(label, theme.LabelFont, labelSize).Width + 2;
            var dot = legend.Height * 0.3f;
            var total = dot * 1.6f + labelW + labelSize * 0.5f + valueW + labelSize * 0.25f + unitW;
            if (x + total > legend.Right)
                break;

            var cy = legend.Center.Y;
            canvas.SetShadow(SizeF.Zero, dot * 1.5f, item.Color);
            canvas.FillColor = item.Color;
            canvas.FillCircle(x + dot * 0.5f, cy, dot * 0.5f);
            canvas.SetShadow(SizeF.Zero, 0, null);
            var cursor = x + dot * 1.6f;
            GaugePainter.Text(canvas, label, new RectF(cursor, legend.Y, labelW, legend.Height), theme.LabelFont, labelSize, theme.TextSecondary, HorizontalAlignment.Left);
            cursor += labelW + labelSize * 0.5f;
            GaugePainter.Text(canvas, value, new RectF(cursor, legend.Y, valueW, legend.Height), theme.ValueFont, valueSize, theme.TextPrimary, HorizontalAlignment.Left);
            cursor += valueW + labelSize * 0.25f;
            if (unitW > 0)
                GaugePainter.Text(canvas, unit, new RectF(cursor, legend.Y + legend.Height * 0.08f, unitW, legend.Height), theme.BodyFont, labelSize, theme.TextMuted, HorizontalAlignment.Left);
            x += total + legend.Height * 1.1f;
        }
    }

    static void DrawGrid(ICanvas canvas, RectF plot, ChartSpec spec, ChartSeries[] series,
        Dictionary<MetricId, (double Min, double Max)> scales, DashboardState s, DashboardTheme theme, float font, bool compact, bool dual)
    {
        const int lines = 4;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = [2, 5];
        canvas.StrokeColor = theme.PanelBorder;
        for (var i = 0; i <= lines; i++)
        {
            var y = plot.Bottom - plot.Height * i / lines;
            canvas.DrawLine(plot.X, y, plot.Right, y);
        }

        // Vertical time grid every quarter of the window
        for (var i = 1; i < 4; i++)
        {
            var x = plot.X + plot.Width * i / 4;
            canvas.DrawLine(x, plot.Y, x, plot.Bottom);
        }
        canvas.StrokeDashPattern = null;

        if (spec.ZeroLine && series.Length > 0)
        {
            var (min, max) = scales[series[0].Id];
            if (min < 0 && max > 0)
            {
                var y = Y(plot, 0, min, max);
                canvas.StrokeColor = theme.TickMajor.WithAlpha(0.6f);
                canvas.StrokeSize = 1.2f;
                canvas.DrawLine(plot.X, y, plot.Right, y);
            }
        }

        if (compact || series.Length == 0)
            return;

        // Left axis (first series), right axis (second series when dual)
        void Axis(MetricId id, bool left)
        {
            var (min, max) = scales[id];
            var def = s.Catalog[id];
            for (var i = 0; i <= lines; i++)
            {
                var v = min + (max - min) * i / lines;
                var y = plot.Bottom - plot.Height * i / lines;
                var text = AxisLabel(v, max - min, def.Decimals);
                var r = left
                    ? new RectF(plot.X - font * 3.2f, y - font, font * 2.9f, font * 2)
                    : new RectF(plot.Right + font * 0.3f, y - font, font * 2.9f, font * 2);
                GaugePainter.Text(canvas, text, r, theme.BodyFont, font, theme.TextMuted,
                    left ? HorizontalAlignment.Right : HorizontalAlignment.Left);
            }
        }
        Axis(series[0].Id, left: true);
        if (dual)
            Axis(series[1].Id, left: false);

        // Time labels
        for (var i = 0; i <= 4; i++)
        {
            var x = plot.X + plot.Width * i / 4;
            var secondsAgo = spec.Window.TotalSeconds * (4 - i) / 4;
            var text = i == 4 ? "now" : $"−{secondsAgo:0}s";
            var h = i == 0 ? HorizontalAlignment.Left : i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            var w = font * 4;
            var rx = h switch { HorizontalAlignment.Left => x, HorizontalAlignment.Right => x - w, _ => x - w / 2 };
            GaugePainter.Text(canvas, text, new RectF(rx, plot.Bottom + font * 0.3f, w, font * 1.4f), theme.BodyFont, font, theme.TextMuted, h);
        }
    }

    static void DrawSeries(ICanvas canvas, RectF plot, IReadOnlyList<MetricSample> samples, (double Min, double Max) scale,
        DateTimeOffset now, TimeSpan window, Color color, bool fill, DashboardTheme theme)
    {
        if (samples.Count == 0)
            return;

        // Map to pixels, then thin to ~1 point per 2 px so long histories stay cheap and smooth.
        var points = new List<(PointF P, DateTimeOffset T)>(samples.Count);
        var bucketPx = 2f;
        float? lastBucket = null;
        foreach (var sample in samples)
        {
            var x = plot.Right - (float)((now - sample.Time).TotalSeconds / window.TotalSeconds) * plot.Width;
            var y = Y(plot, sample.Value, scale.Min, scale.Max);
            var bucket = MathF.Floor(x / bucketPx);
            if (lastBucket == bucket && points.Count > 0)
                points[^1] = (new PointF(points[^1].P.X, (points[^1].P.Y + y) / 2), sample.Time);
            else
                points.Add((new PointF(x, y), sample.Time));
            lastBucket = bucket;
        }

        // Split into runs at gaps (adapter dropped, metric not read for a while).
        var runs = new List<List<PointF>>();
        var run = new List<PointF>();
        for (var i = 0; i < points.Count; i++)
        {
            if (i > 0 && points[i].T - points[i - 1].T > MaxGap && run.Count > 0)
            {
                runs.Add(run);
                run = [];
            }
            run.Add(points[i].P);
        }
        runs.Add(run);

        foreach (var r in runs.Where(r => r.Count > 0))
        {
            var line = Smooth(r, plot);
            if (fill && r.Count > 1)
            {
                var area = Smooth(r, plot);
                area.LineTo(r[^1].X, plot.Bottom);
                area.LineTo(r[0].X, plot.Bottom);
                area.Close();
                canvas.SaveState();
                canvas.SetFillPaint(new LinearGradientPaint(
                    [new PaintGradientStop(0, color.WithAlpha(0.32f)), new PaintGradientStop(1, color.WithAlpha(0f))],
                    new Point(0.5, 0), new Point(0.5, 1)), plot);
                canvas.FillPath(area);
                canvas.RestoreState();
            }

            canvas.StrokeColor = color;
            canvas.StrokeSize = 2.2f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            // No blur on the line itself: on Android a shadowed path is rendered in software and was
            // the main cost when scrolling a page of charts. The live dot keeps its glow.
            canvas.DrawPath(line);
        }

        // Live marker at the newest point: halo + glowing dot.
        var last = points[^1];
        if ((now - last.T) < MaxGap)
        {
            canvas.FillColor = color.WithAlpha(0.18f);
            canvas.FillCircle(last.P, 9);
            canvas.SetShadow(SizeF.Zero, 8, color);
            canvas.FillColor = color;
            canvas.FillCircle(last.P, 4.2f);
            canvas.SetShadow(SizeF.Zero, 0, null);
            canvas.FillColor = theme.Background;
            canvas.FillCircle(last.P, 1.8f);
        }
    }

    /// <summary>Catmull-Rom spline through the points, as cubic Béziers, kept inside the plot vertically.</summary>
    static PathF Smooth(IReadOnlyList<PointF> p, RectF plot)
    {
        var path = new PathF();
        path.MoveTo(p[0]);
        if (p.Count == 1)
        {
            path.LineTo(p[0].X + 0.1f, p[0].Y);
            return path;
        }
        for (var i = 0; i < p.Count - 1; i++)
        {
            var p0 = p[Math.Max(0, i - 1)];
            var p1 = p[i];
            var p2 = p[i + 1];
            var p3 = p[Math.Min(p.Count - 1, i + 2)];
            const float tension = 1f / 6f;
            var c1 = new PointF(p1.X + (p2.X - p0.X) * tension, Clamp(p1.Y + (p2.Y - p0.Y) * tension, plot));
            var c2 = new PointF(p2.X - (p3.X - p1.X) * tension, Clamp(p2.Y - (p3.Y - p1.Y) * tension, plot));
            path.CurveTo(c1, c2, p2);
        }
        return path;
    }

    static float Clamp(float y, RectF plot) => Math.Clamp(y, plot.Top, plot.Bottom);

    static float Y(RectF plot, double value, double min, double max) =>
        plot.Bottom - plot.Height * (float)Math.Clamp((value - min) / (max - min), -0.02, 1.02);

    // ── Scaling ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Auto-zoom to the visible data with a little headroom, rounded to "nice" numbers, never outside
    /// the metric's own range and never narrower than 10 % of it (so noise isn't magnified into drama).
    /// </summary>
    static (double Min, double Max) Scale(ChartSpec spec, (double Min, double Max) bounds, IEnumerable<MetricSample> samples)
    {
        if (spec.FixedRange is { } fixedRange)
            return fixedRange;

        var values = samples.Select(x => x.Value).ToArray();
        var full = bounds.Max - bounds.Min;
        if (values.Length == 0)
            return bounds;

        // Spikes past the metric's own range (km/L while coasting) clip at the edge instead of flattening everything else.
        var lo = Math.Clamp(values.Min(), bounds.Min, bounds.Max);
        var hi = Math.Clamp(values.Max(), bounds.Min, bounds.Max);
        var minSpan = full * 0.1;
        if (hi - lo < minSpan)
        {
            var mid = (hi + lo) / 2;
            lo = mid - minSpan / 2;
            hi = mid + minSpan / 2;
        }
        var headroom = (hi - lo) * 0.12;
        lo = Math.Max(bounds.Min, lo - headroom);
        hi = Math.Min(bounds.Max, hi + headroom);

        var step = NiceStep((hi - lo) / 4);
        lo = Math.Floor(lo / step) * step;
        hi = Math.Ceiling(hi / step) * step;
        if (spec.ZeroLine)
        {
            var m = Math.Max(Math.Abs(lo), Math.Abs(hi));
            lo = -m;
            hi = m;
        }
        return (lo, hi);
    }

    static double NiceStep(double raw)
    {
        if (raw <= 0)
            return 1;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var n = raw / magnitude;
        var nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    static string AxisLabel(double value, double span, int decimals)
    {
        if (Math.Abs(value) >= 1000)
            return (value / 1000).ToString(span >= 4000 ? "0" : "0.#", CultureInfo.InvariantCulture) + "k";
        var d = span >= 20 ? 0 : span >= 2 ? Math.Min(1, decimals) : Math.Min(2, Math.Max(1, decimals));
        return value.ToString("F" + d, CultureInfo.InvariantCulture);
    }
}
