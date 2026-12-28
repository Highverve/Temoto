using Avalonia;
using Avalonia.Media;
using Temoto.Client.Input;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

// Holding Backspace: its row becomes a slider that strikes out words, and above it a highlighter that keeps them selected.
public sealed partial class DeckControl
{
    private const double WordStep = 26, SlideOpenMs = 170, SlideCloseMs = 150, HighlightAt = 22, HomeZone = 45;
    /// <summary>The fastest it runs on by itself, in DIP per ms, onward and back.</summary>
    private const double RunOn = 0.36, RunBack = 0.7;
    private const double ActionsMs = 200;
    private static readonly string[] ActionNames = ["Copy", "Cut", "Paste", ""];

    private sealed class Slide(Touch touch, Rect row, Rect key, WordSelection words, long now)
    {
        public readonly Touch Touch = touch;
        public readonly Rect Row = row, Key = key;
        public readonly WordSelection Words = words;
        public readonly long OpenedAt = now;
        public long? ClosedAt;
        /// <summary>The middle of the thumb as shown, how far the words have run on under it, and how much it's a highlighter, 0 to 1.</summary>
        public double Thumb = key.Center.X, Ran, Highlight;
        public bool IsHighlighter;

        public double Goal => Math.Clamp(Key.Center.X + Touch.Last.X - Touch.Start.X, Row.X + Key.Width / 2, Row.Right - Key.Width / 2);
        public double Way => Key.Center.X - Goal + Ran;
    }

    private Slide? _slide;
    private bool IsSliding => _slide is { ClosedAt: null };

    /// <summary>Copy, Cut and Paste, where the typed text is, for as long as something's highlighted or copied.</summary>
    private long? _actionsAt;
    private bool _hasCopied;
    private (int Finger, int Action)? _action;

    /// <summary>For tests.</summary>
    internal (int Words, bool IsHighlighter)? Sliding => IsSliding ? (_slide!.Words.Words, _slide.IsHighlighter) : null;
    internal Point? FindAction(string name) => _actionsAt is null ? null
        : Turn.ToWindow(Bounds.Size, _angle).Transform(ActionCells()[Array.IndexOf(ActionNames, name)].Center);

    /// <summary>With a modifier it's a key like any other, and without a PC there's nothing to select.</summary>
    private bool OpensSlide(KeyDef key) => key.Pc == PcKey.Backspace && key.Kind == KeyKind.Pc && _settings.BackspaceSlider && _status.IsConnected
        && !_modifiers.HasShortcut && (!_modifiers.IsShifted || _modifiers[PcKey.Shift].State == LatchState.Locked);

    private void OpenSlide(Touch touch, long now)
    {
        touch.IsWaiting = false;
        touch.IsSwiping = true;
        (touch.On.IsRising, touch.On.Heat, touch.On.Growth, touch.On.GrowthSpeed) = (false, 0, 0, 0);
        _trackpad.Cancel(); // a click from there would move the caret away
        var row = touch.On.Id[..touch.On.Id.IndexOf('.')];
        _slide = new Slide(touch, RowOf(row, touch.On.Place.Bounds), touch.On.Place.Bounds, new WordSelection(_sendUnseen, _typed), now);
        _typedBar.IsStruck = true;
        SyncTyped(now);
        if (_settings.Haptics)
            _platform.Haptic();
    }

    /// <summary>The row with this key, as far as its card goes: a split keyboard has two, with the pad between.</summary>
    private Rect RowOf(string id, Rect key)
    {
        var card = _elements.Find(e => e.Place.Part == Part.Card && e.Place.Bounds.Contains(key.Center))?.Place.Bounds ?? new Rect(Canvas);
        // A radial keyboard has few keys at one height, so there it's as wide as all of them.
        var all = _elements.Where(e => e.Place.Part == Part.Key && (Side.RadialKeyboard || e.Id.StartsWith(id + ".", StringComparison.Ordinal)) && card.Contains(e.Place.Bounds.Center))
            .Select(e => e.Place.Bounds).Aggregate((a, b) => a.Union(b));
        return new Rect(all.X, key.Y, all.Width, key.Height);
    }

