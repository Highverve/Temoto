using Temoto.Protocol;

namespace Temoto.Client.Input;

/// <summary>
/// What was typed lately, for checking without looking up at the PC. It follows what's sent, not what the PC did with
/// it: when the caret there may have gone elsewhere (a click, Up, most shortcuts), the next typing starts a new line.
/// Only in memory; never saved.
/// </summary>
public sealed class TypedLine
{
    private const int Longest = 200;
    public const char Enter = '↵', Tab = '⇥';

    private readonly HashSet<PcKey> _held = [];
    private bool _isStale;
    /// <summary>What was last cut or copied, if that was all from here and nothing since can have put something else on the PC's clipboard.</summary>
    private Pasted? _clip;

    /// <summary>A text that's pasted, or only how it ends.</summary>
    private sealed record Pasted(string Text, bool IsAll);

    /// <summary>The caret on the PC may be anywhere: this is only what was typed before that.</summary>
    public bool IsStale => _isStale && Text.Length > 0;

    public string Text { get; private set; } = "";
    /// <summary>The PC's caret; with a selection, its end, which starts <see cref="Selected"/> characters before it.</summary>
    public int Caret { get; private set; }
    public int Selected { get; private set; }
    /// <summary>How many words are selected besides, before everything here.</summary>
    public int Beyond { get; private set; }
    public bool HasSelection => Selected > 0 || Beyond > 0;
    /// <summary>How many characters have fallen off the front in all, the line being too long.</summary>
    public int Dropped { get; private set; }
    /// <summary>The last key or shortcut that typed nothing, such as "Ctrl+C".</summary>
    public string? LastKey { get; private set; }

    private bool Ctrl => _held.Contains(PcKey.Ctrl);
    private bool HasShortcut => Ctrl || _held.Contains(PcKey.Alt) || _held.Contains(PcKey.Win);

