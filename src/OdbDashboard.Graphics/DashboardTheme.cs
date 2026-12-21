using Microsoft.Maui.Graphics;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Graphics;

/// <summary>How a round gauge is drawn.</summary>
public enum GaugeFace
{
    /// <summary>Needle, numbered scale, gradient arc.</summary>
    Classic,
    /// <summary>Huge number, thick arc, no needle and no scale numbers — the easiest to read at a glance.</summary>
    Digital
}

/// <summary>The dashboard looks the driver can pick.</summary>
public enum DashboardStyle
{
    /// <summary>Calm cyan → violet on deep navy (the original look).</summary>
    Chill,
    /// <summary>Orange → red on near-black, warm and punchy.</summary>
    Sport,
    /// <summary>Race-display yellow / lime on pure black, LED-segment dials, crisp (little glow).</summary>
    Track,
    /// <summary>Neon cyan → magenta on purple-black, heavy glow.</summary>
    Vibrant,
    /// <summary>Classic-car instruments: cream and brass on dark leather brown, serif numerals, red needle.</summary>
    Vintage,
    /// <summary>80s amber LCD: seven-segment digits, segmented arcs, warm glow.</summary>
    Retro,
    /// <summary>Its own layout: tall glowing edge arcs, a perspective road with a car, big neon speed.</summary>
    Neon
}

/// <summary>
/// Colours and fonts for every dashboard surface (phone, tablet, Android Auto). Dark by design: it is
/// read at night, at a glance, in a car — low glare, high contrast, colour reserved for meaning.
/// </summary>
public sealed record DashboardTheme
{
    public Color Background { get; init; } = Color.FromArgb("#07090D");
    public Color BackgroundGlow { get; init; } = Color.FromArgb("#0F1A24");
    public Color Panel { get; init; } = Color.FromArgb("#0E131A");
    public Color PanelBorder { get; init; } = Color.FromArgb("#1B2430");
    public Color Track { get; init; } = Color.FromArgb("#1A222C");
    public Color Tick { get; init; } = Color.FromArgb("#3A4654");
    public Color TickMajor { get; init; } = Color.FromArgb("#8C9AAB");

    public Color TextPrimary { get; init; } = Color.FromArgb("#F2F5F8");
    public Color TextSecondary { get; init; } = Color.FromArgb("#93A1B2");
    public Color TextMuted { get; init; } = Color.FromArgb("#5B6878");

    /// <summary>Normal state — cool cyan to teal.</summary>
    public Color AccentStart { get; init; } = Color.FromArgb("#00C2FF");
    public Color AccentEnd { get; init; } = Color.FromArgb("#2EF2C5");

    /// <summary>Cluster dials: the gradient's middle and end, the dial face and the needle.</summary>
    public Color ClusterMid { get; init; } = Color.FromArgb("#4C7DFF");
    public Color ClusterEnd { get; init; } = Color.FromArgb("#9B6BFF");
    public Color DialFace { get; init; } = Color.FromArgb("#0B1016");
    public Color Needle { get; init; } = Color.FromArgb("#FF4D6A");

    public DashboardStyle Style { get; init; } = DashboardStyle.Chill;

    public GaugeFace Face { get; init; } = GaugeFace.Classic;

    /// <summary>Dial value arc drawn as separate LED-style segments instead of one smooth sweep.</summary>
    public bool SegmentedArcs { get; init; }

    /// <summary>Glow multiplier for arc heads and needles (0 = none, 1 = normal).</summary>
    public float Glow { get; init; } = 1f;

    /// <summary>Big dial numbers in the light display weight (calm) instead of bold.</summary>
    public bool LightDialNumbers { get; init; }

    public Color Warning { get; init; } = Color.FromArgb("#FFB020");
    public Color Danger { get; init; } = Color.FromArgb("#FF3B4E");
    public Color Ok { get; init; } = Color.FromArgb("#2EE59D");

    public Font LabelFont { get; init; } = new("Inter", 600, FontStyleType.Normal);
    public Font BodyFont { get; init; } = new("Inter", 500, FontStyleType.Normal);
    public Font ValueFont { get; init; } = new("Inter Display", 700, FontStyleType.Normal);
    public Font ValueLightFont { get; init; } = new("Inter Display", 300, FontStyleType.Normal);

