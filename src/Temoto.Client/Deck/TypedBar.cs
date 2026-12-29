using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Temoto.Client.Input;
using Temoto.Client.Theme;

namespace Temoto.Client.Deck;

/// <summary>
/// Draws the <see cref="TypedLine"/>: the caret stays in the middle and the text slides under it, with characters
/// bouncing in and out. Positions are from the caret.
/// </summary>
internal sealed class TypedBar(TypedLine line)
{
    private const double FontSize = 19, SlideMs = 45, InMs = 280, OutMs = 240, ChipMs = 220, EdgeFade = 30, Margin = 10;
    private const long BlinkFrom = 500, BlinkHalf = 530, BlinkFade = 120, BlinkUntil = 20_000;

    private sealed class Glyph(string shown, double width, long at)
    {
        /// <summary>One character, or an emoji, which is two: the second of them shows nothing.</summary>
        public readonly string Shown = shown;
        public readonly double Width = width;
        public readonly long Born = at;
        public double At, Goal;
        public long Gone;
        /// <summary>How far it's marked as selected, 0 to 1.</summary>
        public double Mark;
    }

    /// <summary>Stands for a selected word that wasn't typed here, so only the PC knows it.</summary>
    private const string Unknown = "\uE000";
    private const double UnknownWidth = 38;
    private static readonly Color Strike = Color.Parse("#E5534B");

    /// <summary>What's selected is about to go, so it's struck out; otherwise it's highlighted.</summary>
    public bool IsStruck { get; set; }
    private (int From, int To) _marked;
    private double _struck;

    private readonly List<Glyph> _glyphs = [], _leaving = [];
    private readonly Dictionary<(string, Color), FormattedText> _shapes = [];
    private long _editAt = -100_000, _chipAt = -100_000, _last;
    private string _chip = "";
    private bool _hasChip;
    private double _dim;
    private int _dropped;

    /// <summary>How many characters are bouncing in. For tests.</summary>
    internal int Arriving(long now) => _glyphs.Count(g => now - g.Born < InMs);

    /// <summary>Takes over what the line says now.</summary>
    public void Sync(long now)
    {
        string[] text = [.. Enumerable.Repeat(Unknown, line.Beyond), .. line.Text.Select((_, i) => Shown(line.Text, i))];
        var place = line.Beyond > 0 ? 0 : line.Caret - line.Selected;
        _marked = (place, line.Beyond + line.Caret);
        // Off the far end unseen; to the comparison below, everything after them would look new.
        _glyphs.RemoveRange(0, Math.Min(line.Dropped - _dropped, _glyphs.Count));
        _dropped = line.Dropped;
        int start = 0, end = 0;
        while (start < Math.Min(text.Length, _glyphs.Count) && _glyphs[start].Shown == text[start])
            start++;
        while (end < Math.Min(text.Length, _glyphs.Count) - start && _glyphs[^(end + 1)].Shown == text[^(end + 1)])
            end++;

        var gone = _glyphs.GetRange(start, _glyphs.Count - end - start);
        foreach (var glyph in gone)
        {
            // All at once is a wave out from the caret.
            glyph.Gone = now + (gone.Count > 1 ? (long)Math.Min(260, Math.Abs(glyph.At) * 1.1) : 0);
            glyph.Goal = glyph.At;
        }
        _leaving.AddRange(gone);
        _glyphs.RemoveRange(start, gone.Count);
        _glyphs.InsertRange(start, text[start..^end].Select(c => new Glyph(c, c == Unknown ? UnknownWidth : c.Length == 0 ? 0 : Shape(c, Colors.White).WidthIncludingTrailingWhitespace, now)));

        var caret = _glyphs.Take(place).Sum(g => g.Width);
        var x = -caret;
        foreach (var glyph in _glyphs)
        {
            glyph.Goal = x;
            x += glyph.Width;
        }
        if (line.LastKey is { } key)
            (_chip, _hasChip, _chipAt) = (key, true, now);
        else if (_hasChip)
            (_hasChip, _chipAt) = (false, now);
        _editAt = now;
    }

