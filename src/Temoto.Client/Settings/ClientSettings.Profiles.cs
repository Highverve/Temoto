using System.Text.Json.Serialization;

namespace Temoto.Client.Settings;

// The layouts to switch between. There's always at least one, and always one in use, which every change to the layout goes into.
public sealed partial class ClientSettings
{
    public const int LongestName = 20;
    private const string FirstName = "Default";

    /// <summary>Set only by loading; everything else goes by the methods here, which tell of it.</summary>
    public IReadOnlyList<LayoutProfile> Profiles { get; set; } = [new(FirstName)];
    public int ActiveProfile { get; set; }

    [JsonIgnore]
    public LayoutProfile Layout
    {
        get => Profiles[ActiveProfile];
        set => Change([.. Profiles.Select((p, i) => i == ActiveProfile ? value : p)], ActiveProfile);
    }

    [JsonIgnore]
    public LayoutSide Portrait
    {
        get => Layout.Portrait;
        set => Layout = Layout with { Portrait = value };
    }

    [JsonIgnore]
    public LayoutSide Landscape
    {
        get => Layout.Landscape;
        set => Layout = Layout with { Landscape = value };
    }

    [JsonIgnore]
    public IReadOnlyList<Shortcut> Shortcuts
    {
        get => Layout.Shortcuts ?? Shortcut.Usual;
        set => Layout = Layout with { Shortcuts = value };
    }

    public void UseProfile(int index) => Change(Profiles, index);

    /// <summary>The one this many on from that in use, going round at the ends.</summary>
    public int ProfileBeside(int by) => ((ActiveProfile + by) % Profiles.Count + Profiles.Count) % Profiles.Count;

    /// <summary>What a copy would be called.</summary>
    public string CopyName(int index) => Unused(Profiles[index].Name, -1);

    /// <summary>Adds a copy after it, and uses that.</summary>
    public void CopyProfile(int index, string? name = null)
    {
        var profiles = Profiles.ToList();
        profiles.Insert(index + 1, profiles[index] with { Name = name is null ? CopyName(index) : Unused(name.Trim(), -1) });
        Change(profiles, index + 1);
    }

    public void RenameProfile(int index, string name)
    {
        name = name.Trim();
        if (name.Length > 0)
            Change([.. Profiles.Select((p, i) => i == index ? p with { Name = Unused(name, index) } : p)], ActiveProfile);
    }

    /// <summary>Not the last one; if it's in use, the next one is instead.</summary>
    public void DeleteProfile(int index)
    {
        if (Profiles.Count > 1)
            Change([.. Profiles.Where((_, i) => i != index)], Math.Min(index < ActiveProfile ? ActiveProfile - 1 : ActiveProfile, Profiles.Count - 2));
    }

    public void MoveProfile(int from, int to)
    {
        if (from == to)
            return;
        List<int> order = [.. Enumerable.Range(0, Profiles.Count)];
        order.RemoveAt(from);
        order.Insert(to, from);
        Change([.. order.Select(i => Profiles[i])], order.IndexOf(ActiveProfile));
    }

    // "Couch", "Couch 2", "Couch 3".
    private string Unused(string name, int except)
    {
        bool IsUsed(string n) => Profiles.Where((_, i) => i != except).Any(p => string.Equals(p.Name, n, StringComparison.CurrentCultureIgnoreCase));
        if (!IsUsed(name))
            return name;
        var end = name.LastIndexOf(' ');
        var stem = end > 0 && int.TryParse(name[(end + 1)..], out _) ? name[..end] : name;
        for (var n = 2; ; n++)
        {
            var suffix = $" {n}";
            var next = stem[..Math.Min(stem.Length, LongestName - suffix.Length)].TrimEnd() + suffix;
            if (!IsUsed(next))
                return next;
        }
    }

    private void Change(IReadOnlyList<LayoutProfile> profiles, int active)
    {
        var (before, wasActive, layout) = (Profiles, ActiveProfile, Layout);
        (Profiles, ActiveProfile) = (profiles, active);
        // All of it is in place before anyone hears of any.
        if (!before.SequenceEqual(profiles) || wasActive != active)
            OnPropertyChanged(nameof(Profiles));
        if (layout.Portrait != Layout.Portrait)
            OnPropertyChanged(nameof(Portrait));
        if (layout.Landscape != Layout.Landscape)
            OnPropertyChanged(nameof(Landscape));
        if (layout.Shortcuts != Layout.Shortcuts)
            OnPropertyChanged(nameof(Shortcuts));
    }

    // ---- As it was before there were profiles: read once, then gone from the file ----

    [JsonPropertyName("PortraitArrangement")] public string? OldPortraitArrangement { get; set; }
    [JsonPropertyName("LandscapeArrangement")] public string? OldLandscapeArrangement { get; set; }
    [JsonPropertyName("PortraitKeyboardShare")] public double? OldPortraitKeyboardShare { get; set; }
    [JsonPropertyName("LandscapeKeyboardShare")] public double? OldLandscapeKeyboardShare { get; set; }
    [JsonPropertyName("NumberRow")] public bool? OldNumberRow { get; set; }
    [JsonPropertyName("ShowTyped")] public bool? OldShowTyped { get; set; }
    /// <summary>From 0.1, one of each for both ways up.</summary>
    public bool? IsSwapped { get; set; }
    public double? KeyboardShare { get; set; }

    private void UpgradeLayout()
    {
        Profiles = Profiles is { Count: > 0 } ? Profiles : [new(FirstName)];
        ActiveProfile = Math.Clamp(ActiveProfile, 0, Profiles.Count - 1);
        LayoutSide From(LayoutSide side, bool isPortrait) => side with
        {
            Arrangement = (isPortrait ? OldPortraitArrangement : OldLandscapeArrangement)
                ?? (IsSwapped == true ? Deck.Arrangement.Swap(null, isPortrait) : side.Arrangement),
            KeyboardShare = (isPortrait ? OldPortraitKeyboardShare : OldLandscapeKeyboardShare) ?? KeyboardShare ?? side.KeyboardShare,
            NumberRow = OldNumberRow ?? side.NumberRow,
            ShowTyped = OldShowTyped ?? side.ShowTyped,
        };
        Layout = Layout with { Portrait = From(Portrait, true), Landscape = From(Landscape, false) };
        (OldPortraitArrangement, OldLandscapeArrangement, OldPortraitKeyboardShare, OldLandscapeKeyboardShare) = (null, null, null, null);
        (OldNumberRow, OldShowTyped, IsSwapped, KeyboardShare) = (null, null, null, null);
    }
}
