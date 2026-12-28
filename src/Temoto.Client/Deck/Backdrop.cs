using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Temoto.Client.Theme;

namespace Temoto.Client.Deck;

/// <summary>
/// The moving picture behind the deck, in the theme's colors. A control of its own, so its frames don't make
/// the deck draw again. Whatever is soft is drawn small and stretched: the deck's own frames have this under them,
/// and a phone would otherwise paint it all anew, at full size, for each.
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
        _scene = new(Seen(palette), 0);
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

    public void SetPalette(Palette palette) => Show(_scene with { Palette = Seen(palette) });

    /// <summary>What the deck lets through makes no difference here, so it mustn't start a fade.</summary>
    private static Palette Seen(Palette palette) => palette with { Glass = 0 };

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
        {
            var passed = Math.Min(now - _lastFrame, 100) / 1000.0;
            _seconds += passed;
            foreach (var snake in Snakes)
                snake.Advance(passed);
        }
        _lastFrame = now;
        if (!IsFading)
        {
            _before = null;
            _frames.IsEnabled = IsRunning && _scene.Palette.Backdrop != BackdropKind.None;
        }
        InvalidateVisual();
    }

    private const double SoftScale = 0.6, GlowScale = 0.2;
    private readonly List<Bitmap> _small = [];

    /// <summary>Draws by way of a picture with this many pixels to a DIP.</summary>
    private void Soften(DrawingContext context, Size size, double scale, Action<DrawingContext> draw)
    {
        // A new one each time: the last may still be on its way to the screen, which keeps it for as long as it needs.
        var small = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)));
        using (var into = small.CreateDrawingContext())
        using (into.PushTransform(Matrix.CreateScale(small.Size.Width / size.Width, small.Size.Height / size.Height)))
            draw(into);
        _small.Add(small);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
            context.DrawImage(small, new Rect(size));
    }

    public override void Render(DrawingContext context)
    {
        _small.ForEach(b => b.Dispose());
        _small.Clear();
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
                case BackdropKind.Gradient:
                    Soften(context, size, GlowScale, c => DrawGradient(c, size, scene.Palette));
                    break;
                case BackdropKind.Bokeh:
                    Soften(context, size, SoftScale, c => DrawBokeh(c, size, scene.Palette));
                    break;
                case BackdropKind.Aurora:
                    Soften(context, size, SoftScale, c => DrawAurora(c, size, scene.Palette));
                    break;
                case BackdropKind.Temoto:
                    DrawTemoto(context, size, scene.Palette);
                    break;
            }
        }
    }

    // ---- Gradient: the accent and its neighbors, turning slowly ----

    private void DrawGradient(DrawingContext context, Size size, Palette palette)
    {
        var angle = _seconds * 0.07;
        var reach = new Vector(Math.Cos(angle) * size.Width, Math.Sin(angle) * size.Height) * 0.62;
        var middle = new Point(size.Width / 2, size.Height / 2);
        var drift = 0.5 + 0.12 * Math.Sin(_seconds * 0.19);
        Color Tint(double degrees, double much) => Palette.Mix(palette.Background, Shifted(palette, degrees), much);
        context.FillRectangle(new ImmutableLinearGradientBrush(
            [new(0, Tint(-38, 0.62)), new(drift, Tint(0, 0.24)), new(1, Tint(44, 0.55))],
            startPoint: new RelativePoint(middle - reach, RelativeUnit.Absolute), endPoint: new RelativePoint(middle + reach, RelativeUnit.Absolute)), new Rect(size));
    }

    // ---- Bokeh: lights out of focus, drifting up ----

    private void DrawBokeh(DrawingContext context, Size size, Palette palette)
    {
        var scale = Math.Sqrt(size.Width * size.Height) / 600;
        Glow(context, new Point(size.Width * 0.2, size.Height * 0.85), size.Width * 0.7, size.Height * 0.5, Shifted(palette, -25), 0.22);
        Glow(context, new Point(size.Width * 0.85, size.Height * 0.15), size.Width * 0.6, size.Height * 0.45, Shifted(palette, 30), 0.18);
        for (var i = 0; i < 44; i++)
        {
            var depth = Chance(i, 1); // 0 far and small, 1 near and large
            var radius = (5 + 21 * depth * depth) * scale;
            var course = Chance(i, 2) + _seconds * (0.006 + 0.010 * depth);
            var y = size.Height + radius - (course - Math.Floor(course)) * (size.Height + 2 * radius);
            var x = size.Width * Chance(i, 3 + (int)Math.Floor(course) * 7) + Math.Sin(_seconds * 0.22 + i * 1.7) * 26 * scale;
            var breath = 0.5 + 0.5 * Math.Sin(_seconds * (0.35 + 0.3 * Chance(i, 4)) + i * 2.1);
            var color = Shifted(palette, (Chance(i, 5) - 0.5) * 64);
            context.DrawEllipse(Radial(color, isDisc: true, (0.16 + 0.30 * breath) * (1.15 - 0.55 * depth)), null, new Point(x, y), radius, radius);
        }
    }

    // ---- Aurora: three tall ribbons over each other, waving. A few big shapes, as many small ones are slow on a phone ----

    private void DrawAurora(DrawingContext context, Size size, Palette palette)
    {
        const int ribbons = 3, steps = 20;
        var waves = Math.Clamp(size.Width / size.Height * 9, 5, 12);
        // On its side there's less room to swing in.
        var swing = Math.Min(size.Height, size.Width * 1.5) * 0.085;
        var tall = size.Height * 0.52;
        for (var ribbon = 0; ribbon < ribbons; ribbon++)
        {
            var color = Shifted(palette, ribbon switch { 0 => 105, 1 => 0, _ => 45 });
            var pace = _seconds * (0.24 + 0.06 * ribbon) * (ribbon == 1 ? -1 : 1);
            var top = size.Height * (-0.04 + 0.27 * ribbon);
            Point Edge(int i, double from, double shift)
            {
                var along = i / (double)steps;
                return new Point(size.Width * along, from + swing * (Math.Sin(along * waves + pace + shift) + 0.45 * Math.Sin(along * waves * 1.8 - pace * 1.3 + shift * 2)));
            }
            var geometry = new StreamGeometry();
            using (var pen = geometry.Open())
            {
                pen.BeginFigure(Edge(0, top, ribbon * 2.1), isFilled: true);
                Curve(pen, i => Edge(i, top, ribbon * 2.1));
                pen.LineTo(Edge(steps, top + tall, ribbon * 2.1 + 1.7));
                Curve(pen, i => Edge(steps - i, top + tall, ribbon * 2.1 + 1.7));
                pen.EndFigure(isClosed: true);
            }
            // Faint at its upper edge, fullest low down, then quickly gone.
            Color Light(double alpha) => new((byte)(255 * alpha), color.R, color.G, color.B);
            var most = palette.IsDark ? 0.55 : 0.6;
            context.DrawGeometry(new ImmutableLinearGradientBrush([new(0, Light(most * 0.2)), new(0.78, Light(most)), new(1, Light(0))],
                startPoint: new RelativePoint(0, top - swing, RelativeUnit.Absolute), endPoint: new RelativePoint(0, top + tall + swing, RelativeUnit.Absolute)), null, geometry);
        }

        // Smooth through the points, by curves from the middle of one stretch to the next.
        static void Curve(StreamGeometryContext pen, Func<int, Point> at)
        {
            for (var i = 1; i < steps; i++)
            {
                var (here, next) = (at(i), at(i + 1));
                pen.QuadraticBezierTo(here, i == steps - 1 ? next : new Point((here.X + next.X) / 2, (here.Y + next.Y) / 2));
            }
        }
    }

    // ---- Temoto: three of the icon's strokes, snaking about and out of each other's way; whenever one closes into the icon's box, the dot pops up inside ----

    private const double DotInMs = 420, DotOutMs = 260;
    private const int Stretches = 56;
    /// <summary>One for each way up, as they have different grids.</summary>
    private readonly Dictionary<Size, Snake[]> _snakes = [];
    internal IEnumerable<Snake> Snakes => _snakes.Values.SelectMany(s => s);

    private void DrawTemoto(DrawingContext context, Size size, Palette palette)
    {
        Soften(context, size, GlowScale, c =>
        {
            Glow(c, new Point(size.Width * 0.25, size.Height), size.Width * 0.8, size.Height * 0.45, Shifted(palette, 0), 0.16);
            Glow(c, new Point(size.Width * (0.7 + 0.15 * Math.Sin(_seconds * 0.08)), size.Height * 0.1), size.Width * 0.7, size.Height * 0.4, Shifted(palette, 25), 0.10);
        });
        if (!_snakes.TryGetValue(size, out var snakes))
        {
            if (_snakes.Count > 2)
                _snakes.Clear(); // a window being resized
            _snakes[size] = snakes = Snake.Several(3, size, Math.Sqrt(size.Width * size.Height) * 0.145, Environment.TickCount);
        }
        foreach (var snake in snakes)
            DrawSnake(context, snake, palette);
    }

    private static void DrawSnake(DrawingContext context, Snake snake, Palette palette)
    {
        var unit = snake.Side / 58; // the icon's ring is 58 across
        context.DrawGeometry(new ImmutableSolidColorBrush(Palette.Mix(palette.Muted, palette.Text, 0.7), 0.8), null, Stroke(snake, unit));

        var (isBox, seconds, middle) = snake.Box;
        var t = Math.Clamp(seconds * 1000 / (isBox ? DotInMs : DotOutMs), 0, 1);
        var scale = unit * (isBox ? Ease.OutBack(t) : Math.Max(0, 1 - Ease.InBack(t)));
        if (scale <= 0.01)
            return;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(middle.X, middle.Y)))
            context.DrawRectangle(new ImmutableSolidColorBrush(palette.Accent), null, new Rect(-5.5, -13.5, 11, 27), 5.5, 5.5);
    }

    /// <summary>As wide along its length as the icon's brushed ring: thick where the brush landed, thinning toward the tail. The same as in design/icons/make-icons.py.</summary>
    private static StreamGeometry Stroke(Snake snake, double unit)
    {
        var inner = new Point[Stretches + 1];
        Point start = default;
        var geometry = new StreamGeometry();
        using var pen = geometry.Open();
        for (var i = 0; i <= Stretches; i++)
        {
            var t = i / (double)Stretches;
            var width = (11 - 8.5 * Math.Pow(t, 1.3) + 2 * Math.Sin(2 * Math.PI * t) * (1 - t)) * unit;
            var (at, way) = snake.Along(t);
            var side = new Vector(-way.Y, way.X) * (width / 2);
            inner[i] = at - side;
            if (i == 0)
                pen.BeginFigure(start = at + side, isFilled: true);
            else
                pen.LineTo(at + side);
        }
        for (var i = Stretches; i >= 0; i--)
            pen.LineTo(inner[i]);
        var cap = ((Vector)(start - inner[0])).Length / 2;
        pen.ArcTo(start, new Size(cap, cap), 0, false, SweepDirection.Clockwise);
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
