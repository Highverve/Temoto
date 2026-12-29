using Temoto.Client.Theme;
using System.Globalization;
using Avalonia;
using Temoto.Client.Deck;
using Temoto.Client.Input;
using Temoto.Client.Net;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Tests;

public sealed class InputTests
{
    private readonly List<string> _sent = [];
    private readonly ModifierKeys _keys;
    private readonly ClientSettings _settings = new() { Acceleration = 0 };
    private readonly Trackpad _pad;

    public InputTests()
    {
        _keys = new ModifierKeys(Send);
        _pad = new Trackpad(Send, _keys, _settings);
    }

    private void Send(Message message) => _sent.Add(message switch
    {
        Message.Key m => $"{m.Which}{(m.Down ? "+" : "-")}",
        Message.Button m => $"{m.Which}{(m.Down ? "+" : "-")}",
        Message.Text m => $"'{m.Value}'",
        Message.Wheel m => "wheel " + Math.Sign(m.Dy).ToString(CultureInfo.InvariantCulture),
        _ => message.GetType().Name,
    });

    private void Tap(PcKey key, long at) { _keys.Press(key); _keys.Release(key, at); }

    [Fact]
    public void One_tap_is_for_one_key()
    {
        Tap(PcKey.Ctrl, 0);
        _keys.Type("c");
        _keys.Type("d");
        Assert.Equal(["Ctrl+", "'c'", "Ctrl-", "'d'"], _sent);
    }

    [Fact]
    public void A_double_tap_locks_until_the_next()
    {
        Tap(PcKey.Alt, 0);
        Tap(PcKey.Alt, 200);
        _keys.Tap(PcKey.Tab);
        _keys.Tap(PcKey.Tab);
        Tap(PcKey.Alt, 5000);
        Assert.Equal(["Alt+", "Tab+", "Tab-", "Tab+", "Tab-", "Alt-"], _sent);
    }

    [Fact]
    public void Two_slow_taps_cancel()
    {
        Tap(PcKey.Shift, 0);
        Tap(PcKey.Shift, 1000);
        Assert.False(_keys.IsShifted);
    }

    [Fact]
    public void Caps_lock_changes_letters_but_not_keys()
    {
        Tap(PcKey.Shift, 0);
        Tap(PcKey.Shift, 100);
        _keys.Type("A");
        _keys.Begin();
        _keys.End();
        Assert.True(_keys.IsShifted);
        Assert.Equal(["'A'"], _sent);
    }

    [Fact]
    public void Held_while_typing_then_off()
    {
        _keys.Press(PcKey.Ctrl);
        _keys.Type("a");
        _keys.Type("c");
        _keys.Release(PcKey.Ctrl, 900);
        Assert.Equal(["Ctrl+", "'a'", "'c'", "Ctrl-"], _sent);
        Assert.False(_keys[PcKey.Ctrl].IsActive);
    }

    [Fact]
    public void Win_twice_opens_the_start_menu()
    {
        Tap(PcKey.Win, 0);
        Tap(PcKey.Win, 200);
        Assert.Equal(["Win+", "Win-"], _sent);
        Assert.False(_keys[PcKey.Win].IsActive);
    }

    [Fact]
    public void A_tap_clicks()
    {
        _pad.Down(1, new(50, 50), 0);
        _pad.Up(1, 80);
        _pad.Tick(400);
        Assert.Equal(["Left+", "Left-"], _sent);
    }

    [Fact]
    public void Two_taps_double_click()
    {
        _pad.Down(1, new(50, 50), 0);
        _pad.Up(1, 60);
        _pad.Down(1, new(50, 50), 150);
        _pad.Up(1, 210);
        _pad.Tick(600);
        Assert.Equal(["Left+", "Left-", "Left+", "Left-"], _sent);
    }

    [Fact]
    public void A_tap_then_a_drag_drags()
    {
        _pad.Down(1, new(50, 50), 0);
        _pad.Up(1, 60);
        _pad.Down(1, new(50, 50), 150);
        for (var i = 1; i <= 5; i++)
            _pad.Move(1, new(50 + i * 10, 50), 150 + i * 100);
        _pad.Up(1, 900);
        _pad.Tick(2000);
        Assert.Equal("Left+", _sent[0]);
        Assert.Equal("Left-", _sent[^1]);
        Assert.All(_sent[1..^1], s => Assert.Equal("Move", s));
    }

