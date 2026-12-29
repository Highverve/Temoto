using Avalonia;

namespace Temoto.Client.Deck;

public enum Part { Card, Handle, Typed, ClearButton, Key, Pad, LeftButton, MiddleButton, RightButton, ScrollBar, SettingsButton, Status, SwapButton, ViewButton, ZoomBar, ProfilesButton, Apps, RemoveButton, AddButton, DoneButton, Dial, Clips, ClipsButton, Shortcuts, VolumeBar, MuteButton, MicrophoneButton }

/// <summary>Where one thing goes, upright, before the deck is turned. <paramref name="Id"/> is the same thing in every layout, so it can glide between them.</summary>
public readonly record struct Placement(string Id, Part Part, Rect Bounds, DeckGroup? Group = null, KeyDef? Key = null, bool IsRound = false);

/// <summary>What to lay out, apart from the space there is. With <paramref name="InRows"/> a radial keyboard keeps its size but has the rows in it, as for the numbers.</summary>
public sealed record DeckOptions(string? Arrangement, double KeyboardShare, IReadOnlyList<IReadOnlyList<KeyDef>> Rows, bool Typed, bool View = false, Func<DeckGroup, bool>? Shows = null, bool Editing = false, bool Split = false,
    IReadOnlyList<RadialHalf>? Radial = null, bool Clips = false, bool InRows = false, int ShortcutLines = 1);

/// <summary>Works out where everything goes: each group a card, in the arrangement's lines.</summary>
public static class DeckLayout
{
    private const double Edge = 4, CardGap = 6, CardPadding = 4, KeyGap = 5, MouseGap = 6;
    private const double StripHeight = 44, EditHeight = 56, DoneWidth = 76, AddWidth = 64, RemoveSize = 34, CornerWidth = 64, ViewWidth = 48, StripButton = 44, ZoomHeight = 36;
    private const double HandleHeight = 18, TypedHeight = 42, ClearWidth = 42, TypedColumnWidth = 230, LeastPadWidth = 120, LeastTypedWidth = 160, LeastRadialWidth = 150, LeastRadialRow = 34, LeastCircles = 142;
    private const double TallestPortraitRow = 58, WheelThickness = 54, MuteLength = 46;

