using Temoto.Protocol;

namespace Temoto.Client.Settings;

/// <summary>A button that presses keys on the PC, or types a text there.</summary>
/// <param name="Icon">One of the <see cref="Deck.MaterialIcons"/>; without it there's just the name.</param>
/// <param name="Keys">A <see cref="KeyCombo"/>, as text.</param>
/// <param name="Text">What to type, if it's that rather than keys.</param>
public sealed record Shortcut(string Name, string? Icon = null, string? Keys = null, string? Text = null)
{
    public const int LongestText = 1000;

    private static readonly Shortcut Undo = new("Undo", "undo", "Ctrl+z"), Redo = new("Redo", "redo", "Ctrl+y"), Cut = new("Cut", "content_cut", "Ctrl+x"),
        Copy = new("Copy", "content_copy", "Ctrl+c"), Paste = new("Paste", "content_paste", "Ctrl+v"), Save = new("Save", "save", "Ctrl+s"),
        Find = new("Find", "search", "Ctrl+f"), SelectAll = new("Select all", "select_all", "Ctrl+a"), SnapLeft = new("Snap left", "align_horizontal_left", "Win+Left"),
        SnapRight = new("Snap right", "align_horizontal_right", "Win+Right"), Desktop = new("Desktop", "desktop_windows", "Win+d"), Screenshot = new("Screenshot", "screenshot_monitor", "Win+Shift+s");

    /// <summary>What there is until something's changed.</summary>
    public static readonly IReadOnlyList<Shortcut> Usual = [Undo, Redo, Cut, Copy, Paste, Save, Find, SelectAll, SnapLeft, SnapRight, Desktop, Screenshot];

    /// <summary>Some to add at once.</summary>
    public static readonly IReadOnlyList<(string Name, IReadOnlyList<Shortcut> Shortcuts)> Sets =
    [
        ("Editing", [Undo, Redo, Cut, Copy, Paste, Save, Find, SelectAll]),
        ("Windows",
        [
            SnapLeft, SnapRight, new("Maximize", "fullscreen", "Win+Up"), new("Close", "close", "Alt+F4"), Desktop, new("Task view", "view_carousel", "Win+Tab"),
            new("Desktop left", "arrow_back", "Ctrl+Win+Left"), new("Desktop right", "arrow_forward", "Ctrl+Win+Right"), Screenshot,
        ]),
        ("Browser",
        [
            new("New tab", "add", "Ctrl+t"), new("Close tab", "tab_unselected", "Ctrl+w"), new("Reopen tab", "restore_page", "Ctrl+Shift+t"), new("Next tab", "keyboard_tab", "Ctrl+Tab"),
            new("Back", "arrow_back", "Alt+Left"), new("Forward", "arrow_forward", "Alt+Right"), new("Reload", "refresh", "F5"), new("Address", "link", "Ctrl+l"),
        ]),
        ("Media",
        [
            new("Previous", "skip_previous", "PreviousTrack"), new("Play", "play_arrow", "PlayPause"), new("Next", "skip_next", "NextTrack"),
            new("Mute", "volume_off", "Mute"), new("Quieter", "volume_down", "VolumeDown"), new("Louder", "volume_up", "VolumeUp"),
        ]),
    ];

    /// <summary>What it does, in a few words.</summary>
    public string Detail => Text is null ? KeyCombo.Parse(Keys)?.ToString() ?? "No key yet" : Text.Length == 0 ? "No text yet" : $"Types “{Text.ReplaceLineEndings(" ")}”";
}

/// <summary>A key with any of Ctrl, Alt, Shift and Win. <paramref name="Key"/> is a character, or a <see cref="PcKey"/> by its name.</summary>
public sealed record KeyCombo(string Key, bool Ctrl = false, bool Alt = false, bool Shift = false, bool Win = false)
{
    /// <summary>All there are to choose from, and what each is called.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Choices =
    [
        .. "abcdefghijklmnopqrstuvwxyz".Select(c => (c.ToString(), c.ToString().ToUpperInvariant())),
        .. "0123456789".Select(c => (c.ToString(), c.ToString())),
        .. "-=[]\\;',./`+".Select(c => (c.ToString(), c.ToString())),
        ("Enter", "Enter"), ("Space", "Space"), ("Tab", "Tab"), ("Escape", "Esc"), ("Backspace", "Backspace"), ("Delete", "Delete"), ("Insert", "Insert"),
        ("Left", "←"), ("Up", "↑"), ("Down", "↓"), ("Right", "→"), ("Home", "Home"), ("End", "End"), ("PageUp", "Page Up"), ("PageDown", "Page Down"), ("PrintScreen", "Print Screen"),
        .. Enumerable.Range(1, 12).Select(i => ($"F{i}", $"F{i}")),
        ("PlayPause", "Play"), ("PreviousTrack", "Previous"), ("NextTrack", "Next"), ("Mute", "Mute"), ("VolumeDown", "Volume −"), ("VolumeUp", "Volume +"),
    ];

    /// <summary>Null for a character.</summary>
    public PcKey? Pc => Key.Length > 1 ? Enum.Parse<PcKey>(Key) : null;

    public IEnumerable<PcKey> Modifiers
    {
        get
        {
            if (Win)
                yield return PcKey.Win;
            if (Ctrl)
                yield return PcKey.Ctrl;
            if (Alt)
                yield return PcKey.Alt;
            if (Shift)
                yield return PcKey.Shift;
        }
    }

    /// <summary>Reads such as "Ctrl+Shift+t"; null if it's not one.</summary>
    public static KeyCombo? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var combo = new KeyCombo("");
        while (true)
        {
            // Not by splitting: "Ctrl++" is one too.
            var end = text.IndexOf('+', 1 < text.Length ? 1 : 0);
            var next = end < 1 ? null : text[..end] switch
            {
                "Ctrl" => combo with { Ctrl = true },
                "Alt" => combo with { Alt = true },
                "Shift" => combo with { Shift = true },
                "Win" => combo with { Win = true },
                _ => null,
            };
            if (next is null)
                return Choices.Any(c => c.Key == text) ? combo with { Key = text } : null;
            (combo, text) = (next, text[(end + 1)..]);
        }
    }

    /// <summary>As <see cref="Parse"/> reads it.</summary>
    public string Write() => string.Join('+', [.. Modifiers.Select(m => m.ToString()), Key]);

    public override string ToString() => string.Join(" + ", [.. Modifiers.Select(m => m.ToString()), Choices.First(c => c.Key == Key).Label]);
}
