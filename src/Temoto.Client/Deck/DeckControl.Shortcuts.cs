using Avalonia;
using Avalonia.Media;
using Temoto.Client.Settings;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

// Buttons of one's own, each with keys to press or a text to type on the PC. A tap does it, holding opens its settings, and they scroll if there are more than fit.
public sealed partial class DeckControl
{
    private const double LeastShortcut = 54, MostShortcut = 120, LeastUprightShortcut = 48, MostUprightShortcut = 84, LeastLine = 46;
    private const long HoldToChangeMs = 500;
    /// <summary>What a message holds, in the widest letters.</summary>
    private const int LongestPart = 300;

    private sealed class ShortcutTouch(Touch touch, int index)
    {
        public readonly Touch Touch = touch;
        public readonly int Index = index;
        public bool IsScrolling;
        public double Along;
        public long MovedAt;
    }

    private ShortcutTouch? _shortcutTouch;
    private int _litShortcut = -1;
    private double _shortcutsOffset, _shortcutsSpeed;

    /// <summary>The settings of one of them, or for null of all.</summary>
    public event Action<int?>? ShortcutRequested;

    private IReadOnlyList<Shortcut> Shortcuts => _settings.Shortcuts;

    /// <summary>How many lines there are, how many are in one, and how much room each has along it.</summary>
    private (int Lines, int InLine, double Size) ShortcutGrid(Rect r)
    {
        var isLying = IsLying(r);
        var count = Math.Max(1, Shortcuts.Count);
        var lines = Math.Clamp((int)((isLying ? r.Height : r.Width) / LeastLine), 1, count);
        var inLine = (count + lines - 1) / lines;
        var size = Math.Clamp(Length(r) / inLine, isLying ? LeastShortcut : LeastUprightShortcut, isLying ? MostShortcut : MostUprightShortcut);
        return (lines, inLine, size);
    }

    private double MostShortcutsOffset(Rect r)
    {
        var (_, inLine, size) = ShortcutGrid(r);
        return Math.Max(0, inLine * size - Length(r));
    }

    /// <summary>Reads as a page does, left to right and then down, whichever way it goes on.</summary>
    private Rect ShortcutCell(Rect r, int index)
    {
        var (lines, inLine, size) = ShortcutGrid(r);
        var isLying = IsLying(r);
        var (along, across) = isLying ? (index % inLine, index / inLine) : (index / lines, index % lines);
        var from = Math.Max(0, (Length(r) - inLine * size) / 2) - Math.Min(_shortcutsOffset, MostShortcutsOffset(r)) + along * size;
        var thick = (isLying ? r.Height : r.Width) / lines;
        return isLying ? new Rect(r.X + from, r.Y + across * thick, size, thick) : new Rect(r.X + across * thick, r.Y + from, thick, size);
    }

    private void PressShortcuts(Touch touch, long now)
    {
        if (_shortcutTouch is not null)
        {
            touch.IsDone = true;
            return;
        }
        var r = touch.On.Place.Bounds;
        var wasGliding = Math.Abs(_shortcutsSpeed) > AppsStill;
        _shortcutsSpeed = 0;
        _shortcutsOffset = Math.Min(_shortcutsOffset, MostShortcutsOffset(r));
        // Stopping it is all that a touch on gliding ones does.
        var index = wasGliding ? -1 : Enumerable.Range(0, Shortcuts.Count).Where(i => Distance(ShortcutCell(r, i), touch.Start) < 1).DefaultIfEmpty(-1).First();
        _shortcutTouch = new ShortcutTouch(touch, index) { MovedAt = now, Along = Along(r, touch.Start) };
        _litShortcut = index;
        if ((index >= 0 || Shortcuts.Count == 0) && _settings.Haptics)
            _platform.Haptic();
    }

    private void SlideShortcuts(Touch touch, long now)
    {
        if (_shortcutTouch is not { } mine || mine.Touch != touch)
            return;
        var r = touch.On.Place.Bounds;
        var along = Along(r, touch.Last);
        if (!mine.IsScrolling && MostShortcutsOffset(r) > 0 && Math.Abs(along - Along(r, touch.Start)) > SlideOff)
            (mine.IsScrolling, mine.Along, _litShortcut) = (true, along, -1);
        if (!mine.IsScrolling)
            return;
        var by = mine.Along - along;
        _shortcutsSpeed = _shortcutsSpeed * 0.6 + by / Math.Max(1, now - mine.MovedAt) * 0.4;
        (mine.Along, mine.MovedAt) = (along, now);
        _shortcutsOffset = Math.Clamp(_shortcutsOffset + by, 0, MostShortcutsOffset(r));
        Wake();
        InvalidateVisual();
    }

    private void HoldShortcuts(Touch touch, long now)
    {
        if (_shortcutTouch is not { IsScrolling: false, Index: >= 0 } mine || mine.Touch != touch || now - touch.Began < HoldToChangeMs)
            return;
        _shortcutTouch = null;
        touch.IsDone = true;
        if (_settings.Haptics)
            _platform.Haptic();
        ShortcutRequested?.Invoke(mine.Index);
    }