    public static List<Placement> Compute(Size size, Thickness insets, DeckOptions options)
    {
        var all = new Rect(size).Deflate(insets).Deflate(Edge);
        var places = new List<Placement>();
        if (all.Width < 100 || all.Height < 100)
            return places;

        var stripHeight = options.Editing ? EditHeight : StripHeight;
        var strip = new Rect(all.X, all.Bottom - stripHeight, all.Width, stripHeight);
        var isPortrait = size.Height >= size.Width;
        options = options with { Split = options.Split && !isPortrait };
        if (options.Editing)
            PlaceEditing(places, strip, options);
        else
            PlaceStrip(places, strip, Shows(options, DeckGroup.Keyboard) && !Shows(options, DeckGroup.Typed));

        var area = all.WithHeight(all.Height - stripHeight - Edge);
        var lines = Arrangement.Read(options.Arrangement, isPortrait, options.Split).ConvertAll(l => l.Where(g => Shows(options, g)).ToList());
        lines.RemoveAll(l => l.Count == 0);
        if (lines.Count == 0)
            return places;
        var others = lines.Sum(l => l.Count(g => !Arrangement.IsKeyboard(g) && g != DeckGroup.Typed));
        var hasKeyboard = lines.Any(l => l.Contains(DeckGroup.Keyboard));
        if (options.Radial is { } circles)
        {
            // Its circles need all the room, but for the typed text if they're still big enough. That goes by the least
            // height there is, while editing, so that nothing moves when that begins.
            var editing = options with { Editing = true };
            var left = all.Height - EditHeight - Edge - CardGap - SmallHeight(DeckGroup.Typed, area, editing) - Extra(editing) - (circles[0].Above.Count + 1) * LeastRadialRow;
            foreach (var half in new[] { DeckGroup.Keyboard, DeckGroup.KeyboardRight })
            {
                if (left < LeastCircles || lines.Find(l => l.Contains(half)) is not { Count: 2 } line || !line.Contains(DeckGroup.Typed))
                    Arrangement.SetApart(lines, half);
            }
        }
        var sizes = (isPortrait ? Heights(lines, area, options) : Widths(lines, area, options)).ToList();
        // What nothing needs is above or to either side: near the bottom is nearest to the thumbs.
        var spare = Math.Max(0, (isPortrait ? area.Height : area.Width) - sizes.Sum() - (lines.Count - 1) * CardGap);
        // But a split keyboard's halves stay as far apart as they were put, and what's between them spreads out.
        var isSpread = options.Split && hasKeyboard;
        var gap = CardGap + (isSpread ? spare / (lines.Count - 1) : 0);
        var from = isPortrait ? area.Y + spare : isSpread ? area.X : area.X + spare / 2;
        foreach (var (line, thickness) in lines.Zip(sizes))
        {
            PlaceLine(places, line, isPortrait ? new Rect(area.X, from, area.Width, thickness) : new Rect(from, area.Y, thickness, area.Height), isPortrait, options);
            from += thickness + gap;
        }
        if (options.Editing)
        {
            // The last one stays, and a split keyboard goes as one.
            bool CanGo(DeckGroup group) => group == DeckGroup.Typed || others + (hasKeyboard ? 1 : 0) > 1;
            foreach (var card in places.Where(p => p.Part == Part.Card && CanGo(p.Group!.Value)).ToList())
                places.Add(new(card.Id.Replace("card", "remove"), Part.RemoveButton, new Rect(card.Bounds.Right - RemoveSize - 1, card.Bounds.Y + 1, RemoveSize, RemoveSize), card.Group));
        }
        return places;
    }

    /// <summary>Both halves come and go together, and the typed text with them unless it's turned off.</summary>
    private static bool Shows(DeckOptions options, DeckGroup group) => group switch
    {
        DeckGroup.KeyboardRight => Shows(options, DeckGroup.Keyboard),
        DeckGroup.Typed => options.Typed && Shows(options, DeckGroup.Keyboard),
        _ => options.Shows?.Invoke(group) != false,
    };

    /// <summary>What isn't in the layout, to add; or if it's all there, a word on what else can be done.</summary>
    private static void PlaceEditing(List<Placement> places, Rect strip, DeckOptions options)
    {
        places.Add(new("done", Part.DoneButton, new Rect(strip.Right - DoneWidth, strip.Y, DoneWidth, strip.Height)));
        var room = strip.WithWidth(strip.Width - DoneWidth - CardGap);
        var absent = Enum.GetValues<DeckGroup>().Where(g => !Shows(options, g) && g != DeckGroup.KeyboardRight
            && (g != DeckGroup.Typed || (options.Split && Shows(options, DeckGroup.Keyboard)))).ToList();
        if (absent.Count == 0)
            places.Add(new("status", Part.Status, room));
        var width = Math.Min(AddWidth, (room.Width + CardGap) / Math.Max(1, absent.Count) - CardGap);
        for (var i = 0; i < absent.Count; i++)
            places.Add(new($"add.{absent[i]}", Part.AddButton, new Rect(room.X + i * (width + CardGap), room.Y, width, room.Height), absent[i]));
    }

