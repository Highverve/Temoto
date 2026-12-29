namespace Temoto.Client.Deck;

/// <summary>The pieces that can be moved around. KeyboardRight and Typed are only apart when the keyboard is split, and then Keyboard is its left half.</summary>
public enum DeckGroup { Keyboard, Pad, Buttons, Wheel, Apps, KeyboardRight, Typed, Shortcuts, Volume }

/// <summary>
/// The groups' order, in lines: in portrait rows from the top, each from left to right; in landscape columns from
/// the left, each from top to bottom. The keyboard and pad are never in the same line, as there isn't room for both.
/// The apps, shortcuts and volume came later, and are only in it once they've been added. Kept in the settings as text, such as "Pad,Wheel|Buttons|Keyboard".
/// A split keyboard, in landscape only, has an arrangement of its own, with each half and the typed text in it.
/// </summary>
public static class Arrangement
{
    public const string DefaultPortrait = "Pad,Wheel|Buttons|Keyboard";
    public const string DefaultLandscape = "Keyboard|Pad,Buttons|Wheel";
    private const int MostInLine = 3;

    /// <summary>Reads one, falling back to the usual if it isn't each group exactly once, but for those that came later.</summary>
    public static List<List<DeckGroup>> Read(string? text, bool isPortrait, bool isSplit = false)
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
        if (!isSplit && !lines.Any(l => l.Contains(DeckGroup.Wheel)))
            lines = WithWheel(lines, isPortrait);
        var all = lines.SelectMany(l => l).ToList();
        var needed = Enum.GetValues<DeckGroup>().Where(g => !IsLater(g) && (isSplit || g is not (DeckGroup.KeyboardRight or DeckGroup.Typed)));
        var isWhole = all.Where(g => !IsLater(g)).Order().SequenceEqual(needed) && all.Distinct().Count() == all.Count && lines.All(l => l.Count > 0) && Fits(lines, isPortrait);
        return isWhole ? lines : isSplit ? Read(Split(null), isPortrait, isSplit) : Read(isPortrait ? DefaultPortrait : DefaultLandscape, isPortrait);
    }

    /// <summary>What a landscape arrangement becomes when its keyboard is first split: half at each end, and the typed text over the pad.</summary>
    public static string Split(string? text)
    {
        var lines = Read(text, isPortrait: false);
        SetApart(lines, DeckGroup.Keyboard, MostInLine - 1); // leaving room for the typed text
        lines.RemoveAll(l => l is [DeckGroup.Keyboard]);
        lines.Insert(0, [DeckGroup.Keyboard]);
        lines.Add([DeckGroup.KeyboardRight]);
        var pad = lines.Find(l => l.Contains(DeckGroup.Pad))!;
        (pad.Count < MostInLine ? pad : lines[0]).Insert(0, DeckGroup.Typed);
        return Write(lines);
    }

    /// <summary>Gives a group a line of its own: what was beside it joins the pad, or if that has no room, a line next to it.</summary>
    public static void SetApart(List<List<DeckGroup>> lines, DeckGroup group, int most = MostInLine)
    {
        var at = lines.FindIndex(l => l.Contains(group));
        if (at < 0 || lines[at].Count == 1)
            return;
        var line = lines[at];
        var isBefore = line[0] != group;
        List<DeckGroup> rest = [.. line.Where(g => g != group)];
        line.RemoveAll(g => g != group);
        if (lines.Find(l => l.Contains(DeckGroup.Pad)) is { } pad && pad.Count + rest.Count <= most)
            pad.InsertRange(isBefore ? 0 : pad.Count, rest);
        else
            lines.Insert(isBefore ? at : at + 1, rest);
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

    /// <summary>It's only in an arrangement once it has been added.</summary>
    public static bool IsLater(DeckGroup group) => group is DeckGroup.Apps or DeckGroup.Shortcuts or DeckGroup.Volume;

    public static bool IsKeyboard(DeckGroup group) => group is DeckGroup.Keyboard or DeckGroup.KeyboardRight;

    /// <summary>Whether this group shares a line with the keyboard, or is the keyboard and shares its own, not counting the typed text.</summary>
    public static bool IsBesideKeyboard(string text, DeckGroup group) =>
        text.Split('|').Select(l => l.Split(',').Select(Enum.Parse<DeckGroup>).Where(g => g != DeckGroup.Typed).ToList())
            .Any(l => l.Count > 1 && l.Contains(group) && l.Any(IsKeyboard));

    // Landscape isn't tall enough for the keyboard with more than one other, either, and nothing has room for four.
    private static bool Fits(List<List<DeckGroup>> lines, bool isPortrait) =>
        !lines.Any(l => l.Count(g => IsKeyboard(g) || g == DeckGroup.Pad) > 1 || (!isPortrait && l.Any(IsKeyboard) && l.Count > 2) || l.Count > MostInLine);

    public static string Write(IEnumerable<IEnumerable<DeckGroup>> lines) => string.Join('|', lines.Select(l => string.Join(',', l)));

    /// <summary>
    /// Puts in one that came later, if it isn't yet: by the keyboard (or if it's split, the pad), lying flat, or else in a
    /// line of its own. The volume goes by the wheel, upright like it.
    /// </summary>
    public static string? With(string? text, DeckGroup group, bool isPortrait, bool isSplit = false)
    {
        var lines = Read(text, isPortrait, isSplit);
        if (lines.Any(l => l.Contains(group)))
            return text;
        if (group == DeckGroup.Volume)
        {
            var wheel = lines.FindIndex(l => l.Contains(DeckGroup.Wheel));
            if (isPortrait && lines[wheel].Contains(DeckGroup.Pad) && lines[wheel].Count < MostInLine)
                lines[wheel].Insert(lines[wheel].IndexOf(DeckGroup.Wheel) + 1, group);
            else
                lines.Insert(isPortrait ? wheel : wheel + 1, [group]);
            return Write(lines);
        }
        if (isSplit)
        {
            var pad = lines.FindIndex(l => l.Contains(DeckGroup.Pad));
            if (lines[pad].Count < MostInLine)
                lines[pad].Add(group);
            else
                lines.Insert(pad + 1, [group]);
            return Write(lines);
        }
        var keyboard = lines.FindIndex(l => l.Contains(DeckGroup.Keyboard));
        if (isPortrait)
            lines.Insert(keyboard, [group]);
        else if (lines[keyboard].Count < 2)
            lines[keyboard].Add(group);
        else
            lines.Add([group]);
        return Write(lines);
    }

    /// <summary>The quick swap: columns change sides; in portrait the keyboard, with what's beside it, goes to the other end, or without one all the rows turn round.</summary>
    public static string Swap(string? text, bool isPortrait, bool hasKeyboard = true, bool isSplit = false)
    {
        var lines = Read(text, isPortrait, isSplit);
        if (isSplit) // the halves trade places first, so that each stays by its own hand
            lines = lines.ConvertAll(l => l.ConvertAll(g => g switch { DeckGroup.Keyboard => DeckGroup.KeyboardRight, DeckGroup.KeyboardRight => DeckGroup.Keyboard, _ => g }));
        if (!isPortrait || !hasKeyboard)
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
    public static List<string> Moves(string? text, DeckGroup group, bool isPortrait, bool isSplit = false)
    {
        var rest = Read(text, isPortrait, isSplit);
        // A column with only the typed text in it is mostly empty, so nothing leaves it alone in one.
        var keepsCompany = isSplit && !rest.Any(l => l is [DeckGroup.Typed]);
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
            if (keepsCompany && group == DeckGroup.Typed)
                continue;
            moves.Add(Write(lines));
        }
        return keepsCompany ? [.. moves.Select(WithCompany).Distinct()] : moves;
    }

    // The typed text, if it's alone, goes over the pad, or if that has no room, over half the keyboard.
    private static string WithCompany(string text)
    {
        var lines = Read(text, isPortrait: false, isSplit: true);
        if (lines.Find(l => l is [DeckGroup.Typed]) is not { } alone)
            return text;
        var pad = lines.Find(l => l.Contains(DeckGroup.Pad))!;
        var over = pad.Count < MostInLine ? pad : lines.Find(l => l.Count < 2 && l.Any(IsKeyboard));
        if (over is null)
            return text;
        over.Insert(0, DeckGroup.Typed);
        lines.Remove(alone);
        return Write(lines);
    }
}
