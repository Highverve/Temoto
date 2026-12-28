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

    /// <summary>The caret on the PC may be anywhere: this is only what was typed before that.</summary>
    public bool IsStale => _isStale && Text.Length > 0;

    public string Text { get; private set; } = "";
    public int Caret { get; private set; }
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
                Name(t.Value == " " ? "Space" : t.Value.ToUpperInvariant());
                _isStale |= !(Ctrl && t.Value is "c" or "C"); // copying leaves the caret be
                return true;
            case Message.Text t:
                Insert(t.Value);
                return true;
            case Message.Button { Down: true }:
                var wasStale = IsStale;
                _isStale = true;
                return IsStale != wasStale;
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
        return Math.Clamp(place, first, last < 0 ? Text.Length : last) - Caret;
    }

    public void Clear() => (Text, Caret, LastKey, _isStale) = ("", 0, null, false);

    private void Press(PcKey key)
    {
        var isPlain = !_held.Contains(PcKey.Shift) && !_held.Contains(PcKey.Alt) && !_held.Contains(PcKey.Win);
        switch (key)
        {
            case PcKey.Enter when !HasShortcut:
                Insert(Enter.ToString());
                return;
            case PcKey.Tab when isPlain && !Ctrl:
                Insert(Tab.ToString());
                return;
            case PcKey.Backspace when !_isStale && !_held.Contains(PcKey.Alt):
                Remove(Ctrl ? WordLeft() : Math.Max(0, Caret - 1), Caret);
                return;
            case PcKey.Delete when !_isStale && isPlain:
                Remove(Caret, Ctrl ? WordRight() : Math.Min(Text.Length, Caret + 1));
                return;
            case PcKey.Left when !_isStale && isPlain:
                Caret = Ctrl ? WordLeft() : Math.Max(0, Caret - 1);
                LastKey = null;
                return;
            case PcKey.Right when !_isStale && isPlain:
                Caret = Ctrl ? WordRight() : Math.Min(Text.Length, Caret + 1);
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
            PcKey.Left => "←",
            PcKey.Right => "→",
            PcKey.Up => "↑",
            PcKey.Down => "↓",
            _ => key.ToString(),
        });
        _isStale |= key is not (PcKey.VolumeUp or PcKey.VolumeDown or PcKey.Mute or PcKey.PlayPause or PcKey.PrintScreen);
    }

    private void Insert(string text)
    {
        if (_isStale)
            Clear();
        LastKey = null;
        Text = Text.Insert(Caret, text);
        Caret += text.Length;
        if (Text.Length <= Longest)
            return;
        var cut = Math.Min(Text.Length - Longest, Caret);
        Text = Text[cut..];
        Caret -= cut;
        Dropped += cut;
    }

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