    private static void PlaceStrip(List<Placement> places, Rect strip, bool hasClipboard)
    {
        if (hasClipboard)
        {
            // Without the text bar, which has it otherwise. One more button, so each is a little narrower.
            const double corner = 56;
            places.Add(new("settings", Part.SettingsButton, strip.WithWidth(corner)));
            places.Add(new("profiles", Part.ProfilesButton, new Rect(strip.X + corner, strip.Y, StripButton, strip.Height)));
            places.Add(new("status", Part.Status, strip.Deflate(new Thickness(corner + StripButton + 4, 0, corner + 2 * StripButton + 4, 0))));
            places.Add(new("clipboard", Part.ClipsButton, new Rect(strip.Right - corner - 2 * StripButton, strip.Y, StripButton, strip.Height)));
            places.Add(new("view", Part.ViewButton, new Rect(strip.Right - corner - StripButton, strip.Y, StripButton, strip.Height)));
            places.Add(new("swap", Part.SwapButton, new Rect(strip.Right - corner, strip.Y, corner, strip.Height)));
            return;
        }
        places.Add(new("settings", Part.SettingsButton, strip.WithWidth(CornerWidth)));
        places.Add(new("status", Part.Status, strip.Deflate(new Thickness(CornerWidth + ViewWidth + 4, 0, CornerWidth + ViewWidth + 4, 0))));
        places.Add(new("profiles", Part.ProfilesButton, new Rect(strip.X + CornerWidth, strip.Y, ViewWidth, strip.Height)));
        places.Add(new("view", Part.ViewButton, new Rect(strip.Right - CornerWidth - ViewWidth, strip.Y, ViewWidth, strip.Height)));
        places.Add(new("swap", Part.SwapButton, new Rect(strip.Right - CornerWidth, strip.Y, CornerWidth, strip.Height)));
    }

    private static bool IsBig(DeckGroup group) => Arrangement.IsKeyboard(group) || group == DeckGroup.Pad;

    /// <summary>What a card needs around its contents, from top to bottom.</summary>
    private static double Extra(DeckOptions options) => 2 * CardPadding + (options.Editing ? HandleHeight : 0);

    private static double SmallWidth(DeckGroup group, DeckOptions options) => group == DeckGroup.Typed ? TypedColumnWidth
        : WheelThickness * (group == DeckGroup.Shortcuts ? options.ShortcutLines : 1) + 2 * CardPadding;

    private static double SmallHeight(DeckGroup group, Rect area, DeckOptions options) =>
        Extra(options) + (group is DeckGroup.Wheel or DeckGroup.Apps or DeckGroup.Volume ? WheelThickness : group == DeckGroup.Shortcuts ? WheelThickness * options.ShortcutLines : group == DeckGroup.Typed ? TypedHeight - 4 : Math.Clamp(area.Height * 0.1, 46, 72));

    // Portrait's rows. Only buttons or the wheel: as low as they can be. The keyboard's keys don't get too tall, and the pad has the rest.
    private static IEnumerable<double> Heights(List<List<DeckGroup>> rows, Rect area, DeckOptions options)
    {
        double Small(List<DeckGroup> row) => row.Max(g => SmallHeight(g, area, options));
        var room = area.Height - (rows.Count - 1) * CardGap - rows.Where(r => !r.Any(IsBig)).Sum(Small);
        var tallest = options.Rows.Count * TallestPortraitRow * options.KeyboardShare * 2 + Extra(options) + (options.Typed ? TypedHeight : 0);
        var keyboard = !rows.Any(r => r.Contains(DeckGroup.Keyboard)) ? 0
            : rows.Any(r => r.Contains(DeckGroup.Pad)) ? Math.Min(room * Math.Max(options.KeyboardShare, area.Height < 500 ? 0.6 : 0), tallest)
            : Math.Min(room, tallest * 1.25);
        if (keyboard > 0 && options.Radial is { } radial)
        {
            // Circles as wide as there's room for need more height than rows do, but the pad keeps a good third.
            var whole = area.Width / 2 + (radial[0].Above.Count + 1) * 38 + Extra(options) + (options.Typed ? TypedHeight : 0);
            keyboard = Math.Max(keyboard, Math.Min(room * 0.65, whole * Math.Min(1, options.KeyboardShare * 2)));
        }
        return rows.Select(r => r.Contains(DeckGroup.Keyboard) ? keyboard : r.Contains(DeckGroup.Pad) ? room - keyboard : Small(r));
    }