    /// <summary>Brings the words to where the finger is; true while something moves by itself.</summary>
    private bool MoveSlide(long now, double passed)
    {
        var isMoving = _actionsAt is { } at && now - at < ActionsMs + 40;
        if (_slide is not { } slide)
            return isMoving;
        if (slide.ClosedAt is { } closed)
        {
            slide.Thumb += (slide.Key.Center.X - slide.Thumb) * Ease.Toward(passed, 40);
            if (now - closed >= SlideCloseMs)
                _slide = null;
            return true;
        }
        var goal = slide.Goal;
        var middle = slide.Row.Center.X;
        var leftmost = slide.Row.X + slide.Key.Width / 2;
        var home = slide.Key.Center.X;
        var most = (slide.Words.Most + 0.3) * WordStep - (home - goal);
        var before = slide.Ran;
        if (goal < middle)
            slide.Ran = Math.Max(slide.Ran, Math.Min(most, slide.Ran + RunOn * Math.Pow((middle - goal) / Math.Max(1, middle - leftmost), 1.3) * passed));
        else if (goal > home - HomeZone)
            slide.Ran = Math.Max(0, slide.Ran - RunBack * Math.Min(1, (goal - home + HomeZone) / HomeZone) * passed);
        slide.Thumb = Math.Abs(goal - slide.Thumb) < 0.2 ? goal : slide.Thumb + (goal - slide.Thumb) * Ease.Toward(passed, 18);
        slide.IsHighlighter = slide.Touch.Last.Y < slide.Row.Y - HighlightAt;
        double highlight = slide.IsHighlighter ? 1 : 0;
        slide.Highlight = Math.Abs(highlight - slide.Highlight) < 0.01 ? highlight : slide.Highlight + (highlight - slide.Highlight) * Ease.Toward(passed, 45);
        if (slide.Words.SelectTo((int)Math.Floor(slide.Way / WordStep + 0.4)) | _typedBar.IsStruck == slide.IsHighlighter)
        {
            _typedBar.IsStruck = !slide.IsHighlighter;
            SyncTyped(now);
            if (_settings.Haptics)
                _platform.Haptic();
        }
        return isMoving || slide.Ran != before || slide.Thumb != goal || slide.Highlight != highlight || now - slide.OpenedAt < SlideOpenMs + 40;
    }

    /// <summary>The finger's off: the words go, or stay highlighted, or if none were taken nothing happens.</summary>
    private void EndSlide(bool isMeant, long now)
    {
        if (_slide is not { ClosedAt: null } slide)
            return;
        if (isMeant)
            MoveSlide(now, 0); // to where it was let go
        slide.ClosedAt = now;
        slide.Touch.IsDone = true;
        if (!isMeant)
            slide.Words.SelectTo(0);
        else if (slide.Words.Words > 0 && slide.IsHighlighter)
            (_actionsAt, _hasCopied) = (now, false);
        else if (slide.Words.Words > 0)
            _modifiers.Tap(PcKey.Backspace);
        SyncTyped(now);
    }

    private void SyncTyped(long now)
    {
        _typedBar.Sync(now);
        InvalidateVisual();
        Wake();
    }

    // ---- Copy, Cut and Paste ----

    private const double LeastActionWidth = 220;

    private Rect ActionBar
    {
        get
        {
            if (_elements.Find(e => e.Place.Part == Part.Typed) is { } typed)
            {
                // Over half a small keyboard it's too narrow for them, so then they reach over what's beside it.
                var bar = typed.Place.Bounds;
                var width = Math.Max(bar.Width, LeastActionWidth);
                return new Rect(Math.Clamp(bar.Center.X - width / 2, 4, Canvas.Width - width - 4), bar.Y, width, bar.Height);
            }
            if (_elements.Where(e => e.Place.Part == Part.Key).MinBy(e => e.Place.Bounds.Y) is not { } first)
                return _elements.Find(e => e.Place.Part == Part.Clips)?.Place.Bounds.WithHeight(42) ?? default;
            return RowOf(first.Id.Split('.')[0], first.Place.Bounds);
        }
    }

    private Rect[] ActionCells()
    {
        const double gap = 5, close = 42;
        var bar = ActionBar;
        var width = (bar.Width - close - 3 * gap) / 3;
        return [.. Enumerable.Range(0, 4).Select(i => new Rect(bar.X + i * (width + gap), bar.Y, i < 3 ? width : close, bar.Height))];
    }

    /// <summary>Copying and cutting need something highlighted: with nothing, Ctrl+C would stop what runs in a terminal.</summary>
    private bool CanDo(int action) => action >= 2 || _typed.HasSelection;

    private void Do(int action)
    {
        if (!CanDo(action))
            return;
        if (action < 3)
        {
            _hasCopied = true; // so they stay, to paste somewhere else
            _send(new Message.Key(PcKey.Ctrl, true));
            _send(new Message.Text(action switch { 0 => "c", 1 => "x", _ => "v" }));
            _send(new Message.Key(PcKey.Ctrl, false));
        }
        else
        {
            WordSelection.LetGo(_sendUnseen, _typed);
            SyncTyped(Now);
        }
        if (action >= 2)
            CloseActions();
    }

