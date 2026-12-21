using Microsoft.Maui.Graphics;

namespace OdbDashboard.Graphics;

public static class StatusBarPainter
{
    public static void Draw(ICanvas canvas, RectF rect, DashboardState s, DashboardTheme theme)
    {
        var h = rect.Height;
        var pad = h * 0.45f;
        var text = h * 0.36f;
        var compact = rect.Width < h * 22;   // phone portrait: drop the name and adapter details

        // Vehicle name
        if (!compact)
            GaugePainter.Text(canvas, s.Catalog.Profile.DisplayName.ToUpperInvariant(), new RectF(rect.X + pad, rect.Y, rect.Width * 0.3f, h),
                theme.LabelFont, text, theme.TextSecondary, HorizontalAlignment.Left);

        // Link pill (centre)
        var (label, color) = s.Link switch
        {
            LinkState.Live => ("LIVE", theme.Ok),
            LinkState.Demo => ("DEMO", theme.Warning),
            LinkState.Connecting => ("CONNECTING", theme.AccentStart),
            LinkState.Lost => ("SIGNAL LOST", theme.Danger),
            _ => ("OFFLINE", theme.TextMuted)
        };
        var detail = compact ? null : string.Join("  ·  ", new[] { s.AdapterName, s.ProtocolLabel }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var pillText = string.IsNullOrEmpty(detail) ? label : $"{label}   {detail}";
        var pillW = canvas.GetStringSize(pillText, theme.LabelFont, text * 0.9f).Width + h * 1.4f;
        var pillX = compact ? rect.X + pad : rect.Center.X - pillW / 2;
        var pill = new RectF(pillX, rect.Y + h * 0.18f, pillW, h * 0.64f);
        canvas.FillColor = color.WithAlpha(0.12f);
        canvas.FillRoundedRectangle(pill, pill.Height / 2);
        canvas.SetShadow(SizeF.Zero, h * 0.3f, color);
        canvas.FillColor = color;
        canvas.FillCircle(pill.X + pill.Height * 0.55f, pill.Center.Y, pill.Height * 0.16f);
        canvas.SetShadow(SizeF.Zero, 0, null);
        GaugePainter.Text(canvas, pillText, new RectF(pill.X + pill.Height * 0.95f, pill.Y, pill.Width - pill.Height, pill.Height),
            theme.LabelFont, text * 0.9f, theme.TextPrimary, HorizontalAlignment.Left);

        // Right: MIL + clock
        var clock = s.Clock.ToString("HH:mm");
        GaugePainter.Text(canvas, clock, new RectF(rect.Right - pad - h * 2.2f, rect.Y, h * 2.2f, h), theme.ValueFont, text * 1.15f, theme.TextPrimary, HorizontalAlignment.Right);

        var milX = rect.Right - pad - h * 2.6f;
        if (s.MilOn || s.TroubleCodeCount > 0)
        {
            var milText = compact
                ? $"MIL · {Math.Max(1, s.TroubleCodeCount)}"
                : s.TroubleCodeCount > 0 ? $"CHECK ENGINE · {s.TroubleCodeCount}" : "CHECK ENGINE";
            var w = canvas.GetStringSize(milText, theme.LabelFont, text * 0.85f).Width + h * 0.9f;
            var mil = new RectF(milX - w, rect.Y + h * 0.18f, w, h * 0.64f);
            canvas.FillColor = (s.MilOn ? theme.Warning : theme.TextMuted).WithAlpha(0.16f);
            canvas.FillRoundedRectangle(mil, mil.Height / 2);
            GaugePainter.Text(canvas, milText, mil, theme.LabelFont, text * 0.85f, s.MilOn ? theme.Warning : theme.TextSecondary);
        }
        else
        {
            GaugePainter.Text(canvas, compact ? "OK" : "NO FAULTS", new RectF(milX - h * 4, rect.Y, h * 4, h), theme.LabelFont, text * 0.85f, theme.Ok.WithAlpha(0.8f), HorizontalAlignment.Right);
        }

        canvas.StrokeColor = theme.PanelBorder;
        canvas.StrokeSize = 1;
        canvas.DrawLine(rect.X, rect.Bottom - 0.5f, rect.Right, rect.Bottom - 0.5f);
    }
}