    /// <summary>Takes in something sent; true if there's something new to show.</summary>
    public bool Observe(Message message)
    {
        switch (message)
        {
            case Message.Text t when HasShortcut:
                if (_held.Contains(PcKey.Win))
                    _clip = null; // Win+V or Win+Shift+S, say
                if (Ctrl && t.Value is "c" or "C" or "x" or "X")
                    _clip = Selected > 0 && Beyond == 0 ? new(Text.Substring(Caret - Selected, Selected), true) : null;
                if (_clip is not null && _held.Count == 1 && Ctrl && t.Value is "v" or "V")
                {
                    Insert(_clip);
                    return true;
                }
                if (HasSelection && Ctrl && t.Value is "x" or "X")
                {
                    RemoveSelected();
                    Name("X");
                    return true;
                }
                if (!(Ctrl && t.Value is "c" or "C"))
                    Select(0, 0);
                Name(t.Value == " " ? "Space" : t.Value.ToUpperInvariant());
                _isStale |= !(Ctrl && t.Value is "c" or "C"); // copying leaves the caret be
                return true;
            case Message.Text t:
                Insert(t.Value);
                return true;
            case Message.ShowWindow or Message.Button { Down: true }:
                if (message is Message.Button { Which: MouseButton.Right })
                    _clip = null; // its menu has Copy
                var (wasStale, hadSelection) = (IsStale, HasSelection);
                Select(0, 0);
                _isStale = true;
                return IsStale != wasStale || hadSelection;
            case Message.Key { Which: PcKey.Shift or PcKey.Ctrl or PcKey.Alt or PcKey.Win } k:
                if (k.Down)
                    _held.Add(k.Which);
                else
                    _held.Remove(k.Which);
                return false;
            case Message.Key { Down: true } k:
                Press(k.Which);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// How many places to move on the PC to get to one in the text, or 0 if it can't be known. Not past a Tab: that
    /// usually went on to another box.
    /// </summary>
    public int StepsTo(int place)
    {
        if (_isStale || HasShortcut || _held.Contains(PcKey.Shift))
            return 0;
        var first = Caret == 0 ? 0 : Text.LastIndexOf(Tab, Caret - 1) + 1;
        var last = Text.IndexOf(Tab, Caret);
        place = Math.Clamp(place, first, last < 0 ? Text.Length : last);
        var steps = 0;
        for (var at = Caret; at < place; at = After(at))
            steps++;
        for (var at = Caret; at > place; at = Before(at))
            steps--;
        return steps;
    }

    public void Clear() => (Text, Caret, LastKey, _isStale, Selected, Beyond) = ("", 0, null, false, 0, 0);

    /// <summary>Something from the PC's clipboard history was pasted; null if only the PC knows what.</summary>
    /// <param name="isAll">Otherwise it's only how it ends, which is as much as there's room for here.</param>
    public void Paste(string? text, bool isAll = true)
    {
        _clip = text is null ? null : new(text.Replace('\n', Enter).Replace('\t', Tab), isAll);
        if (_clip is not null)
        {
            Insert(_clip);
            return;
        }
        Select(0, 0);
        LastKey = "Paste";
        _isStale = true;
    }

    /// <summary>What's now selected on the PC, back from the caret: characters here, and words before all of them.</summary>
    public void Select(int characters, int beyond) => (Selected, Beyond) = (characters, beyond);

    /// <summary>
    /// How far before the caret each word starts, the nearest first, and whether they're all there can be: not past a
    /// Tab, as that usually went on to another box. An Enter counts as a word.
    /// </summary>
    public (IReadOnlyList<int> Lengths, bool HasEnd) WordsBefore()
    {
        if (_isStale)
            return ([], false);
        List<int> lengths = [];
        var at = Caret;
        while (at > 0 && Text[at - 1] != Tab)
        {
            if (Text[at - 1] == Enter)
            {
                at--;
            }
            else
            {
                while (at > 0 && !char.IsLetterOrDigit(Text[at - 1]) && Text[at - 1] is not (Enter or Tab))
                    at--;
                while (at > 0 && char.IsLetterOrDigit(Text[at - 1]))
                    at--;
            }
            lengths.Add(Caret - at);
        }
        return (lengths, at > 0);
    }

    private void Press(PcKey key)
    {
        var isPlain = !_held.Contains(PcKey.Shift) && !_held.Contains(PcKey.Alt) && !_held.Contains(PcKey.Win);
        if (HasSelection && PressOnSelection(key, isPlain && !Ctrl))
            return;
        switch (key)
        {
            case PcKey.Enter when !HasShortcut:
                Insert(Enter.ToString());
                return;
            case PcKey.Tab when isPlain && !Ctrl:
                Insert(Tab.ToString());
                return;
            case PcKey.Backspace when !_isStale && !_held.Contains(PcKey.Alt):
                Remove(Ctrl ? WordLeft() : Before(Caret), Caret);
                return;
            case PcKey.Delete when !_isStale && isPlain:
                Remove(Caret, Ctrl ? WordRight() : After(Caret));
                return;
            case PcKey.Left when !_isStale && isPlain:
                Caret = Ctrl ? WordLeft() : Before(Caret);
                LastKey = null;
                return;
            case PcKey.Right when !_isStale && isPlain:
                Caret = Ctrl ? WordRight() : After(Caret);
                LastKey = null;
                return;
        }
        Name(key switch
        {
            PcKey.Escape => "Esc",
            PcKey.PageUp => "PgUp",
            PcKey.PageDown => "PgDn",
            PcKey.PrintScreen => "PrtSc",
            PcKey.VolumeUp => "Vol +",
            PcKey.VolumeDown => "Vol −",
            PcKey.PlayPause => "Play",
            PcKey.NextTrack => "Next",
            PcKey.PreviousTrack => "Previous",
            PcKey.Left => "←",
            PcKey.Right => "→",
            PcKey.Up => "↑",
            PcKey.Down => "↓",
            _ => key.ToString(),
        });
        _isStale |= !IsElsewhere(key);
    }

    /// <summary>It does nothing to where the caret is.</summary>
    private static bool IsElsewhere(PcKey key) => key is PcKey.VolumeUp or PcKey.VolumeDown or PcKey.Mute or PcKey.PlayPause or PcKey.NextTrack or PcKey.PreviousTrack or PcKey.PrintScreen;

    /// <summary>What a key does to a selection; true if that's all it does.</summary>
    private bool PressOnSelection(PcKey key, bool isPlain)
    {
        switch (key)
        {
            case PcKey.Backspace or PcKey.Delete:
                RemoveSelected();
                return true;
            case PcKey.Enter:
                RemoveSelected();
                return false;
            case PcKey.Left when isPlain:
                if (Beyond > 0)
                    Clear(); // before all that's known, which is as good as nothing
                else
                    (Caret, LastKey) = (Caret - Selected, null);
                Select(0, 0);
                return true;
            case PcKey.Right when isPlain:
                Select(0, 0);
                LastKey = null;
                return true;
            case var _ when IsElsewhere(key):
                return false;
            default:
                Select(0, 0);
                return false;
        }
    }

    private void RemoveSelected()
    {
        var from = Beyond > 0 ? 0 : Caret - Selected;
        Select(0, 0);
        Remove(from, Caret);
    }

    private void Insert(Pasted pasted)
    {
        if (!pasted.IsAll && !_isStale)
        {
            // What was before it is now further back than is known here.
            if (HasSelection)
                RemoveSelected();
            Dropped += Caret;
            (Text, Caret) = (Text[Caret..], 0);
        }
        Insert(pasted.Text);
    }

    private void Insert(string text)
    {
        if (_isStale)
            Clear();
        if (HasSelection)
            RemoveSelected();
        LastKey = null;
        Text = Text.Insert(Caret, text);
        Caret += text.Length;
        if (Text.Length <= Longest)
            return;
        var cut = Math.Min(Text.Length - Longest, Caret);
        if (IsInside(cut) && cut < Caret)
            cut++;
        Text = Text[cut..];
        Caret -= cut;
        Dropped += cut;
    }

    // One step is over all of an emoji, which is two characters here.
    private int Before(int place) => Math.Max(0, place - (IsInside(place - 1) ? 2 : 1));
    private int After(int place) => Math.Min(Text.Length, place + (IsInside(place + 1) ? 2 : 1));
    private bool IsInside(int place) => place > 0 && place < Text.Length && char.IsSurrogatePair(Text[place - 1], Text[place]);

    private void Remove(int from, int to)
    {
        LastKey = null;
        Text = Text.Remove(from, to - from);
        Caret = from;
    }

    private void Name(string key)
    {
        PcKey[] order = [PcKey.Win, PcKey.Ctrl, PcKey.Alt, PcKey.Shift];
        LastKey = string.Join('+', [.. order.Where(_held.Contains).Select(k => k.ToString()), key]);
    }

    private int WordLeft()
    {
        var at = Caret;
        while (at > 0 && !char.IsLetterOrDigit(Text[at - 1]))
            at--;
        while (at > 0 && char.IsLetterOrDigit(Text[at - 1]))
            at--;
        return at;
    }

    private int WordRight()
    {
        var at = Caret;
        while (at < Text.Length && char.IsLetterOrDigit(Text[at]))
            at++;
        while (at < Text.Length && !char.IsLetterOrDigit(Text[at]))
            at++;
        return at;
    }
}