    private void CloseActions()
    {
        (_actionsAt, _action) = (null, null);
        InvalidateVisual();
    }

    // ---- Drawing ----

    private void DrawSlide(DrawingContext context)
    {
        if (_slide is not { } slide)
            return;
        var (row, key) = (slide.Row, slide.Key);
        var open = 1 - Math.Pow(1 - Math.Clamp((Now - slide.OpenedAt) / SlideOpenMs, 0, 1), 3);
        if (slide.ClosedAt is { } closed)
            open *= 1 - Math.Clamp((Now - closed) / SlideCloseMs, 0, 1);
        // It grows out of the key, over the others.
        var bar = new Rect(new Point(key.X + (row.X - key.X) * open, row.Y), new Point(Math.Max(key.Right, row.Right), row.Bottom));
        var thumb = new Rect(slide.Thumb - key.Width / 2, row.Y, key.Width, row.Height);
        using (context.PushClip(new RoundedRect(bar, 10)))
        {
            Fill(context, WithAlpha(_palette.Background, 1), bar, 0);
            Fill(context, WithAlpha(_palette.SpecialKey, 1), bar, 0);
            Fill(context, WithAlpha(_palette.Accent, 0.22), new Rect(thumb.Center, bar.BottomRight).WithY(row.Y).WithHeight(row.Height), 0);
            // A ridge for every word, moving along as they run on.
            for (var i = Math.Max(1, (int)((key.Center.X + slide.Ran - row.Right) / WordStep)); i <= slide.Words.Most; i++)
            {
                var x = key.Center.X + slide.Ran - i * WordStep;
                if (x < bar.X + 5)
                    break;
                if (x > bar.Right - 5 || (x > thumb.X - DotBorder - 1 && x < thumb.Right + DotBorder + 1))
                    continue;
                var height = i % 5 == 0 ? 22 : 11;
                Fill(context, x > slide.Thumb ? WithAlpha(_palette.Accent, 0.9) : WithAlpha(_palette.Muted, 0.45), new Rect(x - 1.5, row.Center.Y - height / 2.0, 3, height), 1.5);
            }
        }
        if (slide.ClosedAt is null || thumb.X > bar.X)
        {
            Fill(context, _palette.Accent, thumb, 7);
            var size = Math.Min(24, row.Height * 0.6);
            DrawIcon(context, Icon.Backspace, thumb.Center, size, WithAlpha(_palette.OnAccent, 1 - slide.Highlight));
            DrawIcon(context, Icon.Highlighter, thumb.Center, size, WithAlpha(_palette.OnAccent, slide.Highlight));
        }
        if (slide.ClosedAt is null && slide.Words.Words > 0)
            DrawHighlighter(context, slide);
    }

    private void DrawHighlighter(DrawingContext context, Slide slide)
    {
        var words = slide.Words.Words;
        const double width = 158, height = 32;
        var pill = new Rect(Math.Clamp(slide.Thumb - width / 2, 4, Math.Max(4, Canvas.Width - width - 4)), Math.Max(4, slide.Row.Y - height - 14), width, height);
        Bubble(context, pill);
        Fill(context, WithAlpha(_palette.Accent, slide.Highlight), pill, 10);
        Write(context, slide.IsHighlighter ? $"Highlight {words} {(words == 1 ? "word" : "words")}" : "Slide up to highlight", pill.Center, 13,
            slide.IsHighlighter ? _palette.OnAccent : _palette.Text, width - 12);
    }

    private void DrawActions(DrawingContext context)
    {
        if (_actionsAt is not { } since)
            return;
        var bar = ActionBar;
        Fill(context, WithAlpha(_palette.Background, 1), bar.Inflate(1), 8);
        var cells = ActionCells();
        for (var i = 0; i < cells.Length; i++)
        {
            // One after another, each popping up in its place.
            var scale = Ease.OutBack(Math.Clamp((Now - since - i * 25) / (ActionsMs - 75), 0, 1));
            if (scale < 0.02)
                continue;
            var isPressed = _action?.Action == i;
            var center = cells[i].Center;
            using (context.PushTransform(Matrix.CreateTranslation(-center.X, -center.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(center.X, center.Y)))
            {
                Fill(context, isPressed ? _palette.Accent : i < 3 ? _palette.Key : _palette.SpecialKey, cells[i], 8);
                var front = WithAlpha(isPressed ? _palette.OnAccent : _palette.Text, CanDo(i) ? 1 : 0.35);
                if (i < 3)
                    Write(context, ActionNames[i], center, 15, front, cells[i].Width - 8);
                else
                    DrawIcon(context, Icon.Close, center, 20, front);
            }
        }
    }
}
