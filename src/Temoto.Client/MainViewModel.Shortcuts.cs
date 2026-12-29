using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Temoto.Client.Deck;
using Temoto.Client.Settings;

namespace Temoto.Client;

/// <summary>A shortcut in the list.</summary>
public sealed record ShortcutRow(int Index, string Name, string Detail, Geometry? Icon);

/// <summary>A key to choose for a shortcut.</summary>
public sealed record KeyOption(string Key, string Label);

// The pages for the shortcuts of the profile in use: all of them, one, and the icons to choose from.
public sealed partial class MainViewModel
{
    private const int IconsAtOnce = 72;

    private int _shortcut;
    /// <summary>The keys as chosen so far, which until there's one besides Ctrl and the like aren't kept.</summary>
    private KeyCombo _combo = new("");
    /// <summary>What it typed, in case it's to be a text again.</summary>
    private string _text = "";
    private List<MaterialIcon> _foundIcons = [];

    public ObservableCollection<ShortcutRow> Shortcuts { get; } = [];
    public ObservableCollection<MaterialIcon> Icons { get; } = [];
    public IReadOnlyList<string> ShortcutSets { get; } = [.. Shortcut.Sets.Select(s => s.Name)];
    public IReadOnlyList<string> ShortcutKinds { get; } = ["Press keys", "Type text"];
    public IReadOnlyList<KeyOption> KeyOptions { get; } = [.. KeyCombo.Choices.Select(c => new KeyOption(c.Key, c.Label))];

