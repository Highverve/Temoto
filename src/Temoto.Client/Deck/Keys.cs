using Temoto.Protocol;

namespace Temoto.Client.Deck;

public enum KeyKind { Character, Space, Pc, Modifier, Layer }
public enum Layer { Letters, Symbols, MoreSymbols, Function, Numbers }

/// <summary>A key: how wide (in tenths of a row), what it shows and what it does.</summary>
public sealed record KeyDef(KeyKind Kind, string Label, double Width = 1)
{
    /// <summary>Offered on holding the key; the first is also its corner hint.</summary>
    public IReadOnlyList<string> Alternates { get; init; } = [];
    public PcKey Pc { get; init; }
    public Layer Target { get; init; }
    public Icon Icon { get; init; }
    /// <summary>Drawn a shade back: everything that doesn't type a character.</summary>
    public bool IsSpecial => Kind is not (KeyKind.Character or KeyKind.Space);
    public bool Repeats => Kind == KeyKind.Pc && Pc is PcKey.Backspace or PcKey.Delete or PcKey.Left or PcKey.Right or PcKey.Up or PcKey.Down
        or PcKey.PageUp or PcKey.PageDown or PcKey.Tab or PcKey.VolumeUp or PcKey.VolumeDown;
}

/// <summary>One thumb's part of a radial keyboard: rows above, two circles of keys around Space, and a row below.</summary>
public sealed record RadialHalf(IReadOnlyList<IReadOnlyList<KeyDef>> Above, IReadOnlyList<KeyDef> Inner, IReadOnlyList<KeyDef> Outer, IReadOnlyList<KeyDef> Below);

/// <summary>What's on each row, by layer, laid out as on Gboard with a row of PC keys above.</summary>
public static class KeyboardLayers
{
    private static readonly Dictionary<char, string> Accented = new()
    {
        ['e'] = "éèêëē", ['y'] = "ýÿ", ['u'] = "úùûüū", ['i'] = "íìîïī", ['o'] = "óòôöõø", ['a'] = "áàâäãåæ",
        ['s'] = "ßš", ['c'] = "çč", ['n'] = "ñń", ['z'] = "žź",
    };

    public static IReadOnlyList<IReadOnlyList<KeyDef>> Rows(Layer layer, bool numberRow, bool isSplit = false)
    {
        List<IReadOnlyList<KeyDef>> rows =
        [
            [
                Pc("Esc", PcKey.Escape), Pc("Tab", PcKey.Tab),
                Modifier("Ctrl", PcKey.Ctrl), Modifier("Alt", PcKey.Alt), Modifier("Win", PcKey.Win),
                layer == Layer.Function ? To("abc", Layer.Letters, 1) : To("Fn", Layer.Function, 1),
                Pc("", PcKey.Left, Icon.Left), Pc("", PcKey.Up, Icon.Up), Pc("", PcKey.Down, Icon.Down), Pc("", PcKey.Right, Icon.Right),
            ],
        ];
        if (numberRow)
            rows.Add(Characters("1234567890"));
        rows.AddRange(layer switch
        {
            Layer.Letters => Letters(),
            Layer.Symbols => Symbols(),
            Layer.MoreSymbols => MoreSymbols(),
            Layer.Numbers => isSplit ? SplitNumbers() : Numbers(),
            _ => Function(),
        });
        return rows;
    }

    /// <summary>A row in two halves, five wide each, or less where it had fewer keys. Space goes to both.</summary>
    public static (IReadOnlyList<KeyDef> Left, IReadOnlyList<KeyDef> Right) Split(IReadOnlyList<KeyDef> row)
    {
        var space = row.ToList().FindIndex(k => k.Kind == KeyKind.Space);
        if (space >= 0)
        {
            // It fills up each half, whatever else that has.
            KeyDef Fill(IEnumerable<KeyDef> others) => row[space] with { Width = 5 - others.Sum(k => k.Width) };
            return ([.. row.Take(space), Fill(row.Take(space))], [Fill(row.Skip(space + 1)), .. row.Skip(space + 1)]);
        }
        var left = row.Take((row.Count + 1) / 2).ToList();
        var right = row.Skip(left.Count).ToList();
        // What's at the outer ends, Shift and Backspace, makes up for the halves not being even.
        if (left[0].IsSpecial)
            left[0] = left[0] with { Width = 5 - left.Skip(1).Sum(k => k.Width) };
        if (right[^1].IsSpecial)
            right[^1] = right[^1] with { Width = 5 - right.SkipLast(1).Sum(k => k.Width) };
        return (left, right);
    }

