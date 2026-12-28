namespace Temoto.Client.Deck;

/// <summary>The pieces that can be moved around.</summary>
public enum DeckGroup { Keyboard, Pad, Buttons, Wheel }

/// <summary>
/// The groups' order, in lines: in portrait rows from the top, each from left to right; in landscape columns from
/// the left, each from top to bottom. The keyboard and pad are never in the same line, as there isn't room for both.
/// Kept in the settings as text, such as "Pad,Wheel|Buttons|Keyboard".
/// </summary>
public static class Arrangement
{
    public const string DefaultPortrait = "Pad,Wheel|Buttons|Keyboard";
    public const string DefaultLandscape = "Keyboard|Pad,Buttons|Wheel";

    /// <summary>Reads one, falling back to the usual if it isn't each group exactly once.</summary>
    public static List<List<DeckGroup>> Read(string? text, bool isPortrait)
    {
        List<List<DeckGroup>> lines = [];
        foreach (var line in (text ?? "").Split('|'))
        {
            List<DeckGroup> groups = [];
            foreach (var name in line.Split(','))
            {
                if (Enum.TryParse<DeckGroup>(name, out var group) && Enum.IsDefined(group))
                    groups.Add(group);
            }
            lines.Add(groups);
        }
        if (!lines.Any(l => l.Contains(DeckGroup.Wheel)))
            lines = WithWheel(lines, isPortrait);
        var all = lines.SelectMany(l => l).ToList();
        var isWhole = all.Count == 4 && all.Distinct().Count() == 4 && lines.All(l => l.Count > 0) && Fits(lines, isPortrait);
        return isWhole ? lines : Read(isPortrait ? DefaultPortrait : DefaultLandscape, isPortrait);
    }

    // Up to 0.2 the wheel was part of the pad, and portrait was a single column.
    private static List<List<DeckGroup>> WithWheel(List<List<DeckGroup>> lines, bool isPortrait)
    {
        if (isPortrait)
            return [.. lines.SelectMany(l => l).Select(g => g == DeckGroup.Pad ? new List<DeckGroup> { g, DeckGroup.Wheel } : [g])];
        var pad = lines.FindIndex(l => l.Contains(DeckGroup.Pad));
        lines.Insert(pad + 1, [DeckGroup.Wheel]);
        return lines;
    }

    // Landscape isn't tall enough for the keyboard with more than one other, either.
    private static bool Fits(List<List<DeckGroup>> lines, bool isPortrait) =>
        !lines.Any(l => l.Contains(DeckGroup.Keyboard) && (l.Contains(DeckGroup.Pad) || (!isPortrait && l.Count > 2)));

    public static string Write(IEnumerable<IEnumerable<DeckGroup>> lines) => string.Join('|', lines.Select(l => string.Join(',', l)));

    /// <summary>The quick swap: columns change sides; in portrait the keyboard, with what's beside it, goes to the other end.</summary>
    public static string Swap(string? text, bool isPortrait)
    {
        var lines = Read(text, isPortrait);
        if (!isPortrait)
        {
            lines.Reverse();
            return Write(lines);
        }
        var keyboard = lines.Find(l => l.Contains(DeckGroup.Keyboard))!;
        var toTop = lines.IndexOf(keyboard) > 0;
        lines.Remove(keyboard);
        lines.Insert(toTop ? 0 : lines.Count, keyboard);
        return Write(lines);
    }

    /// <summary>Everywhere a group could be put, the others keeping their order.</summary>
    public static List<string> Moves(string? text, DeckGroup group, bool isPortrait)
    {
        var rest = Read(text, isPortrait);
        foreach (var line in rest)
            line.Remove(group);
        rest.RemoveAll(l => l.Count == 0);

        List<string> moves = [];
        for (var l = 0; l < rest.Count; l++)
        {
            for (var at = 0; at <= rest[l].Count; at++)
            {
                var lines = rest.ConvertAll(x => x.ToList());
                lines[l].Insert(at, group);
                if (Fits(lines, isPortrait))
                    moves.Add(Write(lines));
            }
        }
        for (var at = 0; at <= rest.Count; at++)
        {
            var lines = rest.ConvertAll(x => x.ToList());
            lines.Insert(at, [group]);
            moves.Add(Write(lines));
        }
        return moves;
    }
}