    /// <summary>Moves everything on; true while there's more to come.</summary>
    public bool Tick(long now)
    {
        var step = Ease.Toward(Math.Clamp(now - _last, 0, 32), SlideMs);
        _last = now;
        var isMoving = false;
        double struck = IsStruck ? 1 : 0;
        if (_struck != struck)
        {
            _struck = Math.Abs(struck - _struck) < 0.02 ? struck : _struck + (struck - _struck) * step;
            isMoving = true;
        }
        for (var i = 0; i < _glyphs.Count; i++)
        {
            var glyph = _glyphs[i];
            double mark = i >= _marked.From && i < _marked.To ? 1 : 0;
            if (glyph.Mark != mark)
            {
                glyph.Mark = Math.Abs(mark - glyph.Mark) < 0.02 ? mark : glyph.Mark + (mark - glyph.Mark) * step;
                isMoving = true;
            }
            if (glyph.At == glyph.Goal)
                continue;
            glyph.At = Math.Abs(glyph.Goal - glyph.At) < 0.1 ? glyph.Goal : glyph.At + (glyph.Goal - glyph.At) * step;
            isMoving = true;
        }
        _leaving.RemoveAll(g => now - g.Gone >= OutMs);
        double dim = line.IsStale ? 1 : 0;
        if (_dim != dim)
        {
            _dim = Math.Abs(dim - _dim) < 0.02 ? dim : _dim + (dim - _dim) * step;
            isMoving = true;
        }
        return isMoving || _leaving.Count > 0 || now - _editAt < 450 || now - _chipAt < ChipMs + 40 || IsBlinkFading(now);
    }

    /// <summary>How long until the caret next starts to fade, or null once it has stopped flashing.</summary>
    public long? UntilBlink(long now)
    {
        var since = now - _editAt;
        return line.Text.Length == 0 || since >= BlinkUntil ? null
            : since < BlinkFrom ? BlinkFrom - since
            : BlinkHalf - (since - BlinkFrom) % BlinkHalf;
    }

    /// <summary>The place in the text nearest to a point this far from the caret.</summary>
    public int CaretAt(double x)
    {
        var best = 0;
        for (var i = 0; i < _glyphs.Count; i++)
        {
            if (x > _glyphs[i].Goal + _glyphs[i].Width / 2)
                best = i + 1;
        }
        return best;
    }

