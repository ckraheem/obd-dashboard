using System.Globalization;
using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>
/// The Android Auto screen: as little as possible, as big as possible.
/// <list type="bullet">
/// <item>Full screen (wide): speedometer (fuel arc, km/L) left and tachometer (coolant arc) right,
/// as big as the height allows; one line of status and now playing along the bottom.</item>
/// <item>Split screen (narrow): one large speedometer, a column of rpm · coolant · km/L beside it,
/// and a now-playing strip along the bottom.</item>
/// </list>
/// Every element is sized from the rectangle it is given, so nothing can run off the car's screen
/// whatever area Android Auto hands over.
/// </summary>
public sealed class CarClusterDrawable : IDrawable
{
    public DashboardState? State { get; set; }
    public DashboardTheme Theme { get; set; } = DashboardTheme.Default;
    public SizeF? ViewSize { get; set; }

    /// <summary>
    /// Draw tappable media buttons. Off on Android Auto: taps on an app's own drawing are not
    /// delivered reliably there, so the controls are template actions instead.
    /// </summary>
    public bool ShowMediaButtons { get; set; }

    /// <summary>Needles glide to each reading; the host draws extra frames while <see cref="NeedleAnimator.IsAnimating"/>.</summary>
    public NeedleAnimator Needles { get; } = new();

    readonly List<(DashboardAction Action, RectF Rect)> targets = [];

    /// <summary>The Neon style's own layout, used for the full-screen view.</summary>
    readonly NeonDashboardDrawable neon = new();

    public DashboardAction HitTest(PointF point)
    {
        lock (targets)
        {
            foreach (var (action, r) in targets)
                if (r.Inflate(8, 8).Contains(point))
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
        lock (targets)
            targets.Clear();
        canvas.SaveState();
        canvas.ClipRectangle(rect);
        canvas.FillColor = Theme.Background;
        canvas.FillRectangle(rect);
        if (State is { } s)
        {
            Needles.BeginFrame();
            if (rect.Width / rect.Height >= 1.35f)
                Wide(canvas, rect, s);
            else
                Narrow(canvas, rect, s);
            Needles.EndFrame();
        }
        canvas.RestoreState();
    }

    // ── Full screen ──────────────────────────────────────────────────────────

    void Wide(ICanvas canvas, RectF r, DashboardState s)
    {
        // Two dials as large as the screen allows, speed left and rpm right; fuel and coolant live in
        // the dials' open bottoms, km/L under the speed. One full-width line at the bottom: status
        // (when it matters) and now playing. Android Auto's own media bar has the controls.
        if (s.GpsMode)
        {
            GpsWide(canvas, r, s);
            return;
        }
        if (Theme.Style == DashboardStyle.Neon)
        {
            neon.Theme = Theme;
            neon.Needles = Needles;
            neon.DrawInto(canvas, r, s);
            return;
        }
        var pad = r.Height * 0.02f;
        // Navigating in the background: the next turn takes the bottom line (Android Auto's own
        // media bar still shows the song).
        var lineH = r.Height * (s.Alert is not null ? 0.15f : s.Turn is null ? 0.1f : 0.16f);
        var line = new RectF(r.X + pad, r.Bottom - pad - lineH, r.Width - pad * 2, lineH);
        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, line, alert, Theme, s.Clock);
        else if (s.Turn is { } turn)
            TurnStrip(canvas, line, turn);
        else
            BottomLine(canvas, line, s);
        var area = new RectF(r.X, r.Y + pad, r.Width, line.Y - pad * 1.5f - r.Y);

        var dial = Math.Min(area.Height, (r.Width - pad * 3) / 2);
        var y = area.Y + (area.Height - dial) / 2;
        Speed(canvas, new RectF(r.X + r.Width * 0.25f - dial / 2, y, dial, dial), s, withExtras: true);
        Rpm(canvas, new RectF(r.X + r.Width * 0.75f - dial / 2, y, dial, dial), s, withCoolant: true);
    }

