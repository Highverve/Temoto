using Temoto.Protocol;

namespace Temoto.Client.Input;

/// <summary>
/// Selects the words before the PC's caret, one after another, as with Shift and the arrows. Those in the
/// <see cref="TypedLine"/> go by their letters, which any program counts alike; those before it, by the PC's own idea of a word.
/// </summary>
/// <param name="send">Straight to the PC: the line is told by <see cref="TypedLine.Select"/> instead.</param>
public sealed class WordSelection
{
    private const int MostBeyond = 300;

    private readonly Action<Message> _send;
    private readonly TypedLine _line;
    private readonly IReadOnlyList<int> _lengths;
    private int _letters, _beyond;

    public WordSelection(Action<Message> send, TypedLine line)
    {
        (_send, _line) = (send, line);
        LetGo(send, line);
        (_lengths, var hasEnd) = line.WordsBefore();
        Most = _lengths.Count + (hasEnd ? 0 : MostBeyond);
    }

    /// <summary>How many words there may be.</summary>
    public int Most { get; }
    public int Words { get; private set; }

    /// <summary>Selects this many words; true if that's a change.</summary>
    public bool SelectTo(int words)
    {
        words = Math.Clamp(words, 0, Most);
        if (words == Words)
            return false;
        if (_line.IsStale)
            _line.Clear(); // that text is somewhere else
        var known = Math.Min(words, _lengths.Count);
        var (letters, beyond) = (known == 0 ? 0 : _lengths[known - 1], words - known);
        if (_beyond > 0 && beyond == 0)
        {
            LetGo(_send, _line);
            (_letters, _beyond) = (0, 0);
        }
        Hold([PcKey.Shift], letters > _letters ? PcKey.Left : PcKey.Right, Math.Abs(letters - _letters));
        Hold([PcKey.Ctrl, PcKey.Shift], beyond > _beyond ? PcKey.Left : PcKey.Right, Math.Abs(beyond - _beyond));
        (_letters, _beyond, Words) = (letters, beyond, words);
        _line.Select(letters, beyond);
        return true;
    }

    /// <summary>
    /// Ends the line's selection with the caret back where it was. Right alone would do in most programs, but Windows'
    /// old text boxes go one on from the selection's start; and some stop short on the way back by words. So first it's
    /// brought down to its last letter or so, from where one Right is the same in all of them.
    /// </summary>
    public static void LetGo(Action<Message> send, TypedLine line)
    {
        if (!line.HasSelection)
            return;
        Hold(send, [PcKey.Ctrl, PcKey.Shift], PcKey.Right, line.Beyond);
        Hold(send, [PcKey.Shift], line.Selected > 0 ? PcKey.Right : PcKey.Left, Math.Abs(line.Selected - 1));
        Tap(send, PcKey.Right);
        line.Select(0, 0);
    }

    private void Hold(PcKey[] modifiers, PcKey key, int times) => Hold(_send, modifiers, key, times);

    private static void Hold(Action<Message> send, PcKey[] modifiers, PcKey key, int times)
    {
        if (times == 0)
            return;
        foreach (var modifier in modifiers)
            send(new Message.Key(modifier, true));
        for (var i = 0; i < times; i++)
            Tap(send, key);
        foreach (var modifier in modifiers.Reverse())
            send(new Message.Key(modifier, false));
    }

    private static void Tap(Action<Message> send, PcKey key)
    {
        send(new Message.Key(key, true));
        send(new Message.Key(key, false));
    }
}
