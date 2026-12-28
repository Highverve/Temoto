using Avalonia;

namespace Temoto.Client.Deck;

public enum Part { Card, Handle, Typed, ClearButton, Key, Pad, LeftButton, MiddleButton, RightButton, ScrollBar, SettingsButton, Status, SwapButton, ViewButton, ZoomBar }

/// <summary>Where one thing goes, upright, before the deck is turned. <paramref name="Id"/> is the same thing in every layout, so it can glide between them.</summary>
public readonly record struct Placement(string Id, Part Part, Rect Bounds, DeckGroup? Group = null, KeyDef? Key = null);

/// <summary>What to lay out, apart from the space there is.</summary>
public sealed record DeckOptions(string? Arrangement, double KeyboardShare, IReadOnlyList<IReadOnlyList<KeyDef>> Rows, bool Handles, bool Typed, bool View = false);

/// <summary>Works out where everything goes: each group a card, in the arrangement's lines.</summary>
public static class DeckLayout
{
    private const double Edge = 4, CardGap = 6, CardPadding = 4, KeyGap = 5, MouseGap = 6;
    private const double StripHeight = 44, CornerWidth = 64, ViewWidth = 48, ZoomHeight = 36;
    private const double HandleHeight = 18, TypedHeight = 42, ClearWidth = 42;
    /// <summary>From the typed bar's middle to the keyboard's, where the caret is.</summary>
    public const double CaretOffset = (ClearWidth + KeyGap) / 2;
    private const double TallestPortraitRow = 58, WheelThickness = 54, ButtonColumnWidth = 84;

    public static List<Placement> Compute(Size size, Thickness insets, DeckOptions options)
    {
        var all = new Rect(size).Deflate(insets).Deflate(Edge);
        var places = new List<Placement>();
        if (all.Width < 100 || all.Height < 100)
            return places;

        var strip = new Rect(all.X, all.Bottom - StripHeight, all.Width, StripHeight);
        places.Add(new("settings", Part.SettingsButton, strip.WithWidth(CornerWidth)));
        places.Add(new("status", Part.Status, strip.Deflate(new Thickness(CornerWidth + 4, 0, CornerWidth + ViewWidth + 4, 0))));
        places.Add(new("view", Part.ViewButton, new Rect(strip.Right - CornerWidth - ViewWidth, strip.Y, ViewWidth, strip.Height)));
        places.Add(new("swap", Part.SwapButton, new Rect(strip.Right - CornerWidth, strip.Y, CornerWidth, strip.Height)));

        var area = all.WithHeight(all.Height - StripHeight - Edge);
        var isPortrait = size.Height >= size.Width;
        var lines = Arrangement.Read(options.Arrangement, isPortrait);
        var from = isPortrait ? area.Y : area.X;
        foreach (var (line, thickness) in lines.Zip(isPortrait ? Heights(lines, area, options) : Widths(lines, area, options)))
        {
            PlaceLine(places, line, isPortrait ? new Rect(area.X, from, area.Width, thickness) : new Rect(from, area.Y, thickness, area.Height), isPortrait, options);
            from += thickness + CardGap;
        }
        return places;
    }

    private static bool IsBig(DeckGroup group) => group is DeckGroup.Keyboard or DeckGroup.Pad;

    /// <summary>What a card needs around its contents, from top to bottom.</summary>
    private static double Extra(DeckOptions options) => 2 * CardPadding + (options.Handles ? HandleHeight : 0);

    private static double SmallWidth(DeckGroup group) => group == DeckGroup.Wheel ? WheelThickness + 2 * CardPadding : ButtonColumnWidth;

    private static double SmallHeight(DeckGroup group, Rect area, DeckOptions options) =>
        Extra(options) + (group == DeckGroup.Wheel ? WheelThickness : Math.Clamp(area.Height * 0.1, 46, 72));

    // Portrait's rows. Only buttons or the wheel: as low as they can be. The keyboard's keys don't get too tall, and the pad has the rest.
    private static IEnumerable<double> Heights(List<List<DeckGroup>> rows, Rect area, DeckOptions options)
    {
        double Small(List<DeckGroup> row) => row.Max(g => SmallHeight(g, area, options));
        var room = area.Height - (rows.Count - 1) * CardGap - rows.Where(r => !r.Any(IsBig)).Sum(Small);
        var tallest = options.Rows.Count * TallestPortraitRow * options.KeyboardShare * 2 + Extra(options) + (options.Typed ? TypedHeight : 0);
        var keyboard = Math.Min(room * Math.Max(options.KeyboardShare, area.Height < 500 ? 0.6 : 0), tallest);
        return rows.Select(r => r.Contains(DeckGroup.Keyboard) ? keyboard : r.Contains(DeckGroup.Pad) ? room - keyboard : Small(r));
    }

