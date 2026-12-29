using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Temoto.Client.Deck;
using Temoto.Client.Settings;

namespace Temoto.Client;

/// <summary>A layout in the list. <paramref name="IsOpen"/> shows what can be done with it.</summary>
public sealed record ProfileRow(int Index, string Name, bool IsCurrent, bool IsOpen, bool CanDelete, bool IsDeleting)
{
    public string DeleteText => IsDeleting ? "Tap again" : "Delete";
}

// The pages for the layouts: which there are, and what the one in use is like each way up.
public sealed partial class MainViewModel
{
    private int? _opened;
    private bool _isDeleting;

    public ObservableCollection<ProfileRow> Profiles { get; } = [];

    private void InitializeProfiles()
    {
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClientSettings.Profiles))
                RefreshProfiles();
            if (e.PropertyName is nameof(ClientSettings.Portrait) or nameof(ClientSettings.Landscape) or nameof(ClientSettings.Profiles))
                RefreshSide();
        };
        RefreshProfiles();
    }

    private void RefreshProfiles()
    {
        var rows = Settings.Profiles.Select((p, i) => new ProfileRow(i, p.Name, i == Settings.ActiveProfile, i == _opened, Settings.Profiles.Count > 1, i == _opened && _isDeleting)).ToList();
        // Row by row, or a tap in progress would lose its button.
        for (var i = 0; i < rows.Count; i++)
        {
            if (i >= Profiles.Count)
                Profiles.Add(rows[i]);
            else if (Profiles[i] != rows[i])
                Profiles[i] = rows[i];
        }
        while (Profiles.Count > rows.Count)
            Profiles.RemoveAt(Profiles.Count - 1);
    }

    private void Open(int? index, bool isDeleting = false)
    {
        (_opened, _isDeleting) = (index, isDeleting);
        RefreshProfiles();
    }

    public void ShowProfiles()
    {
        Page = SettingsPage.Profiles;
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void UseProfile(ProfileRow row)
    {
        Settings.UseProfile(row.Index);
        Open(null);
    }

    [RelayCommand]
    private void OpenProfile(ProfileRow row) => Open(row.IsOpen ? null : row.Index);

    /// <summary>A copy of the one in use, named and then filled as wanted.</summary>
    [RelayCommand]
    private void AddProfile() => AskName("New profile", "Next", Settings.CopyName(Settings.ActiveProfile), name =>
    {
        Settings.CopyProfile(Settings.ActiveProfile, name);
        Arrange();
    });

    [RelayCommand]
    private void CopyProfile(ProfileRow row) => AskName("Duplicate profile", "Save", Settings.CopyName(row.Index), name =>
    {
        Open(null);
        Settings.CopyProfile(row.Index, name);
    });

    [RelayCommand]
    private void RenameProfile(ProfileRow row) => AskName("Rename profile", "Save", row.Name, name =>
    {
        Open(null);
        Settings.RenameProfile(row.Index, name);
    });

    /// <summary>The deck is to show what can be added, removed and moved.</summary>
    public event Action? ArrangeRequested;

    [RelayCommand]
    private void Arrange()
    {
        CloseSettings();
        ArrangeRequested?.Invoke();
    }

    [RelayCommand]
    private void DeleteProfile(ProfileRow row)
    {
        if (!row.IsDeleting)
        {
            Open(row.Index, isDeleting: true);
            return;
        }
        Open(null);
        Settings.DeleteProfile(row.Index);
    }

    /// <summary>After dragging one to another place in the list.</summary>
    public void MoveProfile(int from, int to)
    {
        Open(null);
        Settings.MoveProfile(from, to);
    }

    // ---- One side of the layout in use ----

    public IReadOnlyList<string> Sides { get; } = ["Portrait", "Landscape"];

    /// <summary>How the phone is held, which is the side to begin with.</summary>
    public bool IsLandscape { get; set; }

    [ObservableProperty]
    public partial int EditedSide { get; set; }

    partial void OnEditedSideChanged(int value)
    {
        if (value < 0)
            EditedSide = 0; // a list letting go of its choice
        RefreshSide();
    }

    private LayoutSide Side
    {
        get => EditedSide == 1 ? Settings.Landscape : Settings.Portrait;
        set
        {
            if (EditedSide == 1)
                Settings.Landscape = value;
            else
                Settings.Portrait = value;
        }
    }

    public string LayoutNote => $"These belong to the profile “{Settings.Layout.Name}”, with portrait and landscape set separately.";
    public double SideKeyboardShare { get => Side.KeyboardShare; set => Side = Side with { KeyboardShare = value }; }
    public string SideKeyboardText => $"Keyboard size: {Side.KeyboardShare:0}%";
    public bool SideNumberRow { get => Side.NumberRow; set => Side = Side with { NumberRow = value }; }
    public bool SideShowTyped { get => Side.ShowTyped; set => Side = Side with { ShowTyped = value }; }
    public bool SideShowsKeyboard => Side.Shows(DeckGroup.Keyboard);
    public bool SideSplitKeyboard { get => Side.SplitKeyboard; set => Side = Side with { SplitKeyboard = value }; }
    public bool SideRadialKeyboard { get => Side.RadialKeyboard; set => Side = Side with { RadialKeyboard = value }; }
    public bool SideShowsShortcuts => Side.Shows(DeckGroup.Shortcuts);
    public IReadOnlyList<int> ShortcutLines { get; } = [1, 2, 3];
    public int SideShortcutLines { get => (Side.ShortcutLines ?? (EditedSide == 1 ? 1 : 2)) - 1; set { if (value >= 0 && value != SideShortcutLines) Side = Side with { ShortcutLines = value + 1 }; } }
    /// <summary>Portrait is too narrow for it.</summary>
    public bool SideCanSplit => SideShowsKeyboard && EditedSide == 1;
    /// <summary>Only then is there a share to set.</summary>
    public bool SideHasShare => SideShowsKeyboard && (Side.Shows(DeckGroup.Pad) || (SideCanSplit && Side.SplitKeyboard));

    private void RefreshSide()
    {
        foreach (var name in new[]
        {
            nameof(LayoutNote), nameof(SideKeyboardShare), nameof(SideKeyboardText), nameof(SideNumberRow), nameof(SideShowTyped), nameof(SideShowsKeyboard), nameof(SideSplitKeyboard), nameof(SideRadialKeyboard), nameof(SideCanSplit), nameof(SideHasShare),
            nameof(SideShowsShortcuts), nameof(SideShortcutLines),
        })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ResetLayout() => Side = new();
}