    public void Draw(DrawingContext context, Rect r, Palette palette, long now)
    {
        using var clip = context.PushClip(r.Deflate(new Thickness(Margin, 0)));
        var middleX = r.Center.X;
        var left = middleX - r.X - Margin;
        var right = r.Right - Margin - middleX - DrawChip(context, r, palette, now);
        if (_glyphs.Count == 0 && _leaving.Count == 0)
        {
            if (!_hasChip)
            {
                var hint = Shape("What you type shows here", 13, Faded(palette.Muted, 0.75 * Math.Clamp((now - _editAt) / 250.0, 0, 1)));
                context.DrawText(hint, new Point(middleX - hint.Width / 2, r.Center.Y - hint.Height / 2));
            }
            return;
        }

        foreach (var glyph in _glyphs.Where(g => g.Mark > 0 && _struck < 1))
            DrawMark(glyph, 26, Faded(palette.Accent, 0.32 * glyph.Mark * (1 - _struck)));
        foreach (var glyph in _glyphs)
        {
            var t = Math.Clamp((now - glyph.Born) / InMs, 0, 1);
            DrawGlyph(glyph, (1 - _dim * 0.6) * (1 - 0.5 * glyph.Mark * _struck), Ease.OutBack(t), (1 - t) * (1 - t) * 12, 0);
        }
        foreach (var glyph in _glyphs.Where(g => g.Mark > 0 && _struck > 0))
            DrawMark(glyph, 2, Faded(Strike, glyph.Mark * _struck));
        foreach (var glyph in _leaving)
        {
            var t = Math.Clamp((now - glyph.Gone) / OutMs, 0, 1);
            DrawGlyph(glyph, 1 - t, Math.Max(0, 1 - Ease.InBack(t)), t * t * 16, t * 0.5);
        }

        // It jumps with each key, then flashes.
        var height = 23 * (1 + 0.35 * Math.Exp(-(now - _editAt) / 90.0));
        var caret = new Rect(middleX - 1.25, r.Center.Y - height / 2, 2.5, height);
        context.DrawRectangle(new ImmutableSolidColorBrush(Faded(palette.Accent, Blink(now) * (1 - _dim * 0.6))), null, caret, 1.25, 1.25);

        // A little into the next, or there'd be seams.
        void DrawMark(Glyph glyph, double tall, Color color)
        {
            if (middleX + glyph.At < r.Right && middleX + glyph.At + glyph.Width > r.X)
                context.FillRectangle(new ImmutableSolidColorBrush(color), new Rect(Math.Round(middleX + glyph.At), Math.Round(r.Center.Y - tall / 2 + 1), Math.Round(middleX + glyph.At + glyph.Width) - Math.Round(middleX + glyph.At), tall));
        }

        void DrawGlyph(Glyph glyph, double alpha, double scale, double drop, double turn)
        {
            var middle = glyph.At + glyph.Width / 2;
            alpha *= Math.Clamp((middle < 0 ? left + middle : right - middle) / EdgeFade, 0, 1);
            if (alpha <= 0.02 || scale <= 0.02 || glyph.Shown is " " or "")
                return;
            if (glyph.Shown == Unknown)
            {
                var size = new Size((glyph.Width - 8) * Math.Min(1, scale), 11 * Math.Min(1.1, scale));
                context.DrawRectangle(new ImmutableSolidColorBrush(Faded(palette.Muted, 0.6 * alpha)), null, new Rect(middleX + middle - size.Width / 2, r.Center.Y + drop - size.Height / 2, size.Width, size.Height), 4, 4);
                return;
            }
            var isMark = glyph.Shown[0] is TypedLine.Enter or TypedLine.Tab;
            var shape = Shape(glyph.Shown, Faded(isMark ? palette.Accent : palette.Text, alpha));
            var center = new Point(middleX + middle, r.Center.Y + drop);
            var corner = new Point(-glyph.Width / 2, -shape.Height / 2);
            if (scale == 1 && turn == 0)
            {
                context.DrawText(shape, center + corner);
                return;
            }
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateRotation(turn) * Matrix.CreateTranslation(center.X, center.Y)))
                context.DrawText(shape, corner);
        }
    }

    /// <summary>The last shortcut, popping in at the right; returns the room it takes.</summary>
    private double DrawChip(DrawingContext context, Rect r, Palette palette, long now)
    {
        var t = Math.Clamp((now - _chipAt) / ChipMs, 0, 1);
        var scale = _hasChip ? Ease.OutBack(t) : 1 - t;
        if (scale <= 0.02 || _chip.Length == 0)
            return 0;
        var name = Shape(_chip, 13, palette.Accent);
        var box = new Rect(-name.Width / 2 - 8, -12, name.Width + 16, 24);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(r.Right - Margin - box.Width / 2, r.Center.Y)))
        {
            context.DrawRectangle(new ImmutableSolidColorBrush(Faded(palette.Accent, 0.16)), null, box, 12, 12);
            context.DrawText(name, new Point(-name.Width / 2, -name.Height / 2));
        }
        return (box.Width + 4) * Math.Min(1, scale);
    }

    private static string Shown(string text, int at) =>
        at + 1 < text.Length && char.IsSurrogatePair(text[at], text[at + 1]) ? text.Substring(at, 2)
        : at > 0 && char.IsSurrogatePair(text[at - 1], text[at]) ? "" : text[at].ToString();

    private double Blink(long now)
    {
        var since = now - _editAt;
        if (since is < BlinkFrom or >= BlinkUntil)
            return 1;
        var at = (since - BlinkFrom) % (2 * BlinkHalf);
        var isGoing = at < BlinkHalf;
        var faded = Math.Clamp((at - (isGoing ? 0 : BlinkHalf)) / (double)BlinkFade, 0, 1);
        return isGoing ? 1 - faded : faded;
    }

    private bool IsBlinkFading(long now) =>
        _glyphs.Count > 0 && now - _editAt is >= BlinkFrom and < BlinkUntil && (now - _editAt - BlinkFrom) % BlinkHalf < BlinkFade + 20;

    // In steps, so that shapes can be kept.
    private static Color Faded(Color color, double alpha) => new((byte)(color.A * Math.Round(Math.Clamp(alpha, 0, 1) * 16) / 16), color.R, color.G, color.B);

    private FormattedText Shape(string character, Color color)
    {
        if (_shapes.TryGetValue((character, color), out var made))
            return made;
        if (_shapes.Count > 800)
            _shapes.Clear();
        return _shapes[(character, color)] = Shape(character, FontSize, color);
    }

    private static FormattedText Shape(string text, double size, Color color) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, new ImmutableSolidColorBrush(color));
}
