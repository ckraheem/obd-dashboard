using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// "All sensors": every metric the car actually answers, grouped by category, each with a sparkline
/// of its recent history. Metrics the car does not support are left out rather than shown as zero.
/// </summary>
public sealed class SensorGridDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;

    /// <summary>Restrict to these metrics (e.g. the poller's active + derived set). Null = whatever has a value.</summary>
    public IReadOnlyCollection<MetricId>? Metrics { get; set; }

    /// <summary>Minimum tile width in device-independent units; columns are derived from it.</summary>
    public float MinimumTileWidth { get; set; } = 170;

    static readonly MetricId[] Excluded = [MetricId.FuelSystemState];

    public IReadOnlyList<MetricDefinition> VisibleDefinitions()
    {
        if (State is not { } s)
            return [];
        return s.Catalog.All
            .Where(d => !Excluded.Contains(d.Id))
            .Where(d => Metrics?.Contains(d.Id) ?? s.Snapshot.Has(d.Id))
            .OrderBy(d => d.Category)
            .ThenBy(d => d.Tier)
            .ToArray();
    }

    /// <summary>Height this grid needs at a given width (so a ScrollView can size it).</summary>
    public float MeasureHeight(float width)
    {
        var count = VisibleDefinitions().Count + 1;   // + loop-state tile
        var (cols, tileW, gap) = Columns(width);
        var rows = (int)Math.Ceiling(count / (double)cols);
        return rows * (tileW * 0.62f + gap) + gap;
    }

    (int Cols, float TileW, float Gap) Columns(float width)
    {
        var gap = 10f;
        var cols = Math.Max(2, (int)((width - gap) / (MinimumTileWidth + gap)));
        var tileW = (width - gap * (cols + 1)) / cols;
        return (cols, tileW, gap);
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

        var defs = VisibleDefinitions();
        var (cols, tileW, gap) = Columns(rect.Width);
        var tileH = tileW * 0.62f;
        var i = 0;

        void Next(Action<RectF> draw)
        {
            var col = i % cols;
            var row = i / cols;
            draw(new RectF(rect.X + gap + col * (tileW + gap), rect.Y + gap + row * (tileH + gap), tileW, tileH));
            i++;
        }

        foreach (var def in defs)
        {
            var value = s[def.Id];
            string? display = null, footnote = null;
            if (def.Id == MetricId.RunTimeSinceStart && value is { } seconds)
            {
                display = TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
                footnote = "since engine start";
            }
            else if (def.StateText(value) is { } state)
            {
                display = state;   // VTEC, A/C: ON / OFF
                footnote = def.Id switch
                {
                    MetricId.VtecEngaged => value > 0 ? "high-lift cam" : "low-lift cam",
                    MetricId.AcCompressor => value > 0 ? "compressor engaged" : "compressor idle",
                    _ => null
                };
            }
            Next(tile => GaugePainter.MetricTile(canvas, tile, def, value, Theme, display is null ? s.Recent(def.Id) : null, display, footnote));
        }

        if (s.Snapshot.FuelSystemState is not null)
        {
            var loop = s.Catalog[MetricId.FuelSystemState];
            Next(tile => GaugePainter.MetricTile(canvas, tile, loop, 0, Theme, valueOverride: TelemetrySnapshot.Describe(s.Snapshot.FuelSystemState).Split(' ')[0],
                footnote: TelemetrySnapshot.Describe(s.Snapshot.FuelSystemState)));
        }
    }
}