    // Landscape's columns. The wheel's comes out of the pad's share, as if still part of it.
    private static IEnumerable<double> Widths(List<List<DeckGroup>> columns, Rect area, DeckOptions options)
    {
        double Small(List<DeckGroup> column) => column.Max(g => SmallWidth(g, options));
        if (options.Split && columns.Any(c => c.Contains(DeckGroup.KeyboardRight)))
        {
            // The halves are alike. The pad has the rest, or without one the typed text, unless it's over a half.
            var wide = columns.Find(c => c.Contains(DeckGroup.Pad)) ?? columns.Find(c => c.Contains(DeckGroup.Typed) && !c.Any(IsBig));
            var free = area.Width - (columns.Count - 1) * CardGap - columns.Where(c => c != wide && !c.Any(IsBig)).Sum(Small);
            var wanted = Math.Max((area.Width - 2 * CardGap) * options.KeyboardShare, options.Radial is null ? 0 : 2 * LeastRadialWidth);
            var least = wide is null ? 0 : !wide.Contains(DeckGroup.Typed) ? LeastPadWidth : wide.Contains(DeckGroup.Pad) ? LeastTypedWidth : TypedColumnWidth;
            var half = Math.Min(wanted, free - least) / 2;
            return columns.Select(c => c == wide ? free - 2 * half : c.Any(IsBig) ? half : Small(c));
        }
        var room = area.Width - (columns.Count - 1) * CardGap - columns.Where(c => !c.Any(IsBig)).Sum(Small);
        var wheel = columns.Any(c => c is [DeckGroup.Wheel]) ? SmallWidth(DeckGroup.Wheel, options) : 0;
        var keyboard = !columns.Any(c => c.Contains(DeckGroup.Keyboard)) ? 0
            : columns.Any(c => c.Contains(DeckGroup.Pad)) ? (room + wheel) * options.KeyboardShare : room;
        return columns.Select(c => c.Contains(DeckGroup.Keyboard) ? keyboard : c.Contains(DeckGroup.Pad) ? room - keyboard : Small(c));
    }

    /// <summary>Shares a line out: beside the keyboard or pad the others are as small as they can be, and among themselves the buttons get more.</summary>
    private static void PlaceLine(List<Placement> places, List<DeckGroup> line, Rect area, bool isRow, DeckOptions options)
    {
        var room = (isRow ? area.Width : area.Height) - (line.Count - 1) * CardGap;
        double Small(DeckGroup g) => isRow ? SmallWidth(g, options) : SmallHeight(g, area, options);
        var hasBig = line.Any(IsBig);
        static double Share(DeckGroup g) => g switch { DeckGroup.Typed => 0, DeckGroup.Wheel => 2, DeckGroup.Shortcuts => 4, _ => 3 };
        var shares = line.Sum(Share);
        // The typed text is never taller than its line.
        var shared = room - (line.Contains(DeckGroup.Typed) ? Small(DeckGroup.Typed) : 0);
        // Each has its borders and handle first, and they share the rest.
        var around = isRow ? 2 * CardPadding : Extra(options);
        shared -= line.Count(g => g != DeckGroup.Typed) * around;
        var small = line.Where(g => !IsBig(g)).Sum(Small);
        var from = isRow ? area.X : area.Y;
        foreach (var group in line)
        {
            var length = group == DeckGroup.Typed ? Small(group) : line.Count == 1 ? room : !hasBig ? around + shared * Share(group) / shares : IsBig(group) ? room - small : Small(group);
            Place(places, group, isRow ? new Rect(from, area.Y, length, area.Height) : new Rect(area.X, from, area.Width, length), options);
            from += length + CardGap;
        }
    }

    /// <summary>A card and its handle. Returns the space inside.</summary>
    private static Rect PlaceCard(List<Placement> places, DeckGroup group, Rect card, DeckOptions options)
    {
        var name = group == DeckGroup.KeyboardRight ? "Keyboard.2" : $"{group}";
        places.Add(new($"card.{name}", Part.Card, card, group));
        var inside = card.Deflate(CardPadding);
        if (!options.Editing)
            return inside;
        places.Add(new($"handle.{name}", Part.Handle, inside.WithHeight(HandleHeight - 2), group));
        return new Rect(inside.X, inside.Y + HandleHeight, inside.Width, inside.Height - HandleHeight);
    }

