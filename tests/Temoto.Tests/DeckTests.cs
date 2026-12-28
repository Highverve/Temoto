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

    private static async Task TypeTestQ(Screen s)
    {
        s.Deck.SetStatus("DESK", true);
        foreach (var key in new[] { "key4.4", "key4.2", "key3.1", "key4.4", "key1.2", "key4.0", "key1.2", "key4.1", "key4.2" }) // "test q we"
            await s.Tap(key);
        await s.Frames(300);
        s.Sent.Clear();
    }

    private static async Task SlideTo(Screen s, Point from, Point to)
    {
        for (var i = 1; i <= 6; i++)
        {
            s.Window.MouseMove(from + (to - from) * (i / 6.0));
            await s.Frames(16);
        }
    }

    private static int Backspaces(Screen s) => s.Sent.Count(m => m is Message.Key { Which: PcKey.Backspace, Down: true });

    [Fact]
    public Task Holding_backspace_and_sliding_deletes_words() => Run(async s =>
    {
        await TypeTestQ(s);
        var key = s.Find("key2.8");
        s.Window.MouseDown(key, MouseButton.Left);
        await s.Frames(420);
        Assert.Equal((0, false), s.Deck.Sliding);
        Assert.Empty(s.Sent); // only holding it does nothing
        await SlideTo(s, key, key - new Point(55, 0));
        await s.Frames(200);
        Assert.Equal((2, false), s.Deck.Sliding);
        Assert.Equal(4, s.Deck.Typed.Selected); // "q we"
        await s.Shot("slide-two");
        s.Window.MouseDown(s.Find("left"), MouseButton.Right); // a second button is all a mouse has; nothing comes of it
        s.Window.MouseUp(key - new Point(55, 0), MouseButton.Left);
        Assert.Equal(1, Backspaces(s));
        Assert.Equal("test ", s.Deck.Typed.Text);
        Assert.Null(s.Deck.Sliding);
        await s.Frames(80);
        await s.Shot("slide-closing");
        await s.Frames(200);
        await s.Tap("key4.0");
        Assert.Equal("test q", s.Deck.Typed.Text);
    });

    [Fact]
    public Task Sliding_back_keeps_the_words_and_past_the_middle_it_runs_on() => Run(async s =>
    {
        await TypeTestQ(s);
        var key = s.Find("key2.8");
        s.Window.MouseDown(key, MouseButton.Left);
        await SlideTo(s, key, key - new Point(320, 0)); // at once, without holding first
        await s.Frames(250);
        var before = s.Deck.Sliding!.Value.Words;
        Assert.InRange(before, 8, 40);
        await s.Frames(400);
        await s.Shot("slide-far");
        Assert.InRange(s.Deck.Sliding!.Value.Words, before + 2, before + 12);
        Assert.True(s.Deck.Typed.Beyond > 5);
        await SlideTo(s, key - new Point(320, 0), key);
        await s.Frames(1500);
        Assert.Equal((0, false), s.Deck.Sliding);
        s.Window.MouseUp(key, MouseButton.Left);
        Assert.Equal(0, Backspaces(s));
        Assert.Equal(("test q we", 9, false), (s.Deck.Typed.Text, s.Deck.Typed.Caret, s.Deck.Typed.IsStale));
    });

    [Fact]
    public Task Sliding_up_highlights_to_copy_cut_or_paste() => Run(async s =>
    {
        await TypeTestQ(s);
        var key = s.Find("key2.8");
        async Task Highlight()
        {
            s.Window.MouseDown(key, MouseButton.Left);
            await s.Frames(420);
            await SlideTo(s, key, key - new Point(30, 0));
            await SlideTo(s, key - new Point(30, 0), key - new Point(30, 75));
            await s.Frames(250);
            Assert.Equal((1, true), s.Deck.Sliding);
            await s.Shot("slide-up");
            s.Window.MouseUp(key - new Point(30, 75), MouseButton.Left);
            await s.Frames(300);
        }
        void Press(string action)
        {
            s.Sent.Clear();
            s.Window.MouseDown(s.Deck.FindAction(action)!.Value, MouseButton.Left);
            s.Window.MouseUp(s.Deck.FindAction(action)!.Value, MouseButton.Left);
        }
        Message[] Shortcut(string letter) => [new Message.Key(PcKey.Ctrl, true), new Message.Text(letter), new Message.Key(PcKey.Ctrl, false)];

        await Highlight();
        Assert.Equal(0, Backspaces(s));
        Assert.Equal(2, s.Deck.Typed.Selected);
        await s.Shot("actions");
        Press("Copy");
        Assert.Equal(Shortcut("c"), s.Sent);
        Assert.True(s.Deck.Typed.HasSelection);
        await s.Tap("left"); // somewhere else, to paste there
        Press("Copy");
        Assert.Empty(s.Sent); // with nothing highlighted it would stop what's running in a terminal
        Press("Paste");
        Assert.Equal(Shortcut("v"), s.Sent);
        Assert.Null(s.Deck.FindAction("Paste"));

        foreach (var letter in new[] { "key4.4", "key1.2", "key4.0" })
            await s.Tap(letter);
        await Highlight();
        Press("Cut");
        Assert.Equal(Shortcut("x"), s.Sent);
        Assert.Equal("wet ", s.Deck.Typed.Text); // with the "we" pasted before
        Press("Paste"); // in the same place: it all comes back
        Assert.Equal(("wet q", false), (s.Deck.Typed.Text, s.Deck.Typed.IsStale));
        await Highlight();
        Press("Cut");
        Press(""); // close
        Assert.Empty(s.Sent);
        Assert.Null(s.Deck.FindAction("Copy"));

        await Highlight();
        await s.Tap("left"); // clicking away with nothing copied puts them away
        Assert.Null(s.Deck.FindAction("Copy"));
        await s.Tap("key4.0");
        await Highlight();
        await s.Tap("key4.1"); // typing replaces it
        Assert.Equal(("w", false), (s.Deck.Typed.Text, s.Deck.Typed.HasSelection));
        Assert.Null(s.Deck.FindAction("Copy"));

        s.Settings.ShowTyped = false; // over the top row of keys instead
        s.Platform.Hold(90);
        await s.Frames(600);
        key = s.Find("key2.8");
        s.Window.MouseDown(key, MouseButton.Left);
        await s.Frames(420);
        await SlideTo(s, key, key + new Point(0, -60)); // turned, left is up
        await SlideTo(s, key + new Point(0, -60), key + new Point(75, -60));
        await s.Frames(200);
        Assert.Equal(true, s.Deck.Sliding?.IsHighlighter);
        await s.Shot("slide-landscape");
        s.Window.MouseUp(key + new Point(75, -60), MouseButton.Left);
        await s.Frames(300);
        await s.Shot("actions-landscape");
        Press("Cut");
        Assert.Equal(Shortcut("x"), s.Sent);
    });

    [Fact]
    public Task Backspace_is_still_a_key() => Run(async s =>
    {
        await TypeTestQ(s);
        await s.Tap("key2.8");
        Assert.Equal([new Message.Key(PcKey.Backspace, true), new Message.Key(PcKey.Backspace, false)], s.Sent);
        Assert.Equal("test q w", s.Deck.Typed.Text);
        s.Sent.Clear();
        s.Deck.HoldForTest("key2.8", 7);
        await s.Tap("key4.0"); // the next finger's down before this one's up: the order holds
        s.Deck.LiftForTest(7);
        Assert.Equal("test q q", s.Deck.Typed.Text);
        await s.Tap("key5.2"); // Ctrl: a word, as ever
        await s.Tap("key2.8");
        Assert.Equal("test q ", s.Deck.Typed.Text);
        s.Settings.BackspaceSlider = false;
        s.Sent.Clear();
        await s.Tap("key2.8", hold: 700);
        Assert.True(Backspaces(s) > 3);
        s.Settings.BackspaceSlider = true;
        s.Sent.Clear();
        s.Window.MouseDown(s.Find("key2.8"), MouseButton.Left);
        await s.Frames(420);
        s.Window.MouseMove(s.Find("key2.8") - new Point(60, 0));
        await s.Frames(100);
        s.Model.ShowSettings(false); // whatever interrupts it deletes nothing
        s.Window.MouseUp(s.Find("key2.8") - new Point(60, 0), MouseButton.Left);
        Assert.Equal(0, Backspaces(s));
        Assert.False(s.Deck.Typed.HasSelection);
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
        s.Deck.SetStatus("DESK", true, Viewing.Pointed);
        var at1 = Asked()!;
        Assert.InRange(at1.Width, 250, 411 * 1.5);

        using (var screen = new ScreenView())
        {
            s.Deck.ShowView(screen.Next(at1.Width, at1.Height, withPointer: false)!);
            foreach (var news in screen.Pointer())
                s.Deck.ShowPointer(news);
        }
        await s.Frames(50);
        await s.Shot("view");

        var zoom = s.Find("zoom");
        s.Window.MouseDown(zoom, MouseButton.Left);
        s.Window.MouseMove(zoom + new Point(400, 0));
        s.Window.MouseUp(zoom + new Point(400, 0), MouseButton.Left);
        Assert.Equal(4, s.Settings.ViewZoom, 3);
        await s.Frames(700);
        Assert.Equal(at1.Width / 4.0, Asked()!.Width, 1.0);
        s.Window.MouseDown(zoom - new Point(130, 0), MouseButton.Left); // minus
        s.Window.MouseUp(zoom - new Point(130, 0), MouseButton.Left);
        Assert.Equal(4 / Math.Pow(16, 0.125), s.Settings.ViewZoom, 3);
        await s.Frames(60);
        await s.Shot("zoom-tapped");

        s.Model.ShowSettings(false);
        Assert.True(Asked()!.IsNothing);
        s.Model.GoBack();
        Assert.False(Asked()!.IsNothing);
        await s.Tap("view");
        Assert.True(Asked()!.IsNothing);
    });

    /// <summary>A PC that takes a while to answer, with its mouse always on the move.</summary>
    [Theory, InlineData(true, 1), InlineData(true, 0), InlineData(false, 0.5)]
    public Task The_view_never_runs_out_of_picture(bool isSmooth, double smoothness) => Run(async s =>
    {
        (s.Settings.SmoothView, s.Settings.ViewSmoothness) = (isSmooth, smoothness);
        s.Deck.SetStatus("DESK", true, Viewing.Placed);
        s.Settings.ShowView = true;
        await s.Frames(500);
        using var bitmap = new SkiaSharp.SKBitmap(90, 80);
        var image = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 50).ToArray();
        var late = new Queue<Message.Watch>();
        var (checks, lagged, mouse) = (0, 0.0, 0);
        async Task Go(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                late.Enqueue(s.Sent.OfType<Message.Watch>().Last());
                mouse += 9;
                if (late.Count > 6 && late.Dequeue() is { IsNothing: false } asked && i % 2 == 0)
                    s.Deck.ShowView(new Message.View(asked.Width, asked.Height, image, (mouse, -mouse / 2)));
                await s.Frames(1);
                if (s.Deck.Sight is not var (shown, picture))
                    continue;
                checks++;
                lagged = Math.Max(lagged, picture.Center.X - shown.Center.X);
                Assert.True(picture.Inflate(1.5).Contains(shown), $"{shown} isn't all in {picture}");
            }
        }
        await Go(30);
        foreach (var zoom in new[] { 0.25, 4, 0.25, 1, 3, 2.5, 0.4, 4 }) // the big jumps, and changes of mind
        {
            s.Settings.ViewZoom = zoom;
            await Go(zoom == 1 ? 5 : 28);
        }
        Assert.True(checks > 150);
        if (isSmooth)
            Assert.True(lagged > 5);
        else
            Assert.InRange(lagged, 0, 0.01);
        await Go(20);
        Assert.Equal(s.Sent.OfType<Message.Watch>().Last().Width, s.Deck.Sight!.Value.Picture.Width); // and it settled
    });

    /// <summary>A blue picture, red in its middle, where the PC's mouse is.</summary>
    private static byte[] MarkedPicture(Message.Watch asked)
    {
        using var bitmap = new SkiaSharp.SKBitmap(asked.Width, asked.Height);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(new SkiaSharp.SKColor(0, 0, 200));
        using var red = new SkiaSharp.SKPaint { Color = new(255, 0, 0) };
        canvas.DrawRect(asked.Width / 2f - 6, asked.Height / 2f - 6, 12, 12, red);
        return bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// <summary>The middle of all of a color on the pad, from the pad's own.</summary>
    private static Vector Mark(Screen s, Func<SkiaSharp.SKColor, bool> isIt)
    {
        var file = new MemoryStream();
        s.Window.CaptureRenderedFrame()!.Save(file);
        using var shot = SkiaSharp.SKBitmap.Decode(file.ToArray());
        var scale = shot.Width / s.Window.ClientSize.Width;
        var pad = s.Find("pad");
        var (sum, count) = (default(Vector), 0);
        for (var y = -90; y <= 90; y++)
        for (var x = -90; x <= 90; x++)
        {
            if (!isIt(shot.GetPixel((int)((pad.X + x) * scale), (int)((pad.Y + y) * scale))))
                continue;
            sum += new Vector(x, y);
            count++;
        }
        Assert.True(count > 20, "no mark on the pad");
        return sum / count;
    }

    private static bool IsRed(SkiaSharp.SKColor c) => c is { Red: > 180, Green: < 90, Blue: < 90 };
    private static bool IsGreen(SkiaSharp.SKColor c) => c is { Red: < 90, Green: > 180, Blue: < 90 };

    [Fact]
    public Task Without_following_the_mouse_stays_in_the_middle_of_every_frame() => Run(async s =>
    {
        s.Settings.SmoothView = false;
        s.Deck.SetStatus("DESK", true, Viewing.Placed);
        s.Settings.ShowView = true;
        await s.Frames(500);
        var asked = s.Sent.OfType<Message.Watch>().Last();
        var image = MarkedPicture(asked);
        s.Deck.ShowView(new(asked.Width, asked.Height, image, (0, 0)));
        await s.Frames(300);
        for (var i = 1; i <= 12; i++)
        {
            s.Deck.ShowView(new(asked.Width, asked.Height, image, (i * 25, 0)));
            Dispatcher.UIThread.RunJobs(); // the picture's in, and the view hasn't had a frame to move on to it
            Assert.Equal(default, s.Deck.PictureOff);
            Assert.InRange(Mark(s, IsRed).Length, 0, 1.5);
        }
    });

    [Fact]
    public Task The_pointer_is_drawn_where_it_is_now_not_where_the_picture_was_taken() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true, Viewing.Pointed);
        s.Settings.ShowView = true;
        await s.Frames(500);
        var asked = s.Sent.OfType<Message.Watch>().Last();
        Assert.Equal(Viewing.Pointed, asked.How);
        using var shape = new SkiaSharp.SKBitmap(11, 11);
        shape.Erase(new SkiaSharp.SKColor(0, 255, 0));
        s.Deck.ShowPointer(new Message.PointerShape(5, 5, shape.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray()));
        s.Deck.ShowPointer(new Message.Pointer(100, 100));
        s.Deck.ShowView(new(asked.Width, asked.Height, MarkedPicture(asked), (100, 100)));
        await s.Frames(300);
        Assert.InRange(Mark(s, IsGreen).Length, 0, 1.5);
        s.Deck.ShowPointer(new Message.Pointer(130, 100)); // and no new picture
        await s.Frames(1500);
        var (pointer, picture) = (Mark(s, IsGreen), Mark(s, IsRed));
        Assert.InRange(pointer.Length, 0, 1.5);
        Assert.InRange((pointer - picture).X, 28, 32); // the zoom is 1
        s.Deck.ShowPointer(new Message.PointerShape(0, 0, []));
        await s.Frames(50);
        Assert.ThrowsAny<Exception>(() => Mark(s, IsGreen)); // hidden, as over a video
    });

    /// <summary>The PC's mouse goes at a steady speed; news of it comes unevenly, and pictures seldom and late.</summary>
    [Theory, InlineData(300, 0.5), InlineData(900, 0.5), InlineData(900, 0), InlineData(900, 1), InlineData(2000, 0.5)]
    public Task A_steady_mouse_makes_for_a_steady_view(int speed, double smoothness) => Run(async s =>
    {
        s.Settings.ViewSmoothness = smoothness;
        s.Deck.SetStatus("DESK", true, Viewing.Pointed);
        s.Settings.ShowView = true;
        await s.Frames(500);
        var asked = s.Sent.OfType<Message.Watch>().Last();
        using var bitmap = new SkiaSharp.SKBitmap(90, 80);
        var image = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 50).ToArray();
        var random = new Random(4);
        var arrivals = new PriorityQueue<Action, double>();
        int At(double ms) => (int)(speed * ms / 1000);
        for (var t = 0.0; t < 3000; t += 15.6)
        {
            var at = At(t);
            arrivals.Enqueue(() => s.Deck.ShowPointer(new Message.Pointer(at, 0)), t + 5 + 6 * random.NextDouble());
        }
        for (var t = 0.0; t < 3000; t += 42)
        {
            var at = At(t);
            arrivals.Enqueue(() => s.Deck.ShowView(new(asked.Width, asked.Height, image, (at, 0))), t + 45 + 12 * random.NextDouble());
        }
        List<(double Camera, double Pointer)> path = [];
        for (var t = 0.0; t < 2900; t += 1000 / 60.0)
        {
            while (arrivals.TryPeek(out var arrive, out var when) && when <= t)
            {
                arrivals.Dequeue();
                arrive();
            }
            Dispatcher.UIThread.RunJobs();
            s.Deck.ViewFrame(1000 / 60.0);
            if (t > 1000)
                path.Add((s.Deck.Sight!.Value.Shown.Center.X, s.Deck.PointerAt!.Value.X));
        }
        double Unevenness(Func<(double Camera, double Pointer), double> of)
        {
            var steps = path.Zip(path.Skip(1), (a, b) => of(b) - of(a)).ToList();
            return Math.Sqrt(steps.Average(d => Math.Pow(d - speed / 60.0, 2))) / (speed / 60.0);
        }
        var (view, pointer) = (Unevenness(p => p.Camera), Unevenness(p => p.Pointer));
        var last = path[^1];
        Report($"{speed} px/s at {smoothness}: view {view:P0}, pointer {pointer:P0}, pointer {At(2900) - last.Pointer:0} px late, view {last.Pointer - last.Camera:0} behind it\n");
        Assert.InRange(view, 0, 0.2);
        Assert.InRange(pointer, 0, 0.2);
    });

    private static void Report(string line)
    {
        if (Environment.GetEnvironmentVariable("TEMOTO_SHOTS") is { } folder)
            File.AppendAllText(Path.Combine(folder, "steady.txt"), line);
    }

    [Fact]
    public Task The_view_comes_to_rest_on_the_mouse() => Run(async s =>
    {
        using var bitmap = new SkiaSharp.SKBitmap(90, 80);
        var image = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 50).ToArray();
        s.Deck.SetStatus("DESK", true, Viewing.Placed);
        s.Settings.ShowView = true;
        await s.Frames(500);
        var asked = s.Sent.OfType<Message.Watch>().Last();
        Assert.Equal(Viewing.Placed, asked.How);
        s.Deck.ShowView(new(asked.Width, asked.Height, image, (100, 100)));
        await s.Frames(50);
        s.Deck.ShowView(new(asked.Width, asked.Height, image, (140, 100)));
        await s.Frames(30);
        Assert.InRange(s.Deck.Sight!.Value.Shown.Center.X, 100.5, 139);
        await s.Frames(1500);
        Assert.Equal(140, s.Deck.Sight!.Value.Shown.Center.X, 0.01);
    });

    [Fact]
    public Task Presses_light_up_smoothly_and_fade() => Run(async s =>
    {
        foreach (var id in new[] { "left", "key4.3", "settings" })
        {
            s.Deck.TapLight(id);
            List<(double Heat, double Scale)> frames = [];
            for (var i = 0; i < 40; i++)
            {
                s.Deck.PressFrame(16);
                frames.Add(s.Deck.Press(id));
            }
            Assert.InRange(frames[0].Heat, 0.2, 0.6);
            Assert.InRange(frames.Max(f => f.Heat), 0.9, 1);
            Assert.True(frames.Max(f => f.Scale) > 1.02);
            Assert.InRange(frames[^1].Heat, 0, 0.05);
            await s.Frames(900);
            Assert.Equal((0, 1), s.Deck.Press(id));
        }
        s.Window.MouseDown(s.Find("left"), MouseButton.Left);
        await s.Frames(40);
        await s.Shot("press-early");
        await s.Frames(500);
        Assert.Equal(1, s.Deck.Press("left").Heat);
        Assert.True(s.Deck.Press("left").Scale > 1.02);
        await s.Shot("press-held");
        s.Window.MouseUp(s.Find("left"), MouseButton.Left);
        await s.Tap("key5.2"); // Ctrl stays lit a little, for the next key
        await s.Frames(700);
        Assert.Equal(0.45, s.Deck.Press("key5.2").Heat);
        s.Window.MouseDown(s.Find("pad") + new Point(-60, 40), MouseButton.Left);
        await s.Frames(200);
        await s.Frames(300);
        Assert.Equal(new Vector(-60, 40), s.Deck.SightAt);
        s.Window.MouseMove(s.Find("pad") + new Point(-90, 80));
        await s.Frames(400);
        Assert.Equal(new Vector(-90, 80), s.Deck.SightAt);
        await s.Shot("pad-touched");
        s.Window.MouseUp(s.Find("pad") + new Point(-90, 80), MouseButton.Left);
        await s.Frames(1700);
        Assert.Equal(default, s.Deck.SightAt); // and home again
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

    [Theory, InlineData(BackdropKind.Gradient, "Grape"), InlineData(BackdropKind.Bokeh, "Ocean"), InlineData(BackdropKind.Aurora, "Polar"), InlineData(BackdropKind.Temoto, "Temoto")]
    public Task Backgrounds(BackdropKind kind, string theme) => Run(async s =>
    {
        s.Settings.AnimateBackdrop = true;
        s.Deck.SetStatus("DESK", true);
        (s.Settings.Theme, s.Settings.Backdrop) = (theme, kind);
        await s.Tap("key4.4");
        await s.Frames(600);
        s.Window.MouseDown(s.Find("pad"), MouseButton.Left);
        await s.Frames(250);
        await s.Shot($"{kind}-dark");
        s.Settings.Transparency = 1;
        s.Deck.IsVisible = false;
        await s.Frames(300);
        await s.Shot($"{kind}-alone");
        if (kind != BackdropKind.Temoto)
        {
            // It reaches every quarter of the window, not just the first.
            using var file = new MemoryStream();
            s.Window.CaptureRenderedFrame()!.Save(file);
            using var shot = SkiaSharp.SKBitmap.Decode(file.ToArray());
            foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
            {
                var colors = Enumerable.Range(0, 2000).Select(i => shot.GetPixel((x * shot.Width + i % 40 * shot.Width / 40) / 2, (y * shot.Height + i / 40 * shot.Height / 50) / 2)).Distinct().Count();
                Assert.True(colors > 15, $"{colors} colors at {x}, {y}");
            }
        }
        var snakes = s.Window.GetVisualDescendants().OfType<Backdrop>().Single().Snakes.ToList();
        for (var i = 0; i < 5000 && snakes.Count > 0 && !snakes.Any(n => n.Box is { IsBox: true, For: > 0.6 }); i++)
            snakes.ForEach(n => n.Advance(0.05));
        await s.Shot($"{kind}-box");
        s.Deck.IsVisible = true;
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
