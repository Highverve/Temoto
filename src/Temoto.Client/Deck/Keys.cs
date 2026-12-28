using Temoto.Protocol;

namespace Temoto.Client.Deck;

public enum KeyKind { Character, Space, Pc, Modifier, Layer }
public enum Layer { Letters, Symbols, MoreSymbols, Function }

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

/// <summary>What's on each row, by layer, laid out as on Gboard with a row of PC keys above.</summary>
public static class KeyboardLayers
{
    private static readonly Dictionary<char, string> Accented = new()
    {
        ['e'] = "éèêëē", ['y'] = "ýÿ", ['u'] = "úùûüū", ['i'] = "íìîïī", ['o'] = "óòôöõø", ['a'] = "áàâäãåæ",
        ['s'] = "ßš", ['c'] = "çč", ['n'] = "ñń", ['z'] = "žź",
    };

    public static IReadOnlyList<IReadOnlyList<KeyDef>> Rows(Layer layer, bool numberRow)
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
            _ => Function(),
        });
        return rows;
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
        Bottom(To("ABC", Layer.Letters), ",", "."),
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
    private static KeyDef Backspace() => Pc("", PcKey.Backspace, Icon.Backspace, 1.5);
}