    /// <summary>
    /// Digital-style font for the big dial numbers (Sport and Track), drawn with every digit in a
    /// cell of the same width so a changing number never shifts sideways. Null = <see cref="ValueFont"/>.
    /// </summary>
    public Font? DigitFont { get; init; }

    /// <summary>Font registry only (platform font names): the serif face for <see cref="DashboardStyle.Vintage"/>.</summary>
    public Font? SerifFont { get; init; }

    /// <summary>Font registry only: the seven-segment LCD face for <see cref="DashboardStyle.Retro"/>.</summary>
    public Font? LcdFont { get; init; }

    public Color ForLevel(MetricLevel level) => level switch
    {
        MetricLevel.Warning => Warning,
        MetricLevel.Danger => Danger,
        MetricLevel.Unknown => TextMuted,
        _ => AccentEnd
    };

    /// <summary>The accent gradient at position t (0..1).</summary>
    public Color Accent(double t) => Lerp(AccentStart, AccentEnd, t);

    public static Color Lerp(Color a, Color b, double t)
    {
        var f = (float)Math.Clamp(t, 0, 1);
        return new Color(
            a.Red + (b.Red - a.Red) * f,
            a.Green + (b.Green - a.Green) * f,
            a.Blue + (b.Blue - a.Blue) * f,
            a.Alpha + (b.Alpha - a.Alpha) * f);
    }

    public static DashboardTheme Default { get; } = new();