    // Clockwise, beginning just left of the top. The twelve commonest letters are the inner ones, each on the side and
    // about in the direction that it has on an ordinary keyboard.
    private static readonly Dictionary<Layer, (string Inner, string Outer)[]> Circles = new()
    {
        [Layer.Letters] = [("ertdsa", "qwfgvcxz"), ("uiolnh", "ypk.,mbj")],
        [Layer.Symbols] = [("12345,", "@#$&-+*\""), ("67890.", "()/':;!?")],
        [Layer.MoreSymbols] = [("~`|=^\\", "_%°•√π÷×"), ("{}[]<>", "£¢€¥©®™✓")],
    };

    /// <summary>What a radial keyboard has for each thumb.</summary>
    public static IReadOnlyList<RadialHalf> Radial(Layer layer, bool numberRow)
    {
        var rows = Rows(layer, numberRow);
        var tops = rows.Take(numberRow ? 2 : 1).Select(Split).ToList();
        var known = rows.SelectMany(r => r).Where(k => k.Kind == KeyKind.Character).DistinctBy(k => k.Label).ToDictionary(k => k.Label);
        KeyDef[] Find(string characters) => [.. characters.Select(c => known.GetValueOrDefault(c.ToString()) ?? new KeyDef(KeyKind.Character, c.ToString()))];
        var keys = rows.Skip(tops.Count).SelectMany(r => r).ToList();
        KeyDef[] below = layer == Layer.Function ? [To("?123", Layer.Symbols), Modifier("", PcKey.Shift, icon: Icon.Shift)]
            : layer == Layer.Symbols ? [rows[^1][0], rows[^2][0], ToNumbers()] : [rows[^1][0], rows[^2][0]];
        return
        [
            .. Enumerable.Range(0, 2).Select(i => new RadialHalf(
                [.. tops.Select(t => i == 0 ? t.Left : t.Right)],
                layer == Layer.Function ? [.. keys.Skip(i * 6).Take(6)] : Find(Circles[layer][i].Inner),
                layer == Layer.Function ? [.. keys.Skip(12 + i * 6).Take(6)] : Find(Circles[layer][i].Outer),
                i == 0 ? below : [Pc("", PcKey.Enter, Icon.Enter), Backspace()])),
        ];
    }

    private static IEnumerable<IReadOnlyList<KeyDef>> Letters() =>
    [
        Characters("qwertyuiop", "1234567890"),
        Characters("asdfghjkl", "@#$_&-+()"),
        [Modifier("", PcKey.Shift, 1.5, Icon.Shift), .. Characters("zxcvbnm", "*\"':;!?"), Backspace()],
        Bottom(To("?123", Layer.Symbols), ",", "."),
    ];

    private static IEnumerable<IReadOnlyList<KeyDef>> Symbols() =>
    [
        Characters("1234567890"),
        Characters("@#$_&-+()/"),
        [To("=\\<", Layer.MoreSymbols), .. Characters("*\"':;!?"), Backspace()],
        [To("ABC", Layer.Letters), .. Characters(","), ToNumbers(), new(KeyKind.Space, "", 4), .. Characters("."), Pc("", PcKey.Enter, Icon.Enter, 1.5)],
    ];

    // In a PC keyboard's order, which is a calculator's too, with the digits the widest.
    private static IEnumerable<IReadOnlyList<KeyDef>> Numbers() =>
    [
        [.. Wide("%", 1.25), .. Wide("789", 2), .. Wide("/", 1.25), Pc("", PcKey.Backspace, Icon.Backspace, 1.5)],
        [.. Wide("(", 1.25), .. Wide("456", 2), .. Wide("*", 1.25), .. Wide("-", 1.5)],
        [.. Wide(")", 1.25), .. Wide("123", 2), .. Wide("=", 1.25), .. Wide("+", 1.5)],
        [To("ABC", Layer.Letters, 1.25), .. Wide(",0.", 2), Pc("", PcKey.Enter, Icon.Enter, 2.75)],
    ];

