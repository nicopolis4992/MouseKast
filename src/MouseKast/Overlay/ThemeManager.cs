using System.Windows;
using System.Windows.Media;

namespace MouseKast.Overlay;

/// <summary>Aplica los colores y tamaños de los ajustes a los recursos del panel (se actualiza en vivo).</summary>
public static class ThemeManager
{
    public static Color Parse(string hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex.StartsWith('#') ? hex : "#" + hex); }
        catch { return fallback; }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color MouseColor(AppSettings s, Input.MouseAction a) => a switch
    {
        Input.MouseAction.Left => Parse(s.MouseLeftColor, Colors.DeepSkyBlue),
        Input.MouseAction.Right => Parse(s.MouseRightColor, Colors.Coral),
        Input.MouseAction.Middle => Parse(s.MouseMiddleColor, Colors.LightGreen),
        _ => Parse(s.AccentColor, Colors.Gold),
    };

    public static void Apply(AppSettings s)
    {
        var r = Application.Current.Resources;
        var key = Parse(s.KeyColor, Color.FromRgb(0x3A, 0x3D, 0x44));
        var text = Parse(s.KeyTextColor, Colors.White);
        var panel = Parse(s.PanelColor, Color.FromRgb(0x18, 0x1A, 0x1F));
        var accent = Parse(s.AccentColor, Color.FromRgb(0xFF, 0xC2, 0x47));

        r["KeyBackgroundBrush"] = Brush(key);
        r["KeyBorderBrush"] = Brush(Mix(key, Colors.White, 0.25));
        r["KeyTextBrush"] = Brush(text);
        r["TextChipBrush"] = Brush(Mix(key, Colors.Black, 0.25));
        r["PanelBackgroundBrush"] = Brush(WithAlpha(panel, s.PanelOpacity));
        r["PendingBackgroundBrush"] = Brush(WithAlpha(panel, s.PanelOpacity * 0.75));
        r["AccentBrush"] = Brush(accent);
        r["PlusBrush"] = Brush(Mix(text, panel, 0.4));
        r["MouseOutlineBrush"] = Brush(Mix(key, Colors.White, 0.45));
        r["MouseLeftBrush"] = Brush(MouseColor(s, Input.MouseAction.Left));
        r["MouseRightBrush"] = Brush(MouseColor(s, Input.MouseAction.Right));
        r["MouseMiddleBrush"] = Brush(MouseColor(s, Input.MouseAction.Middle));

        r["KeyFontSize"] = s.FontSize;
        r["MouseGlyphHeight"] = s.FontSize * 1.75;
        r["LiveMouseHeight"] = s.FontSize * 2.4;
        r["EntryCornerRadius"] = new CornerRadius(s.CornerRadius);
        r["KeyCornerRadius"] = new CornerRadius(s.CornerRadius * 0.6);
    }
}