    [Fact]
    public void A_two_finger_tap_right_clicks()
    {
        _pad.Down(1, new(50, 50), 0);
        _pad.Down(2, new(90, 50), 20);
        _pad.Up(1, 80);
        _pad.Up(2, 90);
        Assert.Equal(["Right+", "Right-"], _sent);
    }

    [Fact]
    public void Two_fingers_scroll_and_the_last_to_lift_does_not_move_the_pointer()
    {
        _pad.Down(1, new(50, 50), 0);
        _pad.Down(2, new(90, 50), 10);
        for (var i = 1; i <= 10; i++)
        {
            _pad.Move(1, new(50, 50 + i * 8), 10 + i * 16);
            _pad.Move(2, new(90, 50 + i * 8), 12 + i * 16);
        }
        _pad.Up(1, 400);
        _pad.Move(2, new(200, 200), 420);
        _pad.Up(2, 500);
        Assert.NotEmpty(_sent);
        Assert.All(_sent, s => Assert.Equal("wheel 1", s)); // fingers down, page follows: scrolls up
    }

    private int ScrolledIn(double at, int from, int until)
    {
        var sum = 0;
        var stick = new ScrollStick(m => sum += ((Message.Wheel)m).Dy, _settings);
        stick.Hold(at, 0);
        for (var t = 0; t < from; t += 10)
            stick.Tick(t);
        sum = 0;
        for (var t = from; t < until; t += 10)
            stick.Tick(t);
        return sum;
    }

    [Fact]
    public void The_dot_scrolls_steadily_by_its_distance_from_the_middle()
    {
        var first = ScrolledIn(0.5, 1000, 2000);
        Assert.True(first < 0); // below the middle: down
        Assert.InRange(ScrolledIn(0.5, 5000, 6000), first - 20, first + 20);
        Assert.InRange(ScrolledIn(-1, 1000, 2000), -first * 1.9, -first * 2.3);
        Assert.Equal(0, ScrolledIn(0.03, 1000, 2000));
    }

    [Fact]
    public void The_dot_glides_out_and_back_and_stops_scrolling_at_once()
    {
        var stick = new ScrollStick(Send, _settings);
        stick.Hold(1, 0);
        stick.Tick(16);
        Assert.InRange(stick.Position, 0.1, 0.5);
        for (var t = 32; t < 800; t += 16)
            stick.Tick(t);
        Assert.Equal(1, stick.Position);
        _sent.Clear();
        stick.LetGo();
        stick.Tick(816);
        Assert.InRange(stick.Position, 0.5, 0.95);
        for (var t = 832; t < 1800; t += 16)
            stick.Tick(t);
        Assert.False(stick.IsActive);
        Assert.Empty(_sent);
    }

    [Fact]
    public void Movement_joins_up_but_never_across_a_click()
    {
        List<Message> batch = [];
        foreach (var m in new Message[] { new Message.Move(1, 2), new Message.Move(3, 4), new Message.Button(MouseButton.Left, true), new Message.Move(5, 5) })
            PcLink.Merge(batch, m);
        Assert.Equal([new Message.Move(4, 6), new Message.Button(MouseButton.Left, true), new Message.Move(5, 5)], batch);
    }

    /// <summary>Everything that dragging can get to, however many drags it takes.</summary>
    private static List<string> Arrangements(bool isPortrait, bool hasApps, bool isSplit, bool hasLater)
    {
        if (isSplit || hasLater)
        {
            // Far too many for all of them: a long wander through them instead, the same every time.
            var random = new Random(1);
            var first = hasApps ? Arrangement.With(null, DeckGroup.Apps, isPortrait) : Arrangement.Write(Arrangement.Read(null, isPortrait));
            List<string> some = [isSplit ? Arrangement.Split(first) : first!];
            while (some.Count < 500)
            {
                var all = Enum.GetValues<DeckGroup>().Where(g => (hasApps || g != DeckGroup.Apps) && (hasLater || g is not (DeckGroup.Shortcuts or DeckGroup.Volume)) && (isSplit || g is not (DeckGroup.KeyboardRight or DeckGroup.Typed))).ToList();
                var moves = Arrangement.Moves(some[^1], all[random.Next(all.Count)], isPortrait, isSplit);
                some.Add(moves[random.Next(moves.Count)]);
            }
            return [.. some.Distinct()];
        }
        List<string> found = [Arrangement.Write(Arrangement.Read(hasApps ? Arrangement.With(null, DeckGroup.Apps, isPortrait) : null, isPortrait))];
        var groups = Enum.GetValues<DeckGroup>().Where(g => g <= (hasApps ? DeckGroup.Apps : DeckGroup.Wheel)).ToList();
        HashSet<string> known = [.. found];
        for (var i = 0; i < found.Count; i++)
            found.AddRange(groups.SelectMany(g => Arrangement.Moves(found[i], g, isPortrait)).Where(known.Add).ToList());
        return found;
    }