    /// <summary>The preset for a style. Fonts are kept from <paramref name="fonts"/> (platform font names).</summary>
    public static DashboardTheme ForStyle(DashboardStyle style, DashboardTheme? fonts = null)
    {
        var f = fonts ?? Default;
        var t = style switch
        {
            DashboardStyle.Sport => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#0A0606"), BackgroundGlow = Color.FromArgb("#1C0C08"),
                Panel = Color.FromArgb("#140D0C"), PanelBorder = Color.FromArgb("#2E1B18"),
                Track = Color.FromArgb("#251917"), Tick = Color.FromArgb("#4A3430"), TickMajor = Color.FromArgb("#B49A92"),
                TextSecondary = Color.FromArgb("#B3A19B"), TextMuted = Color.FromArgb("#73625D"),
                AccentStart = Color.FromArgb("#FF8A00"), AccentEnd = Color.FromArgb("#FFC44D"),
                ClusterMid = Color.FromArgb("#FF5A1F"), ClusterEnd = Color.FromArgb("#FF2340"),
                DialFace = Color.FromArgb("#0F0908"), Needle = Color.FromArgb("#FFFFFF"),
                Glow = 1.2f
            },
            DashboardStyle.Track => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#000000"), BackgroundGlow = Color.FromArgb("#0A0A0A"),
                Panel = Color.FromArgb("#0B0B0B"), PanelBorder = Color.FromArgb("#2A2A2A"),
                Track = Color.FromArgb("#1A1A1A"), Tick = Color.FromArgb("#444444"), TickMajor = Color.FromArgb("#C8C8C8"),
                TextSecondary = Color.FromArgb("#A8A8A8"), TextMuted = Color.FromArgb("#6E6E6E"),
                AccentStart = Color.FromArgb("#FFE600"), AccentEnd = Color.FromArgb("#B6FF00"),
                ClusterMid = Color.FromArgb("#FFC800"), ClusterEnd = Color.FromArgb("#FF7A00"),
                DialFace = Color.FromArgb("#050505"), Needle = Color.FromArgb("#FFE600"),
                SegmentedArcs = true, Glow = 0.35f
            },
            DashboardStyle.Vibrant => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#0B0820"), BackgroundGlow = Color.FromArgb("#1A1240"),
                Panel = Color.FromArgb("#140F33"), PanelBorder = Color.FromArgb("#2E2468"),
                Track = Color.FromArgb("#1F1848"), Tick = Color.FromArgb("#40357A"), TickMajor = Color.FromArgb("#A79BE0"),
                TextSecondary = Color.FromArgb("#A9A0D6"), TextMuted = Color.FromArgb("#6E64A0"),
                AccentStart = Color.FromArgb("#00E5FF"), AccentEnd = Color.FromArgb("#FF3EC8"),
                ClusterMid = Color.FromArgb("#7C4DFF"), ClusterEnd = Color.FromArgb("#FF3EC8"),
                DialFace = Color.FromArgb("#0E0A27"), Needle = Color.FromArgb("#00E5FF"),
                Glow = 1.7f
            },
            DashboardStyle.Vintage => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#120D08"), BackgroundGlow = Color.FromArgb("#22180F"),
                Panel = Color.FromArgb("#1A130C"), PanelBorder = Color.FromArgb("#3B2C1A"),
                Track = Color.FromArgb("#2A2015"), Tick = Color.FromArgb("#5C4A33"), TickMajor = Color.FromArgb("#E6D3A8"),
                TextPrimary = Color.FromArgb("#F3E7CB"), TextSecondary = Color.FromArgb("#C7B38A"), TextMuted = Color.FromArgb("#8A7756"),
                AccentStart = Color.FromArgb("#C9A35A"), AccentEnd = Color.FromArgb("#F0D58C"),
                ClusterMid = Color.FromArgb("#B8862B"), ClusterEnd = Color.FromArgb("#D2551F"),
                DialFace = Color.FromArgb("#17110A"), Needle = Color.FromArgb("#E0482B"),
                Glow = 0.4f
            },
            DashboardStyle.Retro => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#0A0600"), BackgroundGlow = Color.FromArgb("#1A1000"),
                Panel = Color.FromArgb("#130C01"), PanelBorder = Color.FromArgb("#3A2606"),
                Track = Color.FromArgb("#2A1A04"), Tick = Color.FromArgb("#5A3B0A"), TickMajor = Color.FromArgb("#FFB347"),
                TextPrimary = Color.FromArgb("#FFD58A"), TextSecondary = Color.FromArgb("#C98F2E"), TextMuted = Color.FromArgb("#7A5518"),
                AccentStart = Color.FromArgb("#FFB000"), AccentEnd = Color.FromArgb("#FFD000"),
                ClusterMid = Color.FromArgb("#FF9500"), ClusterEnd = Color.FromArgb("#FF5E00"),
                DialFace = Color.FromArgb("#0D0800"), Needle = Color.FromArgb("#FFC400"),
                SegmentedArcs = true, Glow = 0.9f
            },
            DashboardStyle.Neon => new DashboardTheme
            {
                Style = style,
                Background = Color.FromArgb("#050816"), BackgroundGlow = Color.FromArgb("#0E1838"),
                Panel = Color.FromArgb("#0B1230"), PanelBorder = Color.FromArgb("#1E2A5A"),
                Track = Color.FromArgb("#141C3D"), Tick = Color.FromArgb("#2E3A70"), TickMajor = Color.FromArgb("#9FB2FF"),
                TextSecondary = Color.FromArgb("#9AA6D6"), TextMuted = Color.FromArgb("#5D6799"),
                AccentStart = Color.FromArgb("#21E6FF"), AccentEnd = Color.FromArgb("#3DFF8A"),
                ClusterMid = Color.FromArgb("#9B5CFF"), ClusterEnd = Color.FromArgb("#FF3EC8"),
                DialFace = Color.FromArgb("#070B1F"), Needle = Color.FromArgb("#21E6FF"),
                Glow = 1.3f
            },
            _ => new DashboardTheme { Style = DashboardStyle.Chill, LightDialNumbers = true }
        };
        return t with
        {
            LabelFont = f.LabelFont, BodyFont = f.BodyFont,
            // Vintage sets its big numbers in serif; everything else keeps the display face.
            ValueFont = style == DashboardStyle.Vintage && f.SerifFont is { } serif ? serif : f.ValueFont,
            ValueLightFont = style == DashboardStyle.Vintage && f.SerifFont is { } serifLight ? serifLight : f.ValueLightFont,
            DigitFont = style switch
            {
                DashboardStyle.Sport or DashboardStyle.Track or DashboardStyle.Neon => f.DigitFont,
                DashboardStyle.Retro => f.LcdFont ?? f.DigitFont,
                DashboardStyle.Vintage => f.SerifFont,
                _ => null
            },
            SerifFont = f.SerifFont,
            LcdFont = f.LcdFont
        };
    }
}