    /// <summary>
    /// GPS speed, full screen: the speedometer fills the left half; the right half is now playing in
    /// large type (it changes only with the song).
    /// </summary>
    void GpsWide(ICanvas canvas, RectF r, DashboardState s)
    {
        var pad = r.Height * 0.03f;
        var half = r.Width / 2;
        var dial = Math.Min((r.Height - pad * 2) / CleanDashboardDrawable.GpsDialHeightRatio(Theme), half - pad);
        CleanDashboardDrawable.GpsDial(canvas, CleanDashboardDrawable.GpsDialRect(new RectF(r.X, r.Y + pad, half, r.Height - pad * 2), dial), s, Theme, Needles);

        var col = new RectF(r.X + half + pad, r.Y + pad, half - pad * 3, r.Height - pad * 2);
        if (s.Turn is { } turn)
        {
            TurnPanel(canvas, new RectF(col.X, col.Center.Y - col.Height * 0.3f, col.Width, col.Height * 0.6f), turn);
            return;
        }
        if (s.NowPlaying is not { } media)
        {
            GaugePainter.Text(canvas, "Speed from the phone's GPS", new RectF(col.X, col.Center.Y - col.Height * 0.1f, col.Width, col.Height * 0.08f),
                Theme.BodyFont, col.Height * 0.055f, Theme.TextMuted, HorizontalAlignment.Left);
            GaugePainter.Text(canvas, "Connect the adapter for rpm, fuel and temperature", new RectF(col.X, col.Center.Y, col.Width, col.Height * 0.08f),
                Theme.BodyFont, col.Height * 0.045f, Theme.TextMuted, HorizontalAlignment.Left);
            return;
        }
        var u = col.Height * 0.012f;
        var y = col.Center.Y - col.Height * 0.2f;
        ClusterPainter.Note(canvas, col.X + u * 1.3f, y + col.Height * 0.035f, u, media.IsPlaying ? Theme.AccentEnd : Theme.TextMuted);
        var app = (media.Source ?? "NOW PLAYING").ToUpperInvariant();
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, app, Theme.LabelFont, col.Height * 0.05f, col.Width - u * 4),
            new RectF(col.X + u * 4, y, col.Width - u * 4, col.Height * 0.07f), Theme.LabelFont, col.Height * 0.05f,
            media.IsPlaying ? Theme.AccentEnd : Theme.TextMuted, HorizontalAlignment.Left);
        y += col.Height * 0.11f;
        var ts = col.Height * 0.1f;
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, media.Title, Theme.ValueFont, ts, col.Width),
            new RectF(col.X, y, col.Width, ts * 1.3f), Theme.ValueFont, ts,
            media.IsPlaying ? Theme.TextPrimary : Theme.TextSecondary, HorizontalAlignment.Left);
        y += ts * 1.5f;
        if (media.Artist is { Length: > 0 } artist)
        {
            var asz = col.Height * 0.065f;
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, artist, Theme.BodyFont, asz, col.Width),
                new RectF(col.X, y, col.Width, asz * 1.3f), Theme.BodyFont, asz, Theme.TextSecondary, HorizontalAlignment.Left);
        }
    }

    /// <summary>The next turn as one wide row: arrow tile, distance, street, arrival time.</summary>
    void TurnStrip(ICanvas canvas, RectF r, TurnInfo turn)
    {
        TurnCard(canvas, r);
        var p = r.Height * 0.12f;
        var tile = new RectF(r.X + p, r.Y + p, r.Height - p * 2, r.Height - p * 2);
        TurnTile(canvas, tile, turn);
        var x = tile.Right + p * 1.5f;
        var right = r.Right - p * 2;
        if (turn.Eta is { Length: > 0 } eta)
        {
            var es = r.Height * 0.26f;
            var ew = canvas.GetStringSize(eta, Theme.LabelFont, es).Width + 4;
            GaugePainter.Text(canvas, eta, new RectF(right - ew, r.Y, ew, r.Height), Theme.LabelFont, es, Theme.TextSecondary, HorizontalAlignment.Right);
            right -= ew + p * 2;
        }
        var w = right - x;
        if (w < r.Height)
            return;
        var ps = r.Height * 0.36f;
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, turn.Primary, Theme.ValueFont, ps, w), new RectF(x, r.Y + r.Height * 0.08f, w, r.Height * 0.48f),
            Theme.ValueFont, ps, Theme.TextPrimary, HorizontalAlignment.Left);
        if (turn.Secondary is { Length: > 0 } sec)
        {
            var ss = r.Height * 0.24f;
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, sec, Theme.BodyFont, ss, w), new RectF(x, r.Y + r.Height * 0.56f, w, r.Height * 0.36f),
                Theme.BodyFont, ss, Theme.TextSecondary, HorizontalAlignment.Left);
        }
    }

    /// <summary>The next turn, large, for the GPS layout's right half.</summary>
    void TurnPanel(ICanvas canvas, RectF r, TurnInfo turn)
    {
        TurnCard(canvas, r);
        var p = r.Height * 0.08f;
        var tileS = Math.Min(r.Height * 0.45f, r.Width * 0.35f);
        var tile = new RectF(r.X + p, r.Y + p, tileS, tileS);
        TurnTile(canvas, tile, turn);
        var ps = tileS * 0.42f;
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, turn.Primary, Theme.ValueFont, ps, r.Right - tile.Right - p * 2.5f),
            new RectF(tile.Right + p, tile.Y, r.Right - tile.Right - p * 2, tileS), Theme.ValueFont, ps, Theme.TextPrimary, HorizontalAlignment.Left);
        var y = tile.Bottom + p * 0.8f;
        var w = r.Width - p * 2;
        if (turn.Secondary is { Length: > 0 } sec)
        {
            var ss = r.Height * 0.12f;
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, sec, Theme.BodyFont, ss, w), new RectF(r.X + p, y, w, ss * 1.4f),
                Theme.BodyFont, ss, Theme.TextPrimary, HorizontalAlignment.Left);
            y += ss * 1.6f;
        }
        if (turn.Eta is { Length: > 0 } eta)
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, eta, Theme.LabelFont, r.Height * 0.09f, w), new RectF(r.X + p, y, w, r.Height * 0.12f),
                Theme.LabelFont, r.Height * 0.09f, Theme.TextSecondary, HorizontalAlignment.Left);
    }

    void TurnCard(ICanvas canvas, RectF r)
    {
        ClusterPainter.Card(canvas, r, Theme, Math.Min(r.Height, r.Width) * 0.18f);
        canvas.StrokeColor = Theme.AccentStart.WithAlpha(0.7f);
        canvas.StrokeSize = 2f;
        canvas.DrawRoundedRectangle(r, Math.Min(r.Height, r.Width) * 0.18f);
    }

    /// <summary>The navigation app's arrow when it gave one, otherwise one drawn from the instruction.</summary>
    void TurnTile(ICanvas canvas, RectF tile, TurnInfo turn)
    {
        canvas.FillColor = Theme.AccentStart.WithAlpha(0.22f);
        canvas.FillRoundedRectangle(tile, tile.Height * 0.22f);
        var inner = tile.Inflate(-tile.Width * 0.14f, -tile.Height * 0.14f);
        if (turn.Icon is { } icon)
        {
            try
            {
                canvas.DrawImage(icon, inner.X, inner.Y, inner.Width, inner.Height);
                return;
            }
            catch { /* the app's image could not be drawn: use our own arrow */ }
        }
        ClusterPainter.TurnGlyph(canvas, inner, turn.Arrow, Theme.TextPrimary);
    }

    /// <summary>One row: a status pill when not live or a fault, then ♪ title · artist, app on the right.</summary>
    void BottomLine(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.3f);
        var x = r.X + r.Height * 0.35f;
        var right = r.Right - r.Height * 0.35f;
        if (StatusText(s) is ({ } text, var color))
        {
            var fs = r.Height * 0.32f;
            var w = canvas.GetStringSize(text, Theme.LabelFont, fs).Width + r.Height * 0.7f;
            var pill = new RectF(x, r.Y + r.Height * 0.18f, w, r.Height * 0.64f);
            canvas.FillColor = color.WithAlpha(0.16f);
            canvas.FillRoundedRectangle(pill, pill.Height / 2);
            GaugePainter.Text(canvas, text, pill, Theme.LabelFont, fs, color);
            x = pill.Right + r.Height * 0.35f;
        }

        if (s.NowPlaying is not { } media)
        {
            if (!s.GpsMode)
            {
                var trip = $"TRIP {F(s.Snapshot.Trip.DistanceKm, "0.0")} km";
                if (s.Snapshot.Trip.AverageEconomy is { } avg)
                    trip += $"  ·  {F(avg, "0.0")} km/L";
                if (s[MetricId.AmbientAirTemperature] is { } outside)
                    trip += $"  ·  {F(outside, "0")}°C";
                GaugePainter.Text(canvas, trip, new RectF(x, r.Y, right - x, r.Height), Theme.LabelFont, r.Height * 0.34f, Theme.TextSecondary, HorizontalAlignment.Left);
            }
            return;
        }

        var u = r.Height * 0.075f;
        ClusterPainter.Note(canvas, x + u * 1.3f, r.Center.Y, u, media.IsPlaying ? Theme.AccentEnd : Theme.TextMuted);
        x += u * 3.8f;

        if (media.Source is { Length: > 0 } source)
        {
            var ss = r.Height * 0.3f;
            var src = ClusterPainter.Ellipsize(canvas, source.ToUpperInvariant(), Theme.LabelFont, ss, r.Width * 0.22f);
            var sw = canvas.GetStringSize(src, Theme.LabelFont, ss).Width;
            GaugePainter.Text(canvas, src, new RectF(right - sw - 4, r.Y, sw + 4, r.Height), Theme.LabelFont, ss, Theme.TextMuted, HorizontalAlignment.Right);
            right -= sw + r.Height * 0.5f;
        }
        var avail = right - x;
        if (avail < r.Height)
            return;
        var text2 = media.Artist is { Length: > 0 } artist ? $"{media.Title}  ·  {artist}" : media.Title;
        var ts = r.Height * 0.42f;
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, text2, Theme.ValueFont, ts, avail * 0.97f),
            new RectF(x, r.Y, avail, r.Height), Theme.ValueFont, ts,
            media.IsPlaying ? Theme.TextPrimary : Theme.TextSecondary, HorizontalAlignment.Left);
    }

    (string, Color)? StatusText(DashboardState s)
    {
        if (s.MilOn || s.TroubleCodeCount > 0)
            return (s.TroubleCodeCount > 0 ? $"CHECK ENGINE · {s.TroubleCodeCount}" : "CHECK ENGINE", Theme.Warning);
        return s.Link switch
        {
            LinkState.Live => null,
            LinkState.Demo => ("DEMO", Theme.Warning),
            LinkState.Connecting => ("CONNECTING…", Theme.TextSecondary),
            LinkState.Lost when s.ConnectTarget is not null => ("SIGNAL LOST · TAP SCREEN, THEN CONNECT", Theme.Danger),
            LinkState.Lost => ("SIGNAL LOST", Theme.Danger),
            _ when s.ConnectTarget is not null => ("NOT CONNECTED · TAP SCREEN, THEN CONNECT", Theme.AccentStart),
            _ => ("NOT CONNECTED", Theme.TextSecondary)
        };
    }

    // ── Split screen ─────────────────────────────────────────────────────────

    void Narrow(ICanvas canvas, RectF r, DashboardState s)
    {
        var pad = Math.Min(r.Width, r.Height) * 0.04f;
        var stripH = r.Height * 0.24f;
        var top = new RectF(r.X + pad, r.Y + pad, r.Width - pad * 2, r.Height - stripH - pad * 2.6f);
        var strip = new RectF(r.X + pad, top.Bottom + pad * 0.6f, r.Width - pad * 2, stripH);

        if (s.GpsMode)
        {
            // Split screen: Android Auto's own media card is beside us, so just the speedometer, as big as it goes.
            var g = Math.Min(r.Width - pad * 2, (r.Height - pad * 2) / CleanDashboardDrawable.GpsDialHeightRatio(Theme));
            CleanDashboardDrawable.GpsDial(canvas, CleanDashboardDrawable.GpsDialRect(new RectF(r.X, r.Y + pad, r.Width, r.Height - pad * 2), g), s, Theme, Needles);
            return;
        }
        if (top.Width / top.Height >= 1.15f)
        {
            // Speed dial on the left, a column of values on the right.
            var dial = Math.Min(top.Height, top.Width * 0.56f);
            Speed(canvas, new RectF(top.X, top.Center.Y - dial / 2, dial, dial), s);
            Column(canvas, new RectF(top.X + dial + pad, top.Y, top.Right - top.X - dial - pad, top.Height), s);
        }
        else
        {
            // Tall: dial on top, values in a row under it.
            var rowH = top.Height * 0.26f;
            var dial = Math.Min(top.Height - rowH - pad, top.Width);
            Speed(canvas, new RectF(top.Center.X - dial / 2, top.Y, dial, dial), s);
            Values(canvas, new RectF(top.X, top.Bottom - rowH, top.Width, rowH), s, columns: 3, withRpm: true);
        }

        // Split screen: Android Auto shows its own media card beside us, so the strip is fuel + range
        // (or the warning while the engine runs hot).
        if (s.Alert is { } alert)
            ClusterPainter.AlertBanner(canvas, strip, alert, Theme, s.Clock);
        else if (s.NowPlaying is { } media && ShowMediaButtons)
            MediaStrip(canvas, strip, media);
        else
            FuelStrip(canvas, strip, s);
    }

    // ── Pieces ───────────────────────────────────────────────────────────────

    void Rpm(ICanvas canvas, RectF r, DashboardState s, bool withCoolant = false) =>
        ClusterPainter.Dial(canvas, r, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm], Theme,
            new ClusterPainter.DialStyle(1000, 1000, "RPM", "× 1000", null, Mini: withCoolant ? CoolantMini(s) : null)
                .Animated(Needles, MetricId.EngineRpm, s.Catalog[MetricId.EngineRpm], s[MetricId.EngineRpm]));

    void Speed(ICanvas canvas, RectF r, DashboardState s, bool withExtras = false)
    {
        string? sub = null;
        Color? subColor = null;
        if (withExtras)
        {
            var (label, value, color) = Economy(s);
            sub = value == "—" ? null : $"{value} {(label == "KM/L" ? "km/L" : "km/L avg")}";
            subColor = color;
        }
        ClusterPainter.Dial(canvas, r, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed], Theme,
            new ClusterPainter.DialStyle(40, 1, "SPEED", "KM/H", sub, subColor, withExtras ? FuelMini(s) : null)
                .Animated(Needles, MetricId.VehicleSpeed, s.Catalog[MetricId.VehicleSpeed], s[MetricId.VehicleSpeed]));
    }

    /// <summary>Fuel as E → F in the speedometer's open bottom.</summary>
    ClusterPainter.MiniGauge FuelMini(DashboardState s)
    {
        var f = s[MetricId.FuelLevel];
        var low = f is { } fl && fl <= s.Catalog.Profile.LowFuelWarnPercent;
        return new(f / 100, "E", "F", f is { } v ? $"{(s.FuelEstimated ? "≈" : "")}{F(v, "0")}%" : "FUEL —", low);
    }

    /// <summary>Coolant as C → H (40–130 °C, like a car's own gauge) in the tachometer's open bottom.</summary>
    ClusterPainter.MiniGauge CoolantMini(DashboardState s)
    {
        var v = s[MetricId.CoolantTemperature];
        var level = s.Catalog[MetricId.CoolantTemperature].Evaluate(v);
        return new(v is { } c ? (c - 40) / 90 : null, "C", "H", v is { } t ? $"{F(t, "0")}°C" : "TEMP —",
            level is MetricLevel.Warning or MetricLevel.Danger);
    }

    void MediaStrip(ICanvas canvas, RectF r, NowPlayingInfo media)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.2f);
        if (r.Width / r.Height < 3.2f)
        {
            // Narrow: title on top, buttons underneath.
            var pp = r.Height * 0.08f;
            var titleH = r.Height * 0.34f;
            var text = media.Artist is { Length: > 0 } a ? $"{media.Title} · {a}" : media.Title;
            var ts = titleH * 0.55f;
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, text, Theme.BodyFont, ts, r.Width - pp * 4),
                new RectF(r.X + pp * 2, r.Y + pp, r.Width - pp * 4, titleH), Theme.BodyFont, ts,
                media.IsPlaying ? Theme.TextPrimary : Theme.TextSecondary);
            var bh = r.Bottom - (r.Y + pp + titleH) - pp;
            var bw = Math.Min(bh * 1.4f, (r.Width - pp * 6) / 3.3f);
            var by = r.Bottom - pp - bh;
            var playN = new RectF(r.Center.X - bw * 0.6f, by, bw * 1.2f, bh);
            Buttons(canvas, new RectF(playN.X - pp - bw, by, bw, bh), playN, new RectF(playN.Right + pp, by, bw, bh), media.IsPlaying);
            return;
        }
        var p = r.Height * 0.14f;
        var b = r.Height - p * 2;
        var next = new RectF(r.Right - p - b, r.Y + p, b, b);
        var play = new RectF(next.X - b * 0.2f - b * 1.15f, r.Y + p, b * 1.15f, b);
        var prev = new RectF(play.X - b * 0.2f - b, r.Y + p, b, b);
        Buttons(canvas, prev, play, next, media.IsPlaying);

        var textW = prev.X - r.X - p * 2.5f;
        if (textW < b)
            return;
        var x = r.X + p * 1.4f;
        var titleSize = r.Height * 0.24f;
        GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, media.Title, Theme.ValueFont, titleSize, textW),
            new RectF(x, r.Y + r.Height * 0.14f, textW, r.Height * 0.4f), Theme.ValueFont, titleSize,
            media.IsPlaying ? Theme.TextPrimary : Theme.TextSecondary, HorizontalAlignment.Left);
        if (media.Artist is { Length: > 0 } artist)
            GaugePainter.Text(canvas, ClusterPainter.Ellipsize(canvas, artist, Theme.BodyFont, r.Height * 0.18f, textW),
                new RectF(x, r.Y + r.Height * 0.52f, textW, r.Height * 0.34f), Theme.BodyFont, r.Height * 0.18f, Theme.TextSecondary, HorizontalAlignment.Left);
    }

    void Buttons(ICanvas canvas, RectF prev, RectF play, RectF next, bool playing)
    {
        foreach (var (action, rect) in new[] { (DashboardAction.MediaPrevious, prev), (DashboardAction.MediaPlayPause, play), (DashboardAction.MediaNext, next) })
        {
            var main = action == DashboardAction.MediaPlayPause;
            canvas.FillColor = main ? Theme.AccentStart.WithAlpha(0.2f) : DashboardTheme.Lerp(Theme.Panel, Theme.Background, 0.7);
            canvas.FillRoundedRectangle(rect, rect.Height * 0.32f);
            canvas.StrokeColor = main ? Theme.AccentStart.WithAlpha(0.7f) : Theme.PanelBorder;
            canvas.StrokeSize = 1.2f;
            canvas.DrawRoundedRectangle(rect, rect.Height * 0.32f);
            ClusterPainter.MediaGlyph(canvas, rect, action, playing, Theme);
            AddTarget(action, rect);
        }
    }

    /// <summary>Key values as tiles: coolant, km/L, fuel (+ trip when there is room, + rpm in the tall split layout).</summary>
    void Values(ICanvas canvas, RectF r, DashboardState s, int columns, bool withRpm = false)
    {
        var items = new List<(string Label, string Value, Color Color)>();
        if (withRpm)
            items.Add(("RPM", s.Catalog[MetricId.EngineRpm].Format(s[MetricId.EngineRpm]), Theme.TextPrimary));
        items.Add(Coolant(s));
        items.Add(Economy(s));
        if (!withRpm)
            items.Add(Fuel(s));
        if (columns == 2)
            items.Add(("TRIP", $"{F(s.Snapshot.Trip.DistanceKm, "0.0")} km", Theme.TextPrimary));

        var rows = (int)Math.Ceiling(items.Count / (double)columns);
        var gap = Math.Min(r.Height, r.Width) * 0.05f;
        var cw = (r.Width - gap * (columns - 1)) / columns;
        var ch = (r.Height - gap * (rows - 1)) / rows;
        // Never taller than wide: centre the grid vertically instead of stretching the tiles.
        if (ch > cw * 0.85f)
        {
            ch = cw * 0.85f;
            var used = ch * rows + gap * (rows - 1);
            r = new RectF(r.X, r.Y + (r.Height - used) / 2, r.Width, used);
        }
        for (var i = 0; i < items.Count; i++)
        {
            var cell = new RectF(r.X + i % columns * (cw + gap), r.Y + i / columns * (ch + gap), cw, ch);
            ClusterPainter.Card(canvas, cell, Theme, Math.Min(cell.Height, cell.Width) * 0.16f);
            var (label, value, color) = items[i];
            GaugePainter.Text(canvas, label, new RectF(cell.X, cell.Y + cell.Height * 0.08f, cell.Width, cell.Height * 0.3f),
                Theme.LabelFont, Math.Min(cell.Height * 0.17f, cell.Width * 0.11f), Theme.TextMuted);
            GaugePainter.Text(canvas, value, new RectF(cell.X + cell.Width * 0.06f, cell.Y + cell.Height * 0.4f, cell.Width * 0.88f, cell.Height * 0.48f),
                Theme.ValueFont, Math.Min(cell.Height * 0.36f, cell.Width * 0.22f), color);
        }
    }

    /// <summary>Split layout: rpm, coolant and km/L stacked beside the speedometer.</summary>
    void Column(ICanvas canvas, RectF r, DashboardState s)
    {
        var items = new[]
        {
            ("RPM", s.Catalog[MetricId.EngineRpm].Format(s[MetricId.EngineRpm]), Theme.TextPrimary),
            Coolant(s),
            Economy(s),
        };
        var gap = r.Height * 0.04f;
        var h = (r.Height - gap * 2) / 3;
        for (var i = 0; i < items.Length; i++)
        {
            var cell = new RectF(r.X, r.Y + i * (h + gap), r.Width, h);
            ClusterPainter.Card(canvas, cell, Theme, cell.Height * 0.18f);
            var (label, value, color) = items[i];
            GaugePainter.Text(canvas, label, new RectF(cell.X + cell.Width * 0.08f, cell.Y, cell.Width * 0.4f, cell.Height),
                Theme.LabelFont, Math.Min(cell.Height * 0.2f, cell.Width * 0.08f), Theme.TextMuted, HorizontalAlignment.Left);
            GaugePainter.Text(canvas, value, new RectF(cell.X + cell.Width * 0.38f, cell.Y, cell.Width * 0.56f, cell.Height),
                Theme.ValueFont, Math.Min(cell.Height * 0.42f, cell.Width * 0.16f), color, HorizontalAlignment.Right);
        }
    }

    void FuelStrip(ICanvas canvas, RectF r, DashboardState s)
    {
        ClusterPainter.Card(canvas, r, Theme, r.Height * 0.2f);
        var (_, text, color) = Fuel(s);
        if (s[MetricId.FuelLevel] is { } pct && !s.FuelEstimated)
            text = $"{F(pct / 100 * s.Catalog.Profile.FuelTankLitres, "0.0")} L";
        text += s[MetricId.EstimatedRange] is { } range
            ? $"  ·  {F(range, "0")} km"
            : $"  ·  trip {F(s.Snapshot.Trip.DistanceKm, "0.0")} km";
        var fs = r.Height * 0.24f;
        GaugePainter.Text(canvas, "FUEL", new RectF(r.X + r.Height * 0.3f, r.Y, r.Width * 0.2f, r.Height), Theme.LabelFont, fs * 0.8f, Theme.TextSecondary, HorizontalAlignment.Left);
        var barX = r.X + r.Width * 0.2f;
        var barW = r.Width * 0.3f;
        var level = s[MetricId.FuelLevel];
        ClusterPainter.Bar(canvas, new RectF(barX, r.Center.Y - r.Height * 0.07f, barW, r.Height * 0.14f), level / 100, Theme.AccentStart, Theme.ClusterMid, Theme);
        GaugePainter.Text(canvas, text, new RectF(barX + barW, r.Y, r.Right - barX - barW - r.Height * 0.3f, r.Height), Theme.ValueFont, fs, color, HorizontalAlignment.Right);
    }

    (string, string, Color) Coolant(DashboardState s)
    {
        var v = s[MetricId.CoolantTemperature];
        var level = s.Catalog[MetricId.CoolantTemperature].Evaluate(v);
        return ("COOLANT", v is { } c ? $"{F(c, "0")}°C" : "—",
            level is MetricLevel.Warning or MetricLevel.Danger ? Theme.ForLevel(level) : Theme.TextPrimary);
    }

    (string, string, Color) Economy(DashboardState s)
    {
        if (s[MetricId.InstantEconomy] is { } e)
            return ("KM/L", F(e, "0.0"), Theme.AccentEnd);
        return ("KM/L · TRIP", s.Snapshot.Trip.AverageEconomy is { } a ? F(a, "0.0") : "—", Theme.TextPrimary);
    }

    (string, string, Color) Fuel(DashboardState s)
    {
        var f = s[MetricId.FuelLevel];
        var low = f is { } fl && fl <= s.Catalog.Profile.LowFuelWarnPercent;
        var text = f is { } v ? $"{(s.FuelEstimated ? "≈" : "")}{F(v, "0")}%" : "—";
        return ("FUEL", text, low ? Theme.Danger : Theme.TextPrimary);
    }

    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
}