    /// <summary>With every number of things hidden or not, and while editing.</summary>
    [InlineData(true, true, false, false, true, true), InlineData(false, true, false, false, true, true), InlineData(false, true, true, false, true, true),
        InlineData(true, true, false, true, true, true), InlineData(false, true, false, true, true, true), InlineData(false, true, true, true, true, true)]
    [Theory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true), InlineData(false, false, true), InlineData(false, true, true),
        InlineData(true, true, false, true), InlineData(false, true, false, true), InlineData(false, true, true, true),
        InlineData(true, true, false, false, true), InlineData(false, true, true, false, true), InlineData(false, true, true, true, true)]
    public void Whatever_is_shown_wherever_it_fits_and_fills_the_space(bool isPortrait, bool hasApps, bool isSplit = false, bool isRadial = false, bool hasClips = false, bool hasLater = false)
    {
        var (width, height) = isPortrait ? (411.0, 890.0) : (890.0, 411.0);
        var inside = new Rect(0, 30, width, height - 30);
        var groups = Enum.GetValues<DeckGroup>().Where(g => g <= (hasApps ? DeckGroup.Apps : DeckGroup.Wheel) || (hasLater && Arrangement.IsLater(g))).ToList();
        var rows = Enum.GetValues<Layer>().Select(l => KeyboardLayers.Rows(l, true, isSplit)).ToList();
        var circles = Enum.GetValues<Layer>().Select(l => isRadial && l != Layer.Numbers ? KeyboardLayers.Radial(l, true) : null).ToList();
        var arrangements = Arrangements(isPortrait, hasApps, isSplit, hasLater);
        Assert.True(arrangements.Count > 50);
        // Not every core: the tests beside it have time limits.
        Parallel.ForEach(arrangements, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, arrangement =>
        {
            for (var hidden = 0; hidden < (1 << groups.Count) - 1; hidden++)
            foreach (var (layer, radial) in (hidden == 0 ? rows : [rows[0]]).Zip(circles))
            foreach (var isEditing in new[] { false, true })
            foreach (var share in isSplit ? new[] { 0.3, 0.5, 0.7 } : [0.5])
            {
                bool Shows(DeckGroup g) => groups.Contains(g) && (g is not (DeckGroup.Shortcuts or DeckGroup.Volume) || arrangement.Contains($"{g}")) && (hidden & 1 << groups.IndexOf(g)) == 0;
                var all = DeckLayout.Compute(new(width, height), new(0, 30, 0, 0), new DeckOptions(arrangement, share, layer, true, true, Shows, isEditing, isSplit, radial, hasClips));
                string Why(string what) => $"{what}: {arrangement} without {hidden:b5}, editing {isEditing}";
                void Check(bool isRight, Func<string> what) { if (!isRight) Assert.Fail(Why(what())); }
                Check(all.Select(p => p.Id).Distinct().Count() == all.Count, () => "twice the same");
                foreach (var p in all)
                {
                    Check(inside.Contains(p.Bounds), () => $"{p.Id} is outside at {p.Bounds}");
                    Check(!p.IsRound || p.Key!.Kind == KeyKind.Space || p.Bounds.Width >= (hasLater ? 14 : 24), () => $"{p.Id} is {p.Bounds.Size}");
                    Check(Math.Min(p.Bounds.Width, p.Bounds.Height) >= (hasLater && isEditing ? 12 : 14), () => $"{p.Id} is {p.Bounds.Size}");
                }
                var cards = all.Where(p => p.Part == Part.Card).ToList();
                Check(cards.Select(c => c.Group!.Value).Order().SequenceEqual(groups.Where(Shows).SelectMany(g => isSplit && g == DeckGroup.Keyboard ? [g, DeckGroup.KeyboardRight, DeckGroup.Typed] : new[] { g }).Order()), () => "not the right cards");
                var places = all.Where(p => p.Part is not (Part.Card or Part.RemoveButton or Part.Dial)).ToList();
                foreach (var card in cards)
                foreach (var p in places)
                    Check(p.Group == card.Group && p.Part != Part.AddButton ? card.Bounds.Contains(p.Bounds) : !card.Bounds.Deflate(0.1).Intersects(p.Bounds), () => $"{p.Id} and {card.Id}");
                for (var i = 0; i < places.Count; i++)
                for (var j = 0; j < i; j++)
                    Check(places[i].IsRound && places[j].IsRound ? ((Vector)(places[i].Bounds.Center - places[j].Bounds.Center)).Length >= (places[i].Bounds.Width + places[j].Bounds.Width) / 2
                        : !places[i].Bounds.Deflate(0.1).Intersects(places[j].Bounds), () => $"{places[i].Id} and {places[j].Id}");
                if (!Shows(DeckGroup.Pad))
                    continue;
                var union = cards.Select(c => c.Bounds).Aggregate((a, b) => a.Union(b));
                Check(isPortrait ? union.Height > 760 : union.Width > 870, () => $"only {union}");
            }
        });
    }

    [Theory]
    [InlineData(null, true, "Keyboard|Pad,Wheel|Buttons"), InlineData("Wheel,Keyboard|Pad|Buttons", true, "Pad|Buttons|Wheel,Keyboard")]
    [InlineData(null, false, "Wheel|Pad,Buttons|Keyboard"), InlineData("Buttons|Keyboard,Wheel|Pad", false, "Pad|Keyboard,Wheel|Buttons")]
    public void Swapping_changes_sides(string? from, bool isPortrait, string to) => Assert.Equal(to, Arrangement.Swap(from, isPortrait));

    [Theory]
    [InlineData(null, "Keyboard|Typed,Pad,Buttons|Wheel|KeyboardRight"), InlineData("Pad,Buttons|Wheel,Keyboard", "Keyboard|Typed,Pad,Buttons|Wheel|KeyboardRight")]
    [InlineData("Wheel,Pad,Buttons|Keyboard", "Typed,Keyboard|Wheel,Pad,Buttons|KeyboardRight")]
    public void Splitting_the_keyboard_puts_half_at_each_end(string? from, string to)
    {
        Assert.Equal(to, Arrangement.Split(from));
        Assert.Equal(to, Arrangement.Write(Arrangement.Read(to, isPortrait: false, isSplit: true)));
        Assert.Equal(Arrangement.DefaultLandscape, Arrangement.Write(Arrangement.Read(to, isPortrait: false))); // never in the other
    }

    [Fact]
    public void The_typed_text_is_never_left_in_a_column_by_itself()
    {
        const string from = "Typed,Keyboard|Pad,Buttons|Wheel|KeyboardRight";
        foreach (var group in Enum.GetValues<DeckGroup>().Where(g => !Arrangement.IsLater(g)))
        {
            var moves = Arrangement.Moves(from, group, isPortrait: false, isSplit: true);
            Assert.Contains(from, moves); // back where it was
            Assert.All(moves, m => Assert.DoesNotContain("Typed", m.Split('|')));
        }
        Assert.Contains("Typed,Pad,Buttons|Wheel|KeyboardRight|Keyboard", Arrangement.Moves(from, DeckGroup.Keyboard, false, true));
    }

    [Theory, InlineData(false), InlineData(true)]
    public void The_typed_text_goes_over_a_radial_half_only_if_it_leaves_room(bool hasNumbers)
    {
        var places = DeckLayout.Compute(new(890, 411), new(0, 30, 0, 0), new DeckOptions("Typed,Keyboard|Pad,Buttons|Wheel|KeyboardRight", 0.5,
            KeyboardLayers.Rows(Layer.Letters, hasNumbers), true, Editing: true, Split: true, Radial: KeyboardLayers.Radial(Layer.Letters, hasNumbers)));
        Rect Of(string id) => places.Single(p => p.Id == id).Bounds;
        Assert.Equal(Of(hasNumbers ? "card.Pad" : "card.Keyboard").X, Of("card.Typed").X);
        Assert.InRange(Of("outer0.0").Width, 24, 60);
    }

    [Fact]
    public void Swapping_a_split_keyboard_leaves_each_half_to_its_hand() =>
        Assert.Equal("Keyboard|Wheel|Pad,Buttons|Typed,KeyboardRight", Arrangement.Swap("Typed,Keyboard|Pad,Buttons|Wheel|KeyboardRight", false, isSplit: true));

    [Theory, InlineData("Pad,Pad|Keyboard"), InlineData("nonsense"), InlineData("Keyboard|Pad"), InlineData("||"), InlineData("Pad,Buttons,Keyboard"), InlineData("Pad,Wheel|Buttons|Keyboard,Wheel")]
    public void A_broken_arrangement_is_the_usual_one(string text) =>
        Assert.Equal(Arrangement.DefaultLandscape, Arrangement.Write(Arrangement.Read(text, isPortrait: false)));

    [Theory, InlineData("Keyboard,Pad,Buttons", true, "Keyboard|Pad,Wheel|Buttons"), InlineData("Buttons,Keyboard|Pad", false, "Buttons,Keyboard|Pad|Wheel")]
    public void An_arrangement_from_before_the_wheel_moved_keeps_it_by_the_pad(string old, bool isPortrait, string now) =>
        Assert.Equal(now, Arrangement.Write(Arrangement.Read(old, isPortrait)));

    [Theory, InlineData("Aurora", "Polar", BackdropKind.Aurora), InlineData("Temoto", "Temoto", BackdropKind.Temoto), InlineData("Ocean", "Ocean", BackdropKind.None)]
    public void A_theme_that_had_a_background_keeps_it(string old, string theme, BackdropKind backdrop)
    {
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "settings.json"), $$"""{ "Theme": "{{old}}" }""");
        using (var store = new SettingsStore(folder.Path))
        {
            Assert.Equal((theme, backdrop), (store.Current.Theme, store.Current.Backdrop));
            store.Current.Backdrop = BackdropKind.None;
        }
        using var again = new SettingsStore(folder.Path);
        Assert.Equal(BackdropKind.None, again.Current.Backdrop); // and only the first time
    }

    [Fact]
    public void Settings_from_the_first_version_keep_their_layout()
    {
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "settings.json"), """{ "IsSwapped": true, "KeyboardShare": 60 }""");
        using var store = new SettingsStore(folder.Path);
        Assert.Equal("Keyboard|Pad,Wheel|Buttons", store.Current.Portrait.Arrangement);
        Assert.Equal(60, store.Current.Landscape.KeyboardShare);
        store.Save();
        Assert.DoesNotContain("IsSwapped", File.ReadAllText(Path.Combine(folder.Path, "settings.json")));
    }

    [Fact]
    public void Settings_from_before_profiles_become_the_first_one()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "settings.json");
        File.WriteAllText(file, """
            { "PortraitArrangement": "Keyboard|Pad,Wheel|Buttons", "LandscapeArrangement": "Buttons|Keyboard|Pad|Wheel", "PortraitKeyboardShare": 55,
              "LandscapeKeyboardShare": 45, "NumberRow": true, "ShowTyped": false, "PointerSpeed": 1.7 }
            """);
        LayoutProfile first;
        using (var store = new SettingsStore(folder.Path))
        {
            first = Assert.Single(store.Current.Profiles);
            Assert.Equal(new LayoutSide { Arrangement = "Keyboard|Pad,Wheel|Buttons", KeyboardShare = 55, NumberRow = true, ShowTyped = false }, first.Portrait);
            Assert.Equal(new LayoutSide { Arrangement = "Buttons|Keyboard|Pad|Wheel", KeyboardShare = 45, NumberRow = true, ShowTyped = false }, first.Landscape);
            store.Current.CopyProfile(0);
            store.Current.Portrait = store.Current.Portrait.Showing(DeckGroup.Wheel, false);
        }
        Assert.DoesNotContain("PortraitArrangement", File.ReadAllText(file));
        using var again = new SettingsStore(folder.Path);
        Assert.Equal((2, 1, 1.7), (again.Current.Profiles.Count, again.Current.ActiveProfile, again.Current.PointerSpeed));
        Assert.Equal(first, again.Current.Profiles[0]); // a change goes only into the one in use
        Assert.False(again.Current.Portrait.Shows(DeckGroup.Wheel));
        Assert.True(again.Current.Landscape.Shows(DeckGroup.Wheel));
    }

    [Theory, InlineData("""{ "Profiles": [], "ActiveProfile": 4 }"""), InlineData("""{ "Profiles": null }"""), InlineData("""{ "ActiveProfile": -3 }""")]
    public void There_is_always_a_profile(string json)
    {
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "settings.json"), json);
        using var store = new SettingsStore(folder.Path);
        Assert.Equal("Default", store.Current.Layout.Name);
        store.Current.DeleteProfile(0);
        Assert.Single(store.Current.Profiles);
    }

    [Fact]
    public void Profiles_are_copied_named_moved_and_deleted()
    {
        var settings = new ClientSettings();
        string All() => string.Join(' ', settings.Profiles.Select((p, i) => i == settings.ActiveProfile ? $"[{p.Name}]" : p.Name));
        settings.CopyProfile(0);
        Assert.Equal("Default [Default 2]", All());
        settings.CopyProfile(1);
        Assert.Equal("Default Default 2 [Default 3]", All());
        settings.RenameProfile(1, "  Couch ");
        settings.RenameProfile(2, "couch"); // taken
        Assert.Equal("Default Couch [couch 2]", All());
        settings.RenameProfile(1, "   ");
        settings.RenameProfile(1, "Couch"); // its own is fine
        settings.MoveProfile(2, 0);
        Assert.Equal("[couch 2] Default Couch", All());
        settings.MoveProfile(1, 2);
        Assert.Equal("[couch 2] Couch Default", All());
        settings.MoveProfile(0, 1);
        Assert.Equal("Couch [couch 2] Default", All());
        Assert.Equal((0, 2), (settings.ProfileBeside(-1), settings.ProfileBeside(1)));
        settings.DeleteProfile(0);
        Assert.Equal("[couch 2] Default", All());
        Assert.Equal((1, 1), (settings.ProfileBeside(-1), settings.ProfileBeside(1)));
        settings.UseProfile(1);
        settings.DeleteProfile(1);
        Assert.Equal("[couch 2]", All());
        settings.RenameProfile(0, "A name of twenty let");
        settings.CopyProfile(0);
        Assert.All(settings.Profiles, p => Assert.InRange(p.Name.Length, 1, ClientSettings.LongestName));
        Assert.NotEqual(settings.Profiles[0].Name, settings.Profiles[1].Name);
    }

    [Fact]
    public void A_radial_keyboard_has_all_the_keys()
    {
        foreach (var layer in Enum.GetValues<Layer>().Where(l => l != Layer.Numbers)) // that's in rows then too
        {
            var radial = KeyboardLayers.Radial(layer, false);
            var keys = radial.SelectMany(h => h.Above.SelectMany(r => r).Concat(h.Inner).Concat(h.Outer).Concat(h.Below)).ToList();
            var usual = KeyboardLayers.Rows(layer, false).SelectMany(r => r).Where(k => k.Kind != KeyKind.Space).ToList();
            string[] left = layer == Layer.MoreSymbols ? ["¶", "∆"] : [];
            Assert.Empty(usual.Select(k => (k.Kind, k.Label, k.Pc, k.Target)).Except(keys.Select(k => (k.Kind, k.Label, k.Pc, k.Target))).Where(k => !left.Contains(k.Label) && !(layer == Layer.Symbols && k.Label == "_")));
            Assert.Equal(keys.Count(k => k.Kind == KeyKind.Character), keys.Where(k => k.Kind == KeyKind.Character).DistinctBy(k => k.Label).Count());
        }
        Assert.Equal("etaoinsrhldu".Order(), KeyboardLayers.Radial(Layer.Letters, false).SelectMany(h => h.Inner).Select(k => k.Label[0]).Order());
        Assert.Equal("é", KeyboardLayers.Radial(Layer.Letters, false)[0].Inner[0].Alternates[1]); // e, still with its accents
    }

    [Fact]
    public void Splitting_keeps_every_key_and_gives_each_thumb_half()
    {
        foreach (var layer in Enum.GetValues<Layer>())
        foreach (var row in KeyboardLayers.Rows(layer, true, isSplit: true))
        {
            var (left, right) = KeyboardLayers.Split(row);
            Assert.Equal(row.Where(k => k.Kind != KeyKind.Space).Select(k => (k.Kind, k.Label, k.Pc, k.Target)),
                left.Concat(right).Where(k => k.Kind != KeyKind.Space).Select(k => (k.Kind, k.Label, k.Pc, k.Target)));
            Assert.Equal(row.Any(k => k.Kind == KeyKind.Space) ? 2 : 0, left.Concat(right).Count(k => k.Kind == KeyKind.Space));
            Assert.Equal(5, left.Sum(k => k.Width), 6);
            Assert.InRange(right.Sum(k => k.Width), 4, 5.000001);
            Assert.All(left.Concat(right), k => Assert.InRange(k.Width, 1, 2.500001));
        }
    }

    [Theory]
    [InlineData(null, true, "Pad,Wheel|Buttons|Apps|Keyboard"), InlineData("Keyboard|Pad,Wheel|Buttons", true, "Apps|Keyboard|Pad,Wheel|Buttons")]
    [InlineData(null, false, "Keyboard,Apps|Pad,Buttons|Wheel"), InlineData("Buttons,Keyboard|Pad|Wheel", false, "Buttons,Keyboard|Pad|Wheel|Apps")]
    public void Apps_come_in_by_the_keyboard_once(string? from, bool isPortrait, string to)
    {
        var with = Arrangement.With(from, DeckGroup.Apps, isPortrait);
        Assert.Equal(to, with);
        Assert.Equal(to, Arrangement.With(with, DeckGroup.Apps, isPortrait));
        Assert.Equal(to, Arrangement.Write(Arrangement.Read(to, isPortrait)));
        Assert.False(new LayoutSide { Arrangement = from }.Shows(DeckGroup.Apps));
        Assert.True(new LayoutSide { Arrangement = to }.Shows(DeckGroup.Apps));
    }

    private static TypedLine After(params Message[] messages)
    {
        var line = new TypedLine();
        foreach (var m in messages)
            line.Observe(m);
        return line;
    }

    private static Message.Text T(string text) => new(text);
    private static Message.Key K(PcKey key, bool down = true) => new(key, down);

    [Fact]
    public void The_typed_line_follows_corrections()
    {
        Assert.Equal("helo", After(T("h"), T("e"), T("x"), K(PcKey.Backspace), T("l"), T("o")).Text);
        Assert.Equal("ab↵c", After(T("b"), K(PcKey.Left), T("a"), K(PcKey.Right), K(PcKey.Enter), T("c")).Text);
        Assert.Equal("one ", After(T("one two"), K(PcKey.Ctrl), K(PcKey.Backspace)).Text);
    }

    [Fact]
    public void The_typed_line_takes_an_emoji_as_one()
    {
        Assert.Equal("ab", After(T("a😀"), K(PcKey.Backspace), T("b")).Text);
        Assert.Equal("ab😀", After(T("a😀"), K(PcKey.Left), T("b")).Text);
        Assert.Equal("ac", After(T("a😀c"), K(PcKey.Left), K(PcKey.Left), K(PcKey.Delete)).Text);
        Assert.Equal((-2, -1, -1), (After(T("a😀c")).StepsTo(1), After(T("a😀c")).StepsTo(3), After(T("a😀")).StepsTo(2)));
        Assert.Equal(199, After(T("😀" + new string('x', 199))).Text.Length); // never half of one
    }

    [Fact]
    public void The_typed_line_starts_over_once_the_caret_went_elsewhere()
    {
        Assert.Equal("b", After(T("a"), new Message.Button(MouseButton.Left, true), T("b")).Text);
        Assert.Equal("b", After(T("a"), K(PcKey.Up), T("b")).Text);
        Assert.Equal("ab", After(T("a"), K(PcKey.Ctrl), T("c"), K(PcKey.Ctrl, false), T("b")).Text);
        Assert.Equal("Ctrl+Shift+Esc", After(K(PcKey.Ctrl), K(PcKey.Shift), K(PcKey.Escape)).LastKey);
    }

    [Fact]
    public void Held_on_its_left_side_the_top_of_the_page_is_the_windows_right()
    {
        var window = new Size(400, 900);
        var top = Turn.ToWindow(window, 90).Transform(new Point(450, 0));
        Assert.Equal(400, top.X, 3);
        Assert.Equal(450, top.Y, 3);
        // A cutout at the window's top is then on the page's left.
        Assert.Equal(new Thickness(30, 0, 0, 0), Turn.Insets(new(0, 30, 0, 0), 90));
    }

    [Theory]
    [InlineData(90, 0, OrientationMode.Portrait, 0), InlineData(0, 0, OrientationMode.Landscape, 90), InlineData(0, 270, OrientationMode.Landscape, 270), InlineData(270, 0, OrientationMode.Auto, 270)]
    public void The_lock_decides_the_way_up(int upright, int current, OrientationMode mode, int expected) =>
        Assert.Equal(expected, Turn.Choose(upright, current, mode, new Size(400, 900)));

    [Fact]
    public void A_long_paste_shows_how_it_ends()
    {
        TypedLine Pasted(string text, params Message[] before)
        {
            var (line, clip) = (After(before), Message.Clip.Of(1, text));
            line.Paste(clip.IsWhole ? clip.Start : clip.End, clip.IsWhole || clip.IsEndAll);
            return line;
        }
        Assert.Equal("ab c", Pasted("b c", T("a")).Text);
        Assert.Equal("ab↵⇥c", Pasted("b\r\n\tc", T("a")).Text); // short, so all of it, new lines too
        var text = string.Concat(Enumerable.Range(0, 400).Select(i => (char)('a' + i % 26)));
        var line = Pasted(text, T("ab"), K(PcKey.Left));
        Assert.Equal(text[^Message.Clip.LongestEnd..] + "b", line.Text); // what was before it is too far back
        Assert.Equal(Message.Clip.LongestEnd, line.Caret);
        Assert.False(line.IsStale);
        Assert.Equal(1, line.Dropped);
        line.Observe(T("!"));
        Assert.EndsWith(text[^5..] + "!b", line.Text);
        foreach (var length in new[] { 99, 100, 101, 200, 201 })
        {
            var end = Message.Clip.Of(1, new string('x', length - 1) + "\n");
            Assert.Equal((length <= 100, Math.Min(length, 100)), (end.IsEndAll, end.End!.Length));
        }
        Assert.Equal(99, Message.Clip.Of(1, "\n" + string.Concat(Enumerable.Repeat("😀", 200)) + "x").End!.Length); // no half of one
    }

    [Fact]
    public void Shortcuts_read_back_as_written()
    {
        foreach (var (key, label) in KeyCombo.Choices)
        {
            for (var i = 0; i < 16; i++)
            {
                var combo = new KeyCombo(key, (i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0);
                Assert.Equal(combo, KeyCombo.Parse(combo.Write()));
                Assert.EndsWith(label, combo.ToString());
                Assert.True(key.Length == 1 || combo.Pc is not null);
            }
        }
        foreach (var nonsense in new[] { null, "", "Ctrl", "Ctrl+", "Hyper+a", "Ctrl+Shift", "é" })
            Assert.Null(KeyCombo.Parse(nonsense));
        foreach (var shortcut in Shortcut.Usual.Concat(Shortcut.Sets.SelectMany(s => s.Shortcuts)))
        {
            Assert.NotNull(KeyCombo.Parse(shortcut.Keys));
            Assert.NotNull(MaterialIcons.Find(shortcut.Icon));
        }
        Assert.Equal("Ctrl + Shift + T", KeyCombo.Parse("Ctrl+Shift+t")!.ToString());
        Assert.Contains("mail", MaterialIcons.Search("mail").First().Name);
        Assert.Empty(MaterialIcons.Search("qqqq"));
    }

    [Theory]
    [InlineData(null, DeckGroup.Volume, true, "Pad,Wheel,Volume|Buttons|Keyboard")]
    [InlineData(null, DeckGroup.Volume, false, "Keyboard|Pad,Buttons|Wheel|Volume")]
    [InlineData(null, DeckGroup.Shortcuts, true, "Pad,Wheel|Buttons|Shortcuts|Keyboard")]
    [InlineData(null, DeckGroup.Shortcuts, false, "Keyboard,Shortcuts|Pad,Buttons|Wheel")]
    public void What_came_later_has_a_place_to_go(string? from, DeckGroup group, bool isPortrait, string to)
    {
        Assert.Equal(to, Arrangement.With(from, group, isPortrait));
        Assert.Equal(to, Arrangement.With(to, group, isPortrait));
        Assert.Equal(to, Arrangement.Write(Arrangement.Read(to, isPortrait)));
        Assert.True(new LayoutSide { Arrangement = to }.Shows(group));
        Assert.False(new LayoutSide().Shows(group));
    }
}