    private static void PlaceTyped(List<Placement> places, Rect bar, DeckGroup group = DeckGroup.Keyboard)
    {
        places.Add(new("clipboard", Part.ClipsButton, bar.WithWidth(ClearWidth), group));
        places.Add(new("typed", Part.Typed, bar.Deflate(new Thickness(ClearWidth + KeyGap, 0)), group));
        places.Add(new("clear", Part.ClearButton, new Rect(bar.Right - ClearWidth, bar.Y, ClearWidth, bar.Height), group));
    }

    private static void Place(List<Placement> places, DeckGroup group, Rect card, DeckOptions options)
    {
        var inside = PlaceCard(places, group, card, options);
        switch (group)
        {
            case DeckGroup.Typed:
                PlaceTyped(places, inside.Deflate(new Thickness(KeyGap / 2, 0)), group);
                break;
            case DeckGroup.Keyboard or DeckGroup.KeyboardRight when options.Split:
                // The clipboard takes the left half only: Enter and Backspace stay at hand.
                var isRight = group == DeckGroup.KeyboardRight;
                var split = options.Rows.Select(KeyboardLayers.Split).ToList();
                if (options.Clips && !isRight)
                    places.Add(new("clips", Part.Clips, inside, group));
                else if (options is { InRows: false, Radial: { } round })
                    PlaceRadial(places, inside, round[isRight ? 1 : 0], isRight ? 1 : 0, group);
                else if (isRight)
                    PlaceKeys(places, inside, [.. split.Select(h => h.Right)], [.. split.Select(h => h.Left.Count)], group);
                else
                    PlaceKeys(places, inside, [.. split.Select(h => h.Left)]);
                break;
            case DeckGroup.Keyboard:
                if (options.Typed)
                {
                    PlaceTyped(places, inside.WithHeight(TypedHeight - 4).Deflate(new Thickness(KeyGap / 2, 0)));
                    inside = new Rect(inside.X, inside.Y + TypedHeight, inside.Width, inside.Height - TypedHeight);
                }
                if (options.Clips)
                {
                    places.Add(new("clips", Part.Clips, inside, group));
                }
                else if (options is { InRows: false, Radial: { } halves })
                {
                    PlaceRadial(places, inside.WithWidth(inside.Width / 2), halves[0], 0);
                    PlaceRadial(places, new Rect(inside.Center.X, inside.Y, inside.Width / 2, inside.Height), halves[1], 1);
                }
                else
                {
                    PlaceKeys(places, inside, options.Rows);
                }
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
            case DeckGroup.Apps:
                places.Add(new("apps", Part.Apps, inside, group));
                break;
            case DeckGroup.Shortcuts:
                places.Add(new("shortcuts", Part.Shortcuts, inside, group));
                break;
            case DeckGroup.Volume:
                PlaceVolume(places, inside);
                break;
            case DeckGroup.Buttons:
                PlaceButtons(places, inside);
                break;
        }
    }

    private static void PlaceKeys(List<Placement> places, Rect area, IReadOnlyList<IReadOnlyList<KeyDef>> rows, IReadOnlyList<int>? before = null, DeckGroup group = DeckGroup.Keyboard)
    {
        // The right half of a split one goes on counting from the left half's keys, so each glides to its place there.
        var units = rows.Max(r => r.Sum(k => k.Width));
        var unit = area.Width / units;
        var height = area.Height / rows.Count;
        for (var r = 0; r < rows.Count; r++)
        {
            var x = area.X + (units - rows[r].Sum(k => k.Width)) / 2 * unit;
            for (var k = 0; k < rows[r].Count; k++)
            {
                var key = rows[r][k];
                var cell = new Rect(x, area.Y + r * height, key.Width * unit, height);
                // Rows count from the bottom, so the number row coming in doesn't rename the rest.
                var id = before is null ? $"{k}" : key.Kind == KeyKind.Space ? "space" : $"{before[r] + k - (rows[r][0].Kind == KeyKind.Space ? 1 : 0)}";
                places.Add(new($"key{rows.Count - r}.{id}", Part.Key, cell.Deflate(KeyGap / 2), group, key));
                x += cell.Width;
            }
        }
    }

