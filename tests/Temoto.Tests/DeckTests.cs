using Temoto.Client.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Temoto.Client;
using Temoto.Client.Deck;
using Temoto.Client.Net;
using Temoto.Client.Settings;
using ScreenView = Temoto.Host.ScreenView;
using Temoto.Protocol;
using MouseButton = Avalonia.Input.MouseButton;

namespace Temoto.Tests;

/// <summary>The app's screen without a screen: touches go in, messages come out. TEMOTO_SHOTS names a folder for pictures.</summary>
public sealed class DeckTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    public sealed class TestApp
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    private sealed class Screen
    {
        public readonly List<Message> Sent = [];
        public readonly FakePlatform Platform = new();
        public readonly ClientSettings Settings = new() { ThemeMode = ThemeMode.Dark, KnownPcs = [new("AA", "DESK", "10.0.0.2", 1)] };
        public readonly MainViewModel Model;
        public readonly Window Window;

        public Screen()
        {
            var link = new PcLink(Identity.Load(Identity.CreatePfx("t")), Settings, "t", a => a());
            Model = new MainViewModel(Settings, link);
            Window = new Window { Width = 411, Height = 890, Content = new MainView(Model, Platform, Sent.Add) };
            Window.Show();
        }

        public async Task Frames(int ms)
        {
            var until = Environment.TickCount64 + ms;
            do
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                await Task.Delay(8); // gives the thread back, or timers never fire
            }
            while (Environment.TickCount64 < until);
        }

        public DeckControl Deck => Window.GetVisualDescendants().OfType<DeckControl>().Single();
        public Point Find(string id) => Deck.Find(id) ?? throw new InvalidOperationException($"No {id}.");

        public async Task Tap(string id, int hold = 0)
        {
            var (x, y) = Find(id);
            Window.MouseDown(new(x, y), MouseButton.Left);
            if (hold > 0)
                await Frames(hold);
            Window.MouseUp(new(x, y), MouseButton.Left);
        }

        public async Task Shot(string name)
        {
            if (Environment.GetEnvironmentVariable("TEMOTO_SHOTS") is not { } folder)
                return;
            await Frames(20);
            Window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
        }
    }

    private static Task Run(Func<Screen, Task> test) => Session.Dispatch(async () =>
    {
        var screen = new Screen();
        await screen.Frames(500);
        await test(screen);
        screen.Window.Close();
        return true;
    }, CancellationToken.None);


    [Fact]
    public Task Types_shifts_and_picks_alternates() => Run(async s =>
    {
        await s.Tap("key4.0");             // q
        await s.Tap("key2.0");             // shift
        await s.Shot("portrait-shift");
        await s.Tap("key4.1");             // W
        await s.Tap("key4.2", hold: 400);  // e held: 3
        await s.Tap("key1.2");               // space
        Assert.Equal(["q", "W", "3", " "], s.Sent.OfType<Message.Text>().Select(t => t.Value));
    });

    [Fact]
    public Task Swiping_space_moves_the_caret_and_types_no_space() => Run(async s =>
    {
        s.Window.MouseDown(s.Find("key1.2"), MouseButton.Left);
        await s.Frames(20);
        for (var x = 0; x <= 60; x += 5)
            s.Window.MouseMove(s.Find("key1.2") + new Point(x, 0));
        s.Window.MouseUp(s.Find("key1.2") + new Point(60, 0), MouseButton.Left);
        Assert.NotEmpty(s.Sent);
        Assert.All(s.Sent, m => Assert.Equal(PcKey.Right, Assert.IsType<Message.Key>(m).Which));
    });

    [Fact]
    public Task Backspace_repeats_while_held() => Run(async s =>
    {
        await s.Tap("key2.8", hold: 700);
        var keys = s.Sent.Cast<Message.Key>().ToList();
        Assert.True(keys.Count(k => k.Down) > 3);
        Assert.Single(keys, k => !k.Down);
    });

    [Fact]
    public Task Swapping_takes_two_taps() => Run(async s =>
    {
        await s.Tap("swap");
        Assert.Null(s.Settings.PortraitArrangement);
        await s.Shot("swap-armed");
        await s.Tap("swap");
        Assert.Equal("Keyboard|Pad,Wheel|Buttons", s.Settings.PortraitArrangement);
        Assert.Null(s.Settings.LandscapeArrangement);
        await s.Frames(180);
        await s.Shot("swap-midway");
        await s.Frames(400);
        await s.Shot("portrait-swapped");
    });

    [Fact]
    public Task One_tap_on_swap_wears_off() => Run(async s =>
    {
        await s.Tap("swap");
        await s.Frames(2700);
        await s.Tap("swap");
        Assert.Null(s.Settings.PortraitArrangement);
    });

    [Fact]
    public Task Turned_keys_are_where_they_look() => Run(async s =>
    {
        await s.Shot("portrait");
        s.Platform.Hold(90);
        await s.Frames(190);
        await s.Shot("turning");
        await s.Frames(400);
        await s.Shot("landscape");
        await s.Tap("key5.0");
        Assert.Equal([new Message.Key(PcKey.Escape, true), new Message.Key(PcKey.Escape, false)], s.Sent);
    });

    [Theory, InlineData(0), InlineData(90), InlineData(270)]
    public Task Settings_scroll_whichever_way_they_are_turned(int angle) => Run(async s =>
    {
        s.Window.Height = 420; // or it all fits
        s.Model.IsEnteringAddress = true;
        s.Model.ShowSettings(atPc: true);
        s.Platform.Hold(angle);
        await s.Frames(600);
        var page = s.Window.GetVisualDescendants().OfType<SettingsView>().Single().GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Page");
        Assert.Equal(0, page.Offset.Y); // turning alone leaves it where it was
        // Upward as the person sees it, starting on a button, which mustn't then be pressed.
        var button = page.GetVisualDescendants().OfType<ToggleButton>().First(b => b.Content is "Enter an address instead");
        Point At(double up) => button.TranslatePoint(new Point(40, 20 - up), s.Window)!.Value;
        var points = Enumerable.Range(0, 20).Select(i => At(i * 10)).ToList(); // before it scrolls away
        s.Window.MouseDown(points[0], MouseButton.Left);
        points.ForEach(p => s.Window.MouseMove(p));
        await s.Frames(100); // resting before it lifts, so it doesn't glide on
        s.Window.MouseUp(points[^1], MouseButton.Left);
        Assert.InRange(page.Offset.Y, 150, 200);
        Assert.True(s.Model.IsEnteringAddress);
    });

    [Fact]
    public Task Holding_still_on_the_scroll_bar_keeps_scrolling() => Run(async s =>
    {
        s.Window.MouseDown(s.Find("scroll") + new Point(0, 120), MouseButton.Left);
        await s.Frames(400);
        await s.Shot("scrolling");
        var before = s.Sent.Count;
        await s.Frames(400);
        Assert.True(s.Sent.Count > before + 5);
        Assert.All(s.Sent, m => Assert.True(Assert.IsType<Message.Wheel>(m).Dy < 0));
        s.Window.MouseUp(s.Find("scroll") + new Point(0, 120), MouseButton.Left);
        before = s.Sent.Count;
        await s.Frames(300);
        Assert.Equal(before, s.Sent.Count);
    });

    [Fact]
    public Task Dragging_a_handle_moves_the_group_in_this_orientation_only() => Run(async s =>
    {
        s.Platform.Hold(90);
        await s.Frames(600);
        // The buttons, from under the pad to a column of their own at the far left. Canvas (x, y) is at window (411 - y, x).
        var from = s.Find("handle.Buttons");
        var to = new Point(411 - 14, 40);
        s.Window.MouseDown(from, MouseButton.Left);
        for (var i = 1; i <= 10; i++)
        {
            s.Window.MouseMove(from + (to - from) * (i / 10.0));
            await s.Frames(25);
            if (i == 6)
                await s.Shot("dragging");
        }
        Assert.Null(s.Settings.LandscapeArrangement); // not until it's let go
        s.Window.MouseUp(to, MouseButton.Left);
        Assert.Equal("Buttons|Keyboard|Pad|Wheel", s.Settings.LandscapeArrangement);
        Assert.Null(s.Settings.PortraitArrangement);
        await s.Frames(500);
        await s.Shot("landscape-three-columns");
        s.Settings.LandscapeArrangement = "Buttons,Keyboard|Pad,Wheel";
        await s.Frames(500);
        await s.Shot("landscape-buttons-over-keyboard");
        Assert.Empty(s.Sent);
    });

    [Fact]
    public Task Shows_what_was_typed() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        foreach (var key in new[] { "key4.4", "key4.2", "key3.1", "key4.4", "key1.2", "key4.0" }) // "test q"
            await s.Tap(key);
        await s.Tap("key5.2"); // Ctrl
        await s.Tap("key2.3"); // C
        await s.Shot("typed");
        Assert.Equal(("test q", "Ctrl+C"), (s.Deck.Typed.Text, s.Deck.Typed.LastKey));
        await s.Tap("clear");
        await s.Shot("clear-armed");
        Assert.Equal("test q", s.Deck.Typed.Text);
        await s.Tap("clear");
        await s.Frames(110);
        await s.Shot("clearing");
        Assert.Equal("", s.Deck.Typed.Text);
    });

    [Fact]
    public Task One_tap_on_clear_wears_off() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        await s.Tap("key4.4");
        await s.Tap("clear");
        await s.Frames(2700);
        await s.Tap("clear");
        Assert.Equal("t", s.Deck.Typed.Text);
    });

    [Fact]
    public Task Tapping_the_typed_text_moves_the_caret() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        foreach (var key in new[] { "key4.4", "key4.2", "key3.1", "key4.4" }) // "test"
            await s.Tap(key);
        await s.Frames(500);
        s.Sent.Clear();
        var far = s.Find("typed") - new Point(100, 0); // left of all of it
        s.Window.MouseDown(far, MouseButton.Left);
        s.Window.MouseUp(far, MouseButton.Left);
        Assert.Equal(Enumerable.Repeat(new[] { new Message.Key(PcKey.Left, true), new Message.Key(PcKey.Left, false) }, 4).SelectMany(k => k), s.Sent);
        Assert.Equal(0, s.Deck.Typed.Caret);
        await s.Tap("key4.0");
        Assert.Equal("qtest", s.Deck.Typed.Text);
        await s.Frames(60);
        await s.Shot("typing-midway");
        // After a click the caret could be anywhere, so it isn't moved.
        await s.Tap("left");
        s.Sent.Clear();
        s.Window.MouseDown(far, MouseButton.Left);
        s.Window.MouseUp(far, MouseButton.Left);
        Assert.Empty(s.Sent);
    });

    [Fact]
    public Task Only_the_new_letter_bounces_in_however_long_the_text() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        for (var i = 0; i < 205; i++)
            await s.Tap("key4.4");
        await s.Frames(500);
        await s.Tap("key4.0");
        Assert.Equal(200, s.Deck.Typed.Text.Length);
        Assert.Equal(1, s.Deck.Arriving);
    });

    [Fact]
    public Task Sliding_on_the_typed_text_moves_the_caret() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        foreach (var key in new[] { "key4.4", "key4.2", "key3.1", "key4.4" }) // "test"
            await s.Tap(key);
        s.Sent.Clear();
        var from = s.Find("typed");
        s.Window.MouseDown(from, MouseButton.Left);
        for (var x = 0; x <= 45; x += 5)
            s.Window.MouseMove(from - new Point(x, 0));
        s.Window.MouseUp(from - new Point(45, 0), MouseButton.Left);
        Assert.Equal(2, s.Deck.Typed.Caret); // and lifting isn't also a tap
        Assert.Equal(4, s.Sent.Count);
        Assert.All(s.Sent, m => Assert.Equal(PcKey.Left, Assert.IsType<Message.Key>(m).Which));
    });

    [Fact]
    public Task The_wheel_scrolls_lying_down_too() => Run(async s =>
    {
        s.Settings.PortraitArrangement = "Wheel|Buttons,Keyboard|Pad";
        await s.Frames(500);
        var right = s.Find("scroll") + new Point(130, 0);
        s.Window.MouseDown(right, MouseButton.Left);
        await s.Frames(400);
        await s.Shot("wheel-lying");
        s.Window.MouseUp(right, MouseButton.Left);
        Assert.NotEmpty(s.Sent);
        Assert.All(s.Sent, m => Assert.True(Assert.IsType<Message.Wheel>(m).Dy < 0)); // down
        s.Settings.PortraitArrangement = "Pad,Buttons|Keyboard,Wheel";
        await s.Frames(500);
        await s.Shot("portrait-beside");
        s.Platform.Hold(90);
        s.Settings.LandscapeArrangement = "Keyboard,Wheel|Buttons,Pad";
        await s.Frames(600);
        await s.Shot("landscape-stacked");
    });

    [Fact]
    public Task Dragging_the_wheel_beside_the_keyboard() => Run(async s =>
    {
        var from = s.Find("handle.Wheel");
        var to = s.Find("handle.Keyboard") - new Point(170, 0);
        s.Window.MouseDown(from, MouseButton.Left);
        for (var i = 1; i <= 10; i++)
        {
            s.Window.MouseMove(from + (to - from) * (i / 10.0));
            await s.Frames(25);
        }
        s.Window.MouseUp(to, MouseButton.Left);
        Assert.Equal("Pad|Buttons|Wheel,Keyboard", s.Settings.PortraitArrangement);
    });

    [Fact]
    public Task The_pcs_screen_shows_on_the_pad_and_zooms() => Run(async s =>
    {
        Message.Watch? Asked() => s.Sent.OfType<Message.Watch>().LastOrDefault();
        await s.Tap("view");
        await s.Frames(450);
        await s.Shot("view-disconnected");
        Assert.True(s.Settings.ShowView);
        Assert.Null(Asked()); // nobody to ask
        s.Deck.SetStatus("DESK", true);
        Assert.Null(Asked()); // an earlier version, which would hang up
        s.Deck.SetStatus("DESK", true, canView: true);
        var at1 = Asked()!;
        Assert.InRange(at1.Width, 250, 411);

        using (var screen = new ScreenView())
            s.Deck.ShowView(screen.Next(at1.Width, at1.Height)!);
        await s.Frames(50);
        await s.Shot("view");

        var zoom = s.Find("zoom");
        s.Window.MouseDown(zoom, MouseButton.Left);
        s.Window.MouseMove(zoom + new Point(400, 0));
        s.Window.MouseUp(zoom + new Point(400, 0), MouseButton.Left);
        Assert.Equal(4, s.Settings.ViewZoom, 3);
        Assert.Equal(at1.Width / 4.0, Asked()!.Width, 1.0);
        s.Window.MouseDown(zoom - new Point(130, 0), MouseButton.Left); // minus
        s.Window.MouseUp(zoom - new Point(130, 0), MouseButton.Left);
        Assert.Equal(4 / Math.Pow(16, 0.125), s.Settings.ViewZoom, 3);

        s.Model.ShowSettings(false);
        Assert.True(Asked()!.IsNothing);
        s.Model.GoBack();
        Assert.False(Asked()!.IsNothing);
        await s.Tap("view");
        Assert.True(Asked()!.IsNothing);
    });

    [Fact]
    public Task A_key_held_through_a_change_of_layer_is_let_go() => Run(async s =>
    {
        var deck = s.Deck;
        deck.HoldForTest("key2.8", 5); // backspace
        await s.Tap("key1.0"); // ?123
        deck.LiftForTest(5);
        Assert.Equal(new Message.Key(PcKey.Backspace, false), s.Sent[^1]);
        Assert.DoesNotContain(s.Sent, m => m is Message.Text);
    });

    [Fact]
    public Task Survives_typing_anything_fast() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        var random = new Random(7);
        for (var i = 0; i < 250; i++)
        {
            var at = s.Find("typed") + new Point(random.Next(-200, 200), random.Next(-20, 330));
            s.Window.MouseDown(at, MouseButton.Left);
            if (random.Next(4) == 0)
                s.Window.MouseMove(at + new Point(random.Next(-60, 60), random.Next(-30, 30)));
            if (random.Next(12) == 0)
                await s.Frames(random.Next(350));
            s.Window.MouseUp(at, MouseButton.Left);
            if (i % 5 == 0)
                await s.Frames(1);
            if (s.Model.IsSettingsOpen)
                s.Model.IsSettingsOpen = false;
        }
    });

    [Fact]
    public Task Settings_go_back_page_by_page() => Run(async s =>
    {
        await s.Tap("settings");
        Assert.True(s.Model is { IsSettingsOpen: true, IsHome: true });
        await s.Frames(300);
        await s.Shot("settings-home");
        foreach (var page in s.Model.Pages)
        {
            s.Model.OpenPageCommand.Execute(page.Page);
            await s.Frames(300);
            await s.Shot($"settings-{page.Title.ToLowerInvariant()}");
        }
        s.Model.GoBack();
        Assert.True(s.Model is { IsSettingsOpen: true, IsHome: true });
        s.Model.GoBack();
        Assert.False(s.Model.IsSettingsOpen);
        await s.Tap("status");
        Assert.Equal(SettingsPage.Pc, s.Model.Page);
    });

    [Theory, InlineData(BackdropKind.Bokeh, "Ocean"), InlineData(BackdropKind.Aurora, "Polar"), InlineData(BackdropKind.Temoto, "Temoto")]
    public Task Backgrounds(BackdropKind kind, string theme) => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        (s.Settings.Theme, s.Settings.Backdrop) = (theme, kind);
        await s.Tap("key4.4");
        await s.Frames(600);
        s.Window.MouseDown(s.Find("pad"), MouseButton.Left);
        await s.Frames(250);
        await s.Shot($"{kind}-dark");
        s.Window.MouseUp(s.Find("pad"), MouseButton.Left);
        s.Settings.ThemeMode = ThemeMode.Light;
        s.Platform.Hold(90);
        await s.Frames(700);
        await s.Shot($"{kind}-light");
    });

    [Fact]
    public Task Pictures_of_the_rest() => Run(async s =>
    {
        await s.Tap("key5.5");
        await s.Shot("function-layer");
        await s.Tap("key5.5");
        s.Window.MouseDown(s.Find("key4.2"), MouseButton.Left);
        await s.Frames(450);
        await s.Shot("alternates");
        s.Window.MouseUp(s.Find("key4.2"), MouseButton.Left);
        s.Model.IsSettingsOpen = true;
        await s.Frames(100);
        s.Settings.ThemeMode = ThemeMode.Light;
        s.Settings.Theme = "Forest";
        await s.Frames(400);
        await s.Shot("settings-light");
        s.Platform.Hold(270);
        await s.Frames(600);
        await s.Shot("settings-landscape");
        s.Model.IsSettingsOpen = false;
        await s.Frames(100);
        await s.Shot("landscape-light");
    });
}
