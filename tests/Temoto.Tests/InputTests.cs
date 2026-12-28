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

    public static TheoryData<double, double, string> Arrangements()
    {
        var data = new TheoryData<double, double, string>();
        foreach (var isPortrait in new[] { true, false })
        {
            // Everything that dragging can get to, however many drags it takes.
            List<string> found = [Arrangement.Write(Arrangement.Read(null, isPortrait))];
            for (var i = 0; i < found.Count; i++)
                found.AddRange(Enum.GetValues<DeckGroup>().SelectMany(g => Arrangement.Moves(found[i], g, isPortrait)).Distinct().Except(found).ToList());
            found.ForEach(a => data.Add(isPortrait ? 411 : 890, isPortrait ? 890 : 411, a));
        }
        return data;
    }

    [Theory, MemberData(nameof(Arrangements))]
    public void Nothing_overlaps_or_leaves_its_card(double width, double height, string arrangement)
    {
        foreach (var layer in Enum.GetValues<Layer>())
        {
            var all = DeckLayout.Compute(new(width, height), new(0, 30, 0, 0), new DeckOptions(arrangement, 0.5, KeyboardLayers.Rows(layer, true), true, true, true));
            Assert.Equal(all.Count, all.Select(p => p.Id).Distinct().Count());
            Assert.All(all, p => Assert.True(new Rect(0, 30, width, height - 30).Contains(p.Bounds), p.Id));
            var cards = all.Where(p => p.Part == Part.Card).ToList();
            var places = all.Except(cards).ToList();
            Assert.Equal(4, cards.Count);
            foreach (var card in cards)
                Assert.All(places, p => Assert.True(p.Group == card.Group ? card.Bounds.Contains(p.Bounds) : !card.Bounds.Deflate(0.1).Intersects(p.Bounds), $"{p.Id} and {card.Id}"));
            foreach (var a in places)
                Assert.All(places.Where(b => b.Id != a.Id), b => Assert.False(a.Bounds.Deflate(0.1).Intersects(b.Bounds), $"{a.Id} and {b.Id}"));
            Assert.All(places, p => Assert.True(p.Bounds.Width >= 14 && p.Bounds.Height >= 14, $"{p.Id} is {p.Bounds.Size}"));
        }
    }

    [Theory]
    [InlineData(null, true, "Keyboard|Pad,Wheel|Buttons"), InlineData("Wheel,Keyboard|Pad|Buttons", true, "Pad|Buttons|Wheel,Keyboard")]
    [InlineData(null, false, "Wheel|Pad,Buttons|Keyboard"), InlineData("Buttons|Keyboard,Wheel|Pad", false, "Pad|Keyboard,Wheel|Buttons")]
    public void Swapping_changes_sides(string? from, bool isPortrait, string to) => Assert.Equal(to, Arrangement.Swap(from, isPortrait));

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
        Assert.Equal("Keyboard|Pad,Wheel|Buttons", store.Current.PortraitArrangement);
        Assert.Equal(60, store.Current.LandscapeKeyboardShare);
        store.Save();
        Assert.DoesNotContain("IsSwapped", File.ReadAllText(Path.Combine(folder.Path, "settings.json")));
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
}