    // Landscape's columns. The wheel's comes out of the pad's share, as if still part of it.
    private static IEnumerable<double> Widths(List<List<DeckGroup>> columns, Rect area, DeckOptions options)
    {
        static double Small(List<DeckGroup> column) => column.Max(SmallWidth);
        var room = area.Width - (columns.Count - 1) * CardGap - columns.Where(c => !c.Any(IsBig)).Sum(Small);
        var wheel = columns.Any(c => c is [DeckGroup.Wheel]) ? SmallWidth(DeckGroup.Wheel) : 0;
        var keyboard = (room + wheel) * options.KeyboardShare;
        return columns.Select(c => c.Contains(DeckGroup.Keyboard) ? keyboard : c.Contains(DeckGroup.Pad) ? room - keyboard : Small(c));
    }

    /// <summary>Shares a line out: beside the keyboard or pad the others are as small as they can be, and among themselves the buttons get more.</summary>
    private static void PlaceLine(List<Placement> places, List<DeckGroup> line, Rect area, bool isRow, DeckOptions options)
    {
        var room = (isRow ? area.Width : area.Height) - (line.Count - 1) * CardGap;
        double Small(DeckGroup g) => isRow ? SmallWidth(g) : SmallHeight(g, area, options);
        var hasBig = line.Any(IsBig);
        var small = line.Where(g => !IsBig(g)).Sum(Small);
        var from = isRow ? area.X : area.Y;
        foreach (var group in line)
        {
            var length = line.Count == 1 ? room : !hasBig ? room * (group == DeckGroup.Buttons ? 0.6 : 0.4) : IsBig(group) ? room - small : Small(group);
            Place(places, group, isRow ? new Rect(from, area.Y, length, area.Height) : new Rect(area.X, from, area.Width, length), options);
            from += length + CardGap;
        }
    }

    private static void Place(List<Placement> places, DeckGroup group, Rect card, DeckOptions options)
    {
        places.Add(new($"card.{group}", Part.Card, card, group));
        var inside = card.Deflate(CardPadding);
        if (options.Handles)
        {
            places.Add(new($"handle.{group}", Part.Handle, inside.WithHeight(HandleHeight - 2), group));
            inside = new Rect(inside.X, inside.Y + HandleHeight, inside.Width, inside.Height - HandleHeight);
        }
        switch (group)
        {
            case DeckGroup.Keyboard:
                if (options.Typed)
                {
                    var bar = inside.WithHeight(TypedHeight - 4).Deflate(new Thickness(KeyGap / 2, 0));
                    places.Add(new("typed", Part.Typed, bar.WithWidth(bar.Width - ClearWidth - KeyGap), group));
                    places.Add(new("clear", Part.ClearButton, new Rect(bar.Right - ClearWidth, bar.Y, ClearWidth, bar.Height), group));
                    inside = new Rect(inside.X, inside.Y + TypedHeight, inside.Width, inside.Height - TypedHeight);
                }
                PlaceKeys(places, inside, options.Rows);
                break;
            case DeckGroup.Pad:
                if (options.View)
                {
                    places.Add(new("zoom", Part.ZoomBar, inside.WithHeight(ZoomHeight), group));
                    inside = new Rect(inside.X, inside.Y + ZoomHeight + MouseGap, inside.Width, inside.Height - ZoomHeight - MouseGap);
                }
                places.Add(new("pad", Part.Pad, inside, group));
                break;
            case DeckGroup.Wheel:
                places.Add(new("scroll", Part.ScrollBar, inside, group));
                break;
            case DeckGroup.Buttons:
                PlaceButtons(places, inside);
                break;
        }
    }

    private static void PlaceKeys(List<Placement> places, Rect area, IReadOnlyList<IReadOnlyList<KeyDef>> rows)
    {
        var unit = area.Width / 10;
        var height = area.Height / rows.Count;
        for (var r = 0; r < rows.Count; r++)
        {
            var x = area.X + (10 - rows[r].Sum(k => k.Width)) / 2 * unit;
            for (var k = 0; k < rows[r].Count; k++)
            {
                var key = rows[r][k];
                var cell = new Rect(x, area.Y + r * height, key.Width * unit, height);
                // Rows count from the bottom, so the number row coming in doesn't rename the rest.
                places.Add(new($"key{rows.Count - r}.{k}", Part.Key, cell.Deflate(KeyGap / 2), DeckGroup.Keyboard, key));
                x += cell.Width;
            }
        }
    }

    // Left to right, or in a tall card top to bottom.
    private static void PlaceButtons(List<Placement> places, Rect area)
    {
        var isTall = area.Height > area.Width;
        var length = (isTall ? area.Height : area.Width) - 2 * MouseGap;
        var middle = length * 0.24;
        var side = (length - middle) / 2;
        Rect Along(double from, double size) => isTall
            ? new Rect(area.X, area.Y + from, area.Width, size)
            : new Rect(area.X + from, area.Y, size, area.Height);
        places.Add(new("left", Part.LeftButton, Along(0, side), DeckGroup.Buttons));
        places.Add(new("middle", Part.MiddleButton, Along(side + MouseGap, middle), DeckGroup.Buttons));
        places.Add(new("right", Part.RightButton, Along(side + middle + 2 * MouseGap, side), DeckGroup.Buttons));
    }
}