    /// <summary>One thumb's half: the circles as big as they fit, with the rows sharing what's above and below them.</summary>
    private static void PlaceRadial(List<Placement> places, Rect area, RadialHalf keys, int half, DeckGroup group = DeckGroup.Keyboard)
    {
        const double tallestRow = 58, leastHub = 0.22;
        var rows = keys.Above.Count + 1;
        var size = Math.Min(area.Width, area.Height - rows * LeastRadialRow);
        var row = Math.Min(tallestRow, (area.Height - size) / rows);
        for (var i = 0; i < keys.Above.Count; i++)
            PlaceRow($"above{half}{i}", keys.Above[i], area.Y + i * row);
        PlaceRow($"below{half}", keys.Below, area.Bottom - row);

        var center = new Point(area.Center.X, (area.Y + keys.Above.Count * row + area.Bottom - row) / 2);
        var radius = size / 2 - 1;
        // As big as neither circle's keys touch each other, and Space has room.
        double inner = Math.Sin(Math.PI / keys.Inner.Count), outer = Math.Sin(Math.PI / keys.Outer.Count);
        var key = Math.Min(radius * (1 - leastHub) / 2, Math.Min(2 * radius * outer / (1 + outer), 2 * radius * inner / (1 + 3 * inner)));
        places.Add(new($"dial{half}", Part.Dial, Around(center, 2 * radius), group));
        PlaceCircle($"outer{half}", keys.Outer, radius - key / 2);
        PlaceCircle($"inner{half}", keys.Inner, radius - key * 1.5);
        places.Add(new($"space{half}", Part.Key, Around(center, 2 * (radius - 2 * key) - 3), group, new(KeyKind.Space, ""), IsRound: true));

        void PlaceCircle(string name, IReadOnlyList<KeyDef> circle, double distance)
        {
            for (var k = 0; k < circle.Count; k++)
            {
                var angle = (k - 0.5) * 2 * Math.PI / circle.Count;
                var at = center + new Vector(Math.Sin(angle), -Math.Cos(angle)) * distance;
                places.Add(new($"{name}.{k}", Part.Key, Around(at, key - 3), group, circle[k], IsRound: true));
            }
        }

        void PlaceRow(string name, IReadOnlyList<KeyDef> line, double y)
        {
            var width = area.Width / line.Count;
            for (var k = 0; k < line.Count; k++)
                places.Add(new($"{name}.{k}", Part.Key, new Rect(area.X + k * width, y, width, row).Deflate(KeyGap / 2), group, line[k]));
        }

        static Rect Around(Point at, double size) => new(at.X - size / 2, at.Y - size / 2, size, size);
    }

    // The quiet end is by the button to mute it: the left, or if it's upright the bottom. The microphone's is apart from that.
    private static void PlaceVolume(List<Placement> places, Rect area)
    {
        var isTall = area.Height > area.Width;
        var button = Math.Min(MuteLength, ((isTall ? area.Height : area.Width) - 2 * MouseGap) / 4);
        var (mute, bar, microphone) = isTall
            ? (new Rect(area.X, area.Bottom - 2 * button - MouseGap, area.Width, button), area.WithHeight(area.Height - 2 * (button + MouseGap)), new Rect(area.X, area.Bottom - button, area.Width, button))
            : (area.WithWidth(button), area.Deflate(new Thickness(button + MouseGap, 0)), new Rect(area.Right - button, area.Y, button, area.Height));
        places.Add(new("mute", Part.MuteButton, mute, DeckGroup.Volume));
        places.Add(new("volume", Part.VolumeBar, bar, DeckGroup.Volume));
        places.Add(new("microphone", Part.MicrophoneButton, microphone, DeckGroup.Volume));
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