    private void ReleaseShortcuts(Touch touch, bool isMeant, bool isOver, long now)
    {
        if (_shortcutTouch is not { } mine || mine.Touch != touch)
            return;
        _shortcutTouch = null;
        if (mine.IsScrolling)
        {
            if (!isMeant || now - mine.MovedAt > 60)
                _shortcutsSpeed = 0;
            return;
        }
        if (!isMeant || !isOver)
            return;
        if (Shortcuts.Count == 0)
            ShortcutRequested?.Invoke(null);
        else if (mine.Index >= 0 && mine.Index < Shortcuts.Count && ShortcutCell(touch.On.Place.Bounds, mine.Index).Inflate(NearEnough).Contains(touch.Last))
            Run(Shortcuts[mine.Index], now);
    }

    private void Run(Shortcut shortcut, long now)
    {
        _modifiers.Reset(); // Shift left on would make it another
        if (shortcut.Text is { } text)
        {
            Type(text);
            return;
        }
        if (KeyCombo.Parse(shortcut.Keys) is not { } keys)
            return;
        if (keys.Pc is PcKey.NextTrack or PcKey.PreviousTrack && !_status.HasSound)
        {
            (_notice, _noticeUntil) = ("Update the PC's Temoto", now + 2 * NoticeMs);
            Wake();
            return;
        }
        foreach (var modifier in keys.Modifiers)
            _send(new Message.Key(modifier, true));
        if (keys.Pc is { } key)
            _modifiers.Tap(key);
        else
            _send(new Message.Text(keys.Key));
        foreach (var modifier in keys.Modifiers.Reverse())
            _send(new Message.Key(modifier, false));
    }

    private void Type(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                _modifiers.Tap(PcKey.Enter);
            for (var at = 0; at < lines[i].Length;)
            {
                var end = Math.Min(lines[i].Length, at + LongestPart);
                if (end < lines[i].Length && char.IsHighSurrogate(lines[i][end - 1]))
                    end--; // both halves of a character go together
                _send(new Message.Text(lines[i][at..end]));
                at = end;
            }
        }
    }

    private bool MoveShortcuts(double passed)
    {
        if (_shortcutTouch is not null || Math.Abs(_shortcutsSpeed) < AppsStill || _elements.Find(e => e.Place.Part == Part.Shortcuts) is not { } row)
            return false;
        var before = _shortcutsOffset;
        _shortcutsOffset = Math.Clamp(_shortcutsOffset + _shortcutsSpeed * passed, 0, MostShortcutsOffset(row.Place.Bounds));
        _shortcutsSpeed = _shortcutsOffset == before && passed > 0 ? 0 : _shortcutsSpeed * Math.Exp(-passed / AppsDecayMs);
        return true;
    }

    private void DrawShortcuts(DrawingContext context, Rect r, Element element)
    {
        if (Shortcuts.Count == 0)
        {
            Fill(context, Palette.Mix(See(_palette.Pad, 0.6), _palette.Accent, element.Heat * 0.6), r, 12);
            using (context.PushTransform(Matrix.CreateRotation(IsLying(r) ? 0 : -Math.PI / 2) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
                Write(context, "Tap to add shortcuts", default, 13, _palette.Muted, Length(r) - 12);
            return;
        }
        using var clip = context.PushClip(new RoundedRect(r, 8));
        for (var i = 0; i < Shortcuts.Count; i++)
        {
            var cell = ShortcutCell(r, i);
            if (!cell.Intersects(r))
                continue;
            var (heat, growth) = i == _litShortcut ? (element.Heat, element.Growth) : (0, 0);
            var key = cell.Deflate(2.5).Inflate(1.5 * growth);
            Fill(context, Palette.Mix(See(_palette.Key, 0.32), _palette.Accent, heat), key, 8);
            var front = Palette.Mix(_palette.Text, _palette.OnAccent, Math.Round(heat * 6) / 6);
            var (name, swell) = (Shortcuts[i].Name, 1 + 0.12 * growth);
            if (MaterialIcons.Find(Shortcuts[i].Icon) is not { } icon)
            {
                var words = Lines(name, 13, front, key.Width - 6, 2, TextAlignment.Center);
                context.DrawText(words, new Point(key.X + 3, key.Center.Y - words.Height / 2));
                continue;
            }
            var hasName = key.Height >= 40;
            DrawShape(context, icon.Shape, key.Center - new Vector(0, hasName ? 7 : 0), 22 * swell, front);
            if (hasName)
            {
                var words = Lines(name, 10.5, Palette.Mix(_palette.Muted, _palette.OnAccent, Math.Round(heat * 6) / 6), key.Width - 4, 1, TextAlignment.Center);
                context.DrawText(words, new Point(key.X + 2, key.Center.Y + 6));
            }
        }
    }
}
