using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;

namespace Velora.Core;

public sealed record ThemePalette(
    string Name,
    string DisplayName,
    string BgHex,
    string SurfaceHex,
    string AccentAHex,
    string AccentBHex,
    string TextPrimaryHex,
    string TextMutedHex,
    string BorderHex,
    bool IsLight = false)
{
    public MediaColor Bg => Parse(BgHex);
    public MediaColor Surface => Parse(SurfaceHex);
    public MediaColor AccentA => Parse(AccentAHex);
    public MediaColor AccentB => Parse(AccentBHex);
    public MediaColor TextPrimary => Parse(TextPrimaryHex);
    public MediaColor TextMuted => Parse(TextMutedHex);
    public MediaColor Border => Parse(BorderHex);
    public MediaColor OnAccent => RelativeLuminance(AccentA) > 0.45 ? MediaColor.FromRgb(18, 20, 26) : Colors.White;

    public SolidColorBrush BgBrush => Freeze(new SolidColorBrush(Bg));
    public SolidColorBrush SurfaceBrush => Freeze(new SolidColorBrush(Surface));
    public SolidColorBrush AccentABrush => Freeze(new SolidColorBrush(AccentA));
    public SolidColorBrush AccentBBrush => Freeze(new SolidColorBrush(AccentB));
    public SolidColorBrush TextPrimaryBrush => Freeze(new SolidColorBrush(TextPrimary));
    public SolidColorBrush TextMutedBrush => Freeze(new SolidColorBrush(TextMuted));
    public SolidColorBrush BorderBrush => Freeze(new SolidColorBrush(Border));
    public SolidColorBrush OnAccentBrush => Freeze(new SolidColorBrush(OnAccent));

    public LinearGradientBrush AccentGradient()
    {
        var g = new LinearGradientBrush(AccentA, AccentB, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        g.Freeze();
        return g;
    }

    public static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    public static MediaColor Parse(string hex, MediaColor? fallback = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback ?? MediaColor.FromRgb(26, 26, 34);
            var obj = System.Windows.Media.ColorConverter.ConvertFromString(hex.Trim());
            if (obj is MediaColor c) return c;
        }
        catch { }
        return fallback ?? MediaColor.FromRgb(26, 26, 34);
    }

    public static string ToHex(MediaColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static double RelativeLuminance(MediaColor c)
    {
        static double Ch(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    public static MediaColor Mix(MediaColor a, MediaColor b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return MediaColor.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static MediaColor WithAlpha(MediaColor c, byte a) => MediaColor.FromArgb(a, c.R, c.G, c.B);
}

public static class Themes
{
    public static readonly IReadOnlyList<ThemePalette> All = new[]
    {
        new ThemePalette("Midnight", "Midnight", "#14182B", "#1B2440", "#A878FF", "#6B8CFF", "#EEF1FA", "#8089A8", "#2B3354"),
        new ThemePalette("Aurora",   "Aurora",   "#0E1C1A", "#132623", "#38E0C8", "#3BD17A", "#E7FBF5", "#6F9B92", "#1F3B36"),
        new ThemePalette("Sunset",   "Sunset",   "#2B1026", "#3D1836", "#FFB36B", "#FF6F9C", "#FFEAF5", "#C794B6", "#5F2C55"),
        new ThemePalette("Ocean",    "Ocean",    "#0D1C2E", "#13283F", "#36C5E0", "#4A86FF", "#E6F3FF", "#7C97B4", "#21384F"),
        new ThemePalette("Gold",     "Black · Gold", "#161614", "#201F1C", "#FFD63A", "#F5A91A", "#F4F2EC", "#8C8A80", "#33322C"),
        new ThemePalette("Teal",     "Black · Teal", "#121616", "#1C2120", "#2EE6CE", "#14BCD0", "#ECF3F2", "#849090", "#2A302F"),
        new ThemePalette("Cherry",   "Cherry",   "#280E14", "#3B151D", "#FF6B7A", "#FF4D6D", "#FFE9ED", "#C792A0", "#5A2530"),
        new ThemePalette("Carbon",   "Carbon",   "#161618", "#202023", "#FFB454", "#FF8A3D", "#F2F1F4", "#8C8C93", "#303035"),
        new ThemePalette("Mono",     "Mono",     "#15171B", "#21242B", "#EEF1F5", "#9BA3B2", "#F4F6F9", "#8A909A", "#2F343D"),
        new ThemePalette("Paper",    "Paper",    "#EEF1F5", "#FBFCFD", "#0FB890", "#16C8A0", "#1A1C21", "#6B7280", "#D3D9E2", IsLight: true),
    };

    public static ThemePalette Resolve(AppConfig cfg)
    {
        if (string.Equals(cfg.ThemeName, "Custom", StringComparison.OrdinalIgnoreCase))
            return BuildCustom(cfg.CustomBg, cfg.CustomAccent);

        return All.FirstOrDefault(t => string.Equals(t.Name, cfg.ThemeName, StringComparison.OrdinalIgnoreCase))
               ?? All[0];
    }

    public static ThemePalette BuildCustom(string bgHex, string accentHex)
    {
        var bg = ThemePalette.Parse(bgHex, MediaColor.FromRgb(20, 24, 43));
        var ac = ThemePalette.Parse(accentHex, MediaColor.FromRgb(168, 120, 255));
        bool isLight = ThemePalette.RelativeLuminance(bg) > 0.48;
        var surface = isLight
            ? ThemePalette.Mix(bg, Colors.White, 0.55)
            : ThemePalette.Mix(bg, Colors.White, 0.08);
        var border = isLight
            ? ThemePalette.Mix(bg, Colors.Black, 0.14)
            : ThemePalette.Mix(bg, Colors.White, 0.18);
        var accentB = ThemePalette.Mix(ac, isLight ? Colors.Black : Colors.White, 0.18);
        var txt = isLight ? MediaColor.FromRgb(24, 26, 32) : MediaColor.FromRgb(242, 244, 250);
        var muted = isLight ? MediaColor.FromRgb(100, 108, 122) : ThemePalette.Mix(txt, bg, 0.45);
        return new ThemePalette(
            "Custom", "Custom",
            ThemePalette.ToHex(bg),
            ThemePalette.ToHex(surface),
            ThemePalette.ToHex(ac),
            ThemePalette.ToHex(accentB),
            ThemePalette.ToHex(txt),
            ThemePalette.ToHex(muted),
            ThemePalette.ToHex(border),
            isLight);
    }
}
