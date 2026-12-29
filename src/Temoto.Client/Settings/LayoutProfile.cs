using Temoto.Client.Deck;

namespace Temoto.Client.Settings;

/// <summary>What the deck is like one way up.</summary>
public sealed record LayoutSide
{
    /// <summary>Where the groups are (<see cref="Deck.Arrangement"/>); null for the usual.</summary>
    public string? Arrangement { get; init; }
    /// <summary>The same for when the keyboard is split; null until something is moved, and then it no longer follows the other.</summary>
    public string? SplitArrangement { get; init; }
    /// <summary>The groups left out, such as "Wheel,Buttons". They keep their place in the arrangement.</summary>
    public string? Hidden { get; init; }
    /// <summary>The keyboard's share of the space, in percent.</summary>
    public double KeyboardShare { get; init; } = 50;
    public bool NumberRow { get; init; }
    public bool ShowTyped { get; init; } = true;
    /// <summary>In landscape, the keyboard in two halves, to begin with at either end with everything else between.</summary>
    public bool SplitKeyboard { get; init; }
    /// <summary>The letters in two circles round each thumb, rather than in rows.</summary>
    public bool RadialKeyboard { get; init; }

    /// <summary>How many rows the shortcuts are in, or columns if they're upright; null for the usual.</summary>
    public int? ShortcutLines { get; init; }

    public bool Shows(DeckGroup group) => group switch
    {
        DeckGroup.KeyboardRight => Shows(DeckGroup.Keyboard),
        DeckGroup.Typed => ShowTyped && Shows(DeckGroup.Keyboard),
        _ => !Names.Contains(group.ToString()) && (!Deck.Arrangement.IsLater(group) || Arrangement?.Contains(group.ToString()) == true),
    };

    public LayoutSide Showing(DeckGroup group, bool isShown)
    {
        if (group == DeckGroup.Typed)
            return this with { ShowTyped = isShown };
        if (group == DeckGroup.KeyboardRight)
            group = DeckGroup.Keyboard;
        List<string> names = [.. Names.Where(n => n != group.ToString())];
        if (!isShown)
            names.Add(group.ToString());
        return this with { Hidden = names.Count == 0 ? null : string.Join(',', names) };
    }

    private string[] Names => Hidden?.Split(',') ?? [];
}

/// <summary>A layout to switch to, both ways up.</summary>
public sealed record LayoutProfile(string Name)
{
    public LayoutSide Portrait { get; init; } = new();
    public LayoutSide Landscape { get; init; } = new();
    /// <summary>For both ways up; null until something's changed, for the usual ones.</summary>
    public IReadOnlyList<Shortcut>? Shortcuts { get; init; }
}
