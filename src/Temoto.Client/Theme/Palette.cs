using Avalonia.Media;

namespace Temoto.Client.Theme;

/// <summary>What moves behind the deck.</summary>
public enum BackdropKind { None, Gradient, Bokeh, Aurora, Temoto }

/// <summary>A theme: a tint for the surfaces and its own accent.</summary>
public sealed record ThemePreset(string Name, double Hue, double Tint, Color Accent, bool IsPureBlack = false)
{
    /// <summary>For light, if it isn't the same.</summary>
    public double LightHue { get; init; } = Hue;
}

/// <summary>The colors in use, made from a theme, light or dark, and an accent.</summary>
public sealed record Palette(Color Background, Color Pad, Color Key, Color SpecialKey, Color Text, Color Muted, Color Accent, Color OnAccent)
{
    public bool IsDark { get; init; }
    public BackdropKind Backdrop { get; init; }
    /// <summary>How far the surfaces let what's behind them through, 0 to 1; 0 without a backdrop.</summary>
    public double Glass { get; init; }

    public static IReadOnlyList<ThemePreset> Presets { get; } =
    [
        new("Graphite", 220, 0.07, Color.Parse("#4C8DF6")),
        new("Ocean", 200, 0.45, Color.Parse("#1FB3CC")),
        new("Forest", 150, 0.25, Color.Parse("#3DB56C")),
        new("Grape", 268, 0.30, Color.Parse("#9A6CF0")),
        new("Rose", 338, 0.24, Color.Parse("#EE5F8B")),
        new("Ember", 20, 0.24, Color.Parse("#F2702E")),
        new("Black", 0, 0, Color.Parse("#4C8DF6"), IsPureBlack: true),
        new("Orchid", 262, 0.34, Color.Parse("#E77BD0")),
        new("Polar", 205, 0.42, Color.Parse("#3FDDA0")),
        new("Temoto", 223, 0.40, Color.Parse("#FF7A59")) { LightHue = 38 },
    ];

    public static IReadOnlyList<Color> Accents { get; } =
        [.. new[] { "#4C8DF6", "#1FB3CC", "#3DB56C", "#E8B931", "#F2702E", "#E5484D", "#EE5F8B", "#9A6CF0" }.Select(Color.Parse)];

    public static ThemePreset Preset(string name) => Presets.FirstOrDefault(p => p.Name == name) ?? Presets[0];

    public static Palette Create(ThemePreset preset, bool dark, Color? accent, BackdropKind backdrop = BackdropKind.None, double transparency = 1)
    {
        Color Tone(double lightness, double tint = 1) => new HslColor(1, dark ? preset.Hue : preset.LightHue, preset.Tint * tint, lightness).ToRgb();
        var main = accent ?? preset.Accent;
        var onAccent = Luminance(main) > 0.36 ? Color.Parse("#111111") : Colors.White;
        Palette made = (dark, preset.IsPureBlack) switch
        {
            (true, true) => new(Colors.Black, Tone(0.055), Tone(0.13), Tone(0.075), Tone(0.95), Tone(0.62), main, onAccent),
            (true, false) => new(Tone(0.085), Tone(0.125), Tone(0.215), Tone(0.15), Tone(0.95, 0.5), Tone(0.68, 0.5), main, onAccent),
            _ => new(Tone(0.90), Tone(0.955), Tone(0.995), Tone(0.82), Tone(0.12), Tone(0.38, 0.7), main, onAccent),
        };
        return made with { IsDark = dark, Backdrop = backdrop, Glass = backdrop == BackdropKind.None ? 0 : Math.Clamp(transparency, 0, 1) };
    }

    public static Palette Lerp(Palette a, Palette b, double t) => t >= 1 ? b : new(
        Mix(a.Background, b.Background, t), Mix(a.Pad, b.Pad, t), Mix(a.Key, b.Key, t), Mix(a.SpecialKey, b.SpecialKey, t),
        Mix(a.Text, b.Text, t), Mix(a.Muted, b.Muted, t), Mix(a.Accent, b.Accent, t), Mix(a.OnAccent, b.OnAccent, t))
    {
        IsDark = b.IsDark,
        Backdrop = b.Backdrop,
        Glass = a.Glass + (b.Glass - a.Glass) * t,
    };

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(Mix(a.A, b.A, t), Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));
    private static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

    private static double Luminance(Color c)
    {
        static double Linear(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}
