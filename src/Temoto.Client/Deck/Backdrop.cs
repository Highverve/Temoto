using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Temoto.Client.Theme;

namespace Temoto.Client.Deck;

/// <summary>
/// The moving picture behind the deck, in the theme's colors. A control of its own, so its frames don't make
/// the deck draw again.
/// </summary>
public sealed class Backdrop : Control
{
    private const double FadeMs = 400;
    private const int FrameMs = 33;

    private sealed record Scene(Palette Palette, int Angle);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _frames = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameMs) };
    private readonly Dictionary<(Color, bool), ImmutableGradientStop[]> _stops = [];
    private Scene _scene;
    private Scene? _before;
    private long _sceneAt = -10_000;
    private double _seconds = 40; // where the pictures are in their course; only goes on while running
    private long _lastFrame;

    public Backdrop(Palette palette)
    {
        _scene = new(palette, 0);
        ClipToBounds = true;
        IsHitTestVisible = false;
        _frames.Tick += (_, _) => Frame();
    }

    /// <summary>Whether it moves: off while it's covered or the app is away.</summary>
    public bool IsRunning
    {
        get;
        set
        {
            field = value;
            Restart();
        }
    }

    public void SetPalette(Palette palette) => Show(_scene with { Palette = palette });

    public int Angle { set => Show(_scene with { Angle = value }); }

    private void Show(Scene scene)
    {
        if (scene == _scene)
            return;
        (_before, _scene, _sceneAt) = (_scene, scene, _clock.ElapsedMilliseconds);
        Restart();
        InvalidateVisual();
    }

    private bool IsFading => _clock.ElapsedMilliseconds - _sceneAt < FadeMs;

    private void Restart()
    {
        _lastFrame = _clock.ElapsedMilliseconds;
        _frames.IsEnabled = IsFading || (IsRunning && _scene.Palette.Backdrop != BackdropKind.None);
    }

    private void Frame()
    {
        var now = _clock.ElapsedMilliseconds;
        if (IsRunning)
            _seconds += Math.Min(now - _lastFrame, 100) / 1000.0;
        _lastFrame = now;
        if (!IsFading)
        {
            _before = null;
            _frames.IsEnabled = IsRunning && _scene.Palette.Backdrop != BackdropKind.None;
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_before is { } before)
            Draw(context, before);
        using (context.PushOpacity(_before is null ? 1 : Math.Clamp((_clock.ElapsedMilliseconds - _sceneAt) / FadeMs, 0, 1)))
            Draw(context, _scene);
    }

    private void Draw(DrawingContext context, Scene scene)
    {
        context.FillRectangle(new ImmutableSolidColorBrush(scene.Palette.Background), new Rect(Bounds.Size));
        if (scene.Palette.Backdrop == BackdropKind.None || Bounds.Width <= 0)
            return;
        var size = Turn.Canvas(Bounds.Size, scene.Angle);
        using (context.PushTransform(Turn.ToWindow(Bounds.Size, scene.Angle)))
        {
            switch (scene.Palette.Backdrop)
            {
                case BackdropKind.Bokeh:
                    DrawBokeh(context, size, scene.Palette);
                    break;
                case BackdropKind.Aurora:
                    DrawAurora(context, size, scene.Palette);
                    break;
                case BackdropKind.Temoto:
                    DrawTemoto(context, size, scene.Palette);
                    break;
            }
        }
    }

    // ---- Bokeh: lights out of focus, drifting up ----

    private void DrawBokeh(DrawingContext context, Size size, Palette palette)
    {
        var scale = Math.Sqrt(size.Width * size.Height) / 600;
        Glow(context, new Point(size.Width * 0.2, size.Height * 0.85), size.Width * 0.7, size.Height * 0.5, Shifted(palette, -25), 0.22);
        Glow(context, new Point(size.Width * 0.85, size.Height * 0.15), size.Width * 0.6, size.Height * 0.45, Shifted(palette, 30), 0.18);
        for (var i = 0; i < 20; i++)
        {
            var depth = Chance(i, 1); // 0 far and small, 1 near and large
            var radius = (16 + 58 * depth) * scale;
            var course = Chance(i, 2) + _seconds * (0.006 + 0.010 * depth);
            var y = size.Height + radius - (course - Math.Floor(course)) * (size.Height + 2 * radius);
            var x = size.Width * Chance(i, 3 + (int)Math.Floor(course) * 7) + Math.Sin(_seconds * 0.22 + i * 1.7) * 26 * scale;
            var breath = 0.5 + 0.5 * Math.Sin(_seconds * (0.35 + 0.3 * Chance(i, 4)) + i * 2.1);
            var color = Shifted(palette, (Chance(i, 5) - 0.5) * 64);
            context.DrawEllipse(Radial(color, isDisc: true, (0.16 + 0.30 * breath) * (1.15 - 0.55 * depth)), null, new Point(x, y), radius, radius);
        }
    }

    // ---- Aurora: curtains of light along slow waves, under a few stars ----

    private void DrawAurora(DrawingContext context, Size size, Palette palette)
    {
        if (palette.IsDark)
        {
            for (var i = 0; i < 46; i++)
            {
                var twinkle = 0.25 + 0.55 * Math.Pow(0.5 + 0.5 * Math.Sin(_seconds * (0.6 + Chance(i, 1)) + i * 3), 2);
                var radius = 0.6 + 0.8 * Chance(i, 2);
                context.DrawEllipse(new ImmutableSolidColorBrush(Colors.White, twinkle), null,
                    new Point(size.Width * Chance(i, 3), size.Height * Chance(i, 4)), radius, radius);
            }
        }
        const int rays = 9;
        for (var band = 0; band < 3; band++)
        {
            var color = Shifted(palette, band switch { 0 => 0, 1 => 28, _ => 62 });
            var pace = _seconds * (0.16 + 0.05 * band);
            for (var i = 0; i < rays; i++)
            {
                var along = i / (rays - 1.0);
                var wave = Math.Sin(along * 4.2 + pace + band * 2.1) * 0.10 + Math.Sin(along * 7.7 - pace * 1.6 + band) * 0.045;
                var shimmer = 0.5 + 0.5 * Math.Sin(along * 9 + _seconds * 0.55 + band * 1.9) * Math.Sin(_seconds * 0.23 + i + band);
                var center = new Point(size.Width * (along * 1.2 - 0.1 + 0.03 * Math.Sin(pace * 1.3 + i)), size.Height * (0.24 + 0.27 * band + wave));
                Glow(context, center, size.Width * 0.17, size.Height * (0.17 + 0.10 * shimmer), color, 0.20 + 0.34 * shimmer);
            }
        }
    }

    // ---- Temoto: the icon's ring and dot, many and small, rising slowly ----

    private void DrawTemoto(DrawingContext context, Size size, Palette palette)
    {
        Glow(context, new Point(size.Width * 0.25, size.Height), size.Width * 0.8, size.Height * 0.45, Shifted(palette, 0), 0.16);
        Glow(context, new Point(size.Width * (0.7 + 0.15 * Math.Sin(_seconds * 0.08)), size.Height * 0.1), size.Width * 0.7, size.Height * 0.4, Shifted(palette, 25), 0.10);
        var scale = Math.Sqrt(size.Width * size.Height) / 600;
        const int count = 34;
        for (var i = 0; i < count; i++)
        {
            var depth = Chance(i, 1); // 0 far, small and slow; 1 near
            var half = (8 + 15 * depth) * scale;
            var course = Chance(i, 2) + _seconds * (0.008 + 0.014 * depth);
            var turn = (int)Math.Floor(course);
            var y = size.Height + 2 * half - (course - turn) * (size.Height + 4 * half);
            // Each has a lane of its own, so they don't bunch up, and sways within it.
            var lane = (i * 0.618 + turn * 0.37) % 1;
            var x = size.Width * lane + Math.Sin(_seconds * 0.35 + i * 1.7) * 12 * scale;
            var tilt = Math.Sin(_seconds * 0.28 + i * 2.3) * 0.22;
            var alpha = 0.22 + 0.38 * depth;
            using (context.PushTransform(Matrix.CreateScale(half / 29, half / 29) * Matrix.CreateRotation(tilt) * Matrix.CreateTranslation(x, y)))
            {
                context.DrawGeometry(new ImmutableSolidColorBrush(Palette.Mix(palette.Muted, palette.Accent, 0.25), alpha), null, Ring);
                context.DrawRectangle(new ImmutableSolidColorBrush(palette.Accent, Math.Min(1, alpha * 1.5)), null, new Rect(-5.5, -13.5, 11, 27), 5.5, 5.5);
            }
        }
    }

    /// <summary>The icon's brushed ring, 29 from its middle: thick where the brush landed, thinning as it goes round. The same as in design/icons/make-icons.py.</summary>
    private static readonly StreamGeometry Ring = MakeRing();

    private static StreamGeometry MakeRing()
    {
        const double from = -62 * Math.PI / 180, sweep = 322 * Math.PI / 180, power = 4.6, radius = 29;
        const int steps = 60;
        var inner = new Point[steps + 1];
        Point start = default;
        var geometry = new StreamGeometry();
        using var pen = geometry.Open();
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            var angle = from - sweep * t;
            var width = 11 - 8.5 * Math.Pow(t, 1.3) + 2 * Math.Sin(2 * Math.PI * t) * (1 - t);
            var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
            var ring = radius / Math.Pow(Math.Pow(Math.Abs(cos), power) + Math.Pow(Math.Abs(sin), power), 1 / power);
            var outer = new Point(cos * (ring + width / 2), sin * (ring + width / 2));
            inner[i] = new Point(cos * (ring - width / 2), sin * (ring - width / 2));
            if (i == 0)
                pen.BeginFigure(start = outer, isFilled: true);
            else
                pen.LineTo(outer);
        }
        for (var i = steps; i >= 0; i--)
            pen.LineTo(inner[i]);
        var cap = ((Vector)(start - inner[0])).Length / 2;
        pen.ArcTo(start, new Size(cap, cap), 0, false, SweepDirection.CounterClockwise);
        pen.EndFigure(isClosed: true);
        return geometry;
    }

    // ---- Paint ----

    private void Glow(DrawingContext context, Point center, double radiusX, double radiusY, Color color, double opacity) =>
        context.DrawEllipse(Radial(color, isDisc: false, opacity), null, center, radiusX, radiusY);

    private ImmutableRadialGradientBrush Radial(Color color, bool isDisc, double opacity)
    {
        if (!_stops.TryGetValue((color, isDisc), out var stops))
        {
            if (_stops.Count > 200)
                _stops.Clear();
            // A disc is flat with a brighter rim, as a lens draws it; a glow dies away softly.
            (double At, double Alpha)[] shape = isDisc
                ? [(0, 0.5), (0.75, 0.6), (0.92, 1), (1, 0)]
                : [(0, 1), (0.25, 0.82), (0.5, 0.45), (0.75, 0.14), (1, 0)];
            _stops[(color, isDisc)] = stops = [.. shape.Select(s => new ImmutableGradientStop(s.At, new Color((byte)(255 * s.Alpha), color.R, color.G, color.B)))];
        }
        return new ImmutableRadialGradientBrush(stops, opacity, radiusX: RelativeScalar.Middle, radiusY: RelativeScalar.Middle);
    }

    /// <summary>The accent with its hue moved, as light on this background.</summary>
    private static Color Shifted(Palette palette, double degrees)
    {
        var accent = palette.Accent.ToHsl();
        return new HslColor(1, (Math.Round(accent.H + degrees) + 720) % 360, Math.Min(accent.S, 0.85), palette.IsDark ? 0.58 : 0.64).ToRgb();
    }

    /// <summary>From 0 to 1, always the same for the same numbers.</summary>
    private static double Chance(int a, int b)
    {
        var x = (uint)(a * 374761393 + b * 668265263);
        x = (x ^ (x >> 13)) * 1274126177;
        return ((x ^ (x >> 16)) & 0xFFFFFF) / (double)0x1000000;
    }
}