    // The digits are the right thumb's, and each row is as many keys in both halves.
    private static IEnumerable<IReadOnlyList<KeyDef>> SplitNumbers() =>
    [
        [.. Wide("+-*/", 1.25), .. Wide("789", 1.25), Pc("", PcKey.Backspace, Icon.Backspace, 1.25)],
        [.. Wide("()%=", 1.25), .. Wide("456,", 1.25)],
        [.. Wide("$€:#", 1.25), .. Wide("123.", 1.25)],
        [To("ABC", Layer.Letters, 2.5), Pc("Tab", PcKey.Tab, width: 2.5), .. Wide("0", 2.5), Pc("", PcKey.Enter, Icon.Enter, 2.5)],
    ];

    private static IEnumerable<IReadOnlyList<KeyDef>> MoreSymbols() =>
    [
        Characters("~`|•√π÷×¶∆"),
        Characters("£¢€¥^°={}\\"),
        [To("?123", Layer.Symbols), .. Characters("%©®™✓[]"), Backspace()],
        Bottom(To("ABC", Layer.Letters), "<", ">"),
    ];

    private static IEnumerable<IReadOnlyList<KeyDef>> Function() =>
    [
        Keys((PcKey.F1, "F1"), (PcKey.F2, "F2"), (PcKey.F3, "F3"), (PcKey.F4, "F4"), (PcKey.F5, "F5"), (PcKey.F6, "F6")),
        Keys((PcKey.F7, "F7"), (PcKey.F8, "F8"), (PcKey.F9, "F9"), (PcKey.F10, "F10"), (PcKey.F11, "F11"), (PcKey.F12, "F12")),
        Keys((PcKey.Insert, "Ins"), (PcKey.Home, "Home"), (PcKey.PageUp, "PgUp"), (PcKey.PrintScreen, "PrtSc"), (PcKey.VolumeDown, "Vol −"), (PcKey.VolumeUp, "Vol +")),
        Keys((PcKey.Delete, "Del"), (PcKey.End, "End"), (PcKey.PageDown, "PgDn"), (PcKey.PlayPause, "Play"), (PcKey.Mute, "Mute"), (PcKey.Enter, "Enter")),
    ];

    private static KeyDef[] Bottom(KeyDef first, string left, string right) =>
    [
        first, new(KeyKind.Character, left), new(KeyKind.Space, "", 5), new(KeyKind.Character, right),
        Pc("", PcKey.Enter, Icon.Enter, 1.5),
    ];

    private static KeyDef[] Characters(string characters, string? hints = null) =>
        [.. characters.Select((c, i) => new KeyDef(KeyKind.Character, c.ToString())
        {
            Alternates = hints is null ? [] : [hints[i].ToString(), .. Accented.GetValueOrDefault(c, "").Select(a => a.ToString())],
        })];

    private static KeyDef[] Keys(params (PcKey Key, string Label)[] keys) => [.. keys.Select(k => Pc(k.Label, k.Key, width: 10.0 / keys.Length))];
    private static KeyDef Pc(string label, PcKey key, Icon icon = Icon.None, double width = 1) => new(KeyKind.Pc, label, width) { Pc = key, Icon = icon };
    private static KeyDef Modifier(string label, PcKey key, double width = 1, Icon icon = Icon.None) => new(KeyKind.Modifier, label, width) { Pc = key, Icon = icon };
    private static KeyDef To(string label, Layer layer, double width = 1.5) => new(KeyKind.Layer, label, width) { Target = layer };
    private static KeyDef ToNumbers() => To("", Layer.Numbers, 1) with { Icon = Icon.Numbers };
    private static IEnumerable<KeyDef> Wide(string characters, double width) => Characters(characters).Select(k => k with { Width = width });
    private static KeyDef Backspace() => Pc("", PcKey.Backspace, Icon.Backspace, 1.5);
}