    private void InitializeShortcuts()
    {
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ClientSettings.Shortcuts) or nameof(ClientSettings.Profiles))
                RefreshShortcuts();
        };
        RefreshShortcuts();
    }

    private void RefreshShortcuts()
    {
        if (Page is not (SettingsPage.Shortcuts or SettingsPage.Shortcut or SettingsPage.ShortcutIcon))
            return; // and the icons needn't be read before they're seen
        var rows = Settings.Shortcuts.Select((s, i) => new ShortcutRow(i, s.Name, s.Detail, MaterialIcons.Find(s.Icon)?.Shape)).ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= Shortcuts.Count)
                Shortcuts.Add(rows[i]);
            else if (Shortcuts[i] != rows[i])
                Shortcuts[i] = rows[i];
        }
        while (Shortcuts.Count > rows.Count)
            Shortcuts.RemoveAt(Shortcuts.Count - 1);
        foreach (var name in new[]
        {
            nameof(ShortcutsNote), nameof(ShortcutName), nameof(ShortcutDetail), nameof(ShortcutShape), nameof(ShortcutKind), nameof(ShortcutPresses), nameof(ShortcutText),
            nameof(WithCtrl), nameof(WithAlt), nameof(WithShift), nameof(WithWin), nameof(ShortcutKey), nameof(PageTitle),
        })
            OnPropertyChanged(name);
    }

    /// <summary>One of them, or for null all.</summary>
    public void ShowShortcut(int? index)
    {
        ShowSettings(atPc: false);
        if (index is { } one)
            OpenShortcut(one);
        else
            Page = SettingsPage.Shortcuts;
    }

    private void OpenShortcut(int index)
    {
        _shortcut = index;
        var shortcut = Settings.Shortcuts[index];
        (_combo, _text) = (KeyCombo.Parse(shortcut.Keys) ?? new(""), shortcut.Text ?? "");
        Page = SettingsPage.Shortcut;
        RefreshShortcuts();
    }

    public string ShortcutsNote => $"These belong to the profile “{Settings.Layout.Name}”, both ways up. To see them on the main screen, add Shortcuts to its layout. Holding one there opens it here.";

    [RelayCommand]
    private void OpenShortcut(ShortcutRow row) => OpenShortcut(row.Index);

    [RelayCommand]
    private void AddShortcut() => AskName("New shortcut", "Next", "", name =>
    {
        Settings.Shortcuts = [.. Settings.Shortcuts, new Shortcut(name.Trim())];
        OpenShortcut(Settings.Shortcuts.Count - 1);
    });

    /// <summary>Those of a set that aren't there yet.</summary>
    [RelayCommand]
    private void AddShortcuts(string set) =>
        Settings.Shortcuts = [.. Settings.Shortcuts, .. Shortcut.Sets.First(s => s.Name == set).Shortcuts.Where(s => Settings.Shortcuts.All(t => t.Keys != s.Keys))];

    /// <summary>After dragging one to another place in the list.</summary>
    public void MoveShortcut(int from, int to)
    {
        var all = Settings.Shortcuts.ToList();
        all.RemoveAt(from);
        all.Insert(to, Settings.Shortcuts[from]);
        Settings.Shortcuts = all;
    }

    // ---- The one that's open ----

    private Shortcut Edited
    {
        get => _shortcut < Settings.Shortcuts.Count ? Settings.Shortcuts[_shortcut] : new("");
        set => Settings.Shortcuts = [.. Settings.Shortcuts.Select((s, i) => i == _shortcut ? value : s)];
    }

    public string ShortcutName => Edited.Name;
    public string ShortcutDetail => Edited.Detail;
    public Geometry? ShortcutShape => MaterialIcons.Find(Edited.Icon)?.Shape;
    public string ShortcutText => _text.Length == 0 ? "Nothing yet" : _text;
    public bool ShortcutPresses => ShortcutKind == 0;

    public int ShortcutKind
    {
        get => Edited.Text is null ? 0 : 1;
        set
        {
            if (value >= 0 && value != ShortcutKind)
                Edited = Edited with { Text = value == 1 ? _text : null };
        }
    }

    public bool WithCtrl { get => _combo.Ctrl; set => Combine(_combo with { Ctrl = value }); }
    public bool WithAlt { get => _combo.Alt; set => Combine(_combo with { Alt = value }); }
    public bool WithShift { get => _combo.Shift; set => Combine(_combo with { Shift = value }); }
    public bool WithWin { get => _combo.Win; set => Combine(_combo with { Win = value }); }

    public KeyOption? ShortcutKey
    {
        get => KeyOptions.FirstOrDefault(k => k.Key == _combo.Key);
        set
        {
            if (value is not null)
                Combine(_combo with { Key = value.Key });
        }
    }

    private void Combine(KeyCombo combo)
    {
        if (combo == _combo)
            return;
        _combo = combo;
        if (combo.Key.Length > 0)
            Edited = Edited with { Keys = combo.Write() };
    }

    [RelayCommand]
    private void RenameShortcut() => AskName("Rename shortcut", "Save", Edited.Name, name => Edited = Edited with { Name = name.Trim() });

    [RelayCommand]
    private void EditShortcutText() => Ask(new("What to type", "Each new line presses Enter.", "Save", Shortcut.LongestText, _ => true, text =>
    {
        _text = text;
        Edited = Edited with { Text = text };
    }, IsLong: true), _text);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteShortcutText))]
    private partial bool IsDeletingShortcut { get; set; }

    public string DeleteShortcutText => IsDeletingShortcut ? "Tap again to delete" : "Delete";

    [RelayCommand]
    private void DeleteShortcut()
    {
        if (!IsDeletingShortcut)
        {
            IsDeletingShortcut = true;
            return;
        }
        var index = _shortcut;
        Page = SettingsPage.Shortcuts;
        Settings.Shortcuts = [.. Settings.Shortcuts.Where((_, i) => i != index)];
    }

    // ---- Icons ----

    [ObservableProperty]
    public partial string IconSearch { get; private set; } = "";

    public string IconsNote => _foundIcons.Count == 0 ? $"No icon found for “{IconSearch}”." : IconSearch.Length == 0 ? "The most used come first." : $"{_foundIcons.Count} for “{IconSearch}”";
    public bool HasMoreIcons => Icons.Count < _foundIcons.Count;

    private void FindIcons(string words)
    {
        IconSearch = words.Trim();
        _foundIcons = [.. MaterialIcons.Search(IconSearch)];
        Icons.Clear();
        ShowMoreIcons();
    }

    [RelayCommand]
    private void ShowMoreIcons()
    {
        foreach (var icon in _foundIcons.Skip(Icons.Count).Take(IconsAtOnce).ToList())
            Icons.Add(icon);
        OnPropertyChanged(nameof(HasMoreIcons));
        OnPropertyChanged(nameof(IconsNote));
    }

    [RelayCommand]
    private void ChooseIcon()
    {
        FindIcons("");
        Page = SettingsPage.ShortcutIcon;
    }

    [RelayCommand]
    private void SearchIcons() => Ask(new("Search icons", "In English, such as “mail” or “arrow up”.", "Search", ClientSettings.LongestName, _ => true, FindIcons), IconSearch);

    [RelayCommand]
    private void ClearIconSearch() => FindIcons("");

    /// <summary>Null for none.</summary>
    [RelayCommand]
    private void UseIcon(MaterialIcon? icon)
    {
        Edited = Edited with { Icon = icon?.Name };
        Page = SettingsPage.Shortcut;
    }
}
