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

        s.Settings.Landscape = s.Settings.Landscape with { ShowTyped = false }; // over the top row of keys instead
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

    private static Button ButtonOn(Screen s, Func<Button, bool> which) => s.Window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && which(b));

    private static void Click(Screen s, Visual on)
    {
        var at = on.TranslatePoint(on.Bounds.WithX(0).WithY(0).Center, s.Window)!.Value;
        s.Window.MouseDown(at, MouseButton.Left);
        s.Window.MouseUp(at, MouseButton.Left);
    }

    [Theory, InlineData(0), InlineData(90)]
    public Task Profiles_are_added_named_used_and_reordered_on_their_page(int angle) => Run(async s =>
    {
        s.Platform.Hold(angle);
        await s.Frames(600);
        string All() => string.Join(' ', s.Settings.Profiles.Select((p, i) => i == s.Settings.ActiveProfile ? $"[{p.Name}]" : p.Name));
        async Task Press(string text)
        {
            var button = ButtonOn(s, b => b.Content is string c && c == text);
            button.BringIntoView();
            await s.Frames(60);
            Click(s, button);
            await s.Frames(60);
        }
        await s.Tap("profiles");
        Assert.True(s.Model.IsSettingsOpen);
        Assert.Equal("Profiles", s.Model.PageTitle);
        await s.Frames(400);
        var isLying = angle != 0;
        if (isLying)
            s.Platform.WindowTurned = to => (s.Window.Width, s.Window.Height) = to == 0 ? (411, 890) : (890, 411);
        async Task Name(string text)
        {
            await s.Frames(150);
            Assert.True(s.Model.IsTyping);
            Assert.Equal(angle, s.Platform.WindowAngle); // turned for the keyboard, with the page upright in it
            var box = s.Window.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.True(box.IsFocused);
            await s.Shot($"naming-{angle}");
            s.Window.KeyTextInput(text); // over what was there, which is selected
            s.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await s.Frames(150);
            Assert.False(s.Model.IsTyping);
            Assert.Equal(0, s.Platform.WindowAngle);
        }
        await Press("New profile"); // which asks for its name
        Assert.Equal("New profile", s.Model.PageTitle);
        await Name("Sofa 2");
        Assert.Equal("Default [Sofa 2]", All());
        Assert.True(s.Deck.IsEditing); // then what's to be in it
        Assert.False(s.Model.IsSettingsOpen);
        await s.Frames(500);
        await s.Tap("done");
        Assert.False(s.Deck.IsEditing);
        await s.Frames(500);
        await s.Tap("profiles");
        await s.Frames(400);
        await Press("New profile");
        await s.Frames(150);
        await Press("Cancel");
        await s.Frames(150);
        Assert.Equal("Default [Sofa 2]", All());
        async Task Menu(int index, string does)
        {
            Click(s, s.Window.GetVisualDescendants().OfType<Button>().Last(b => b.DataContext is ProfileRow row && row.Index == index && b.Content is Avalonia.Controls.Shapes.Path));
            await s.Frames(60);
            await Press(does);
        }
        await Menu(1, "Duplicate");
        await Name("Sofa 2"); // taken
        Assert.Equal("Default Sofa 2 [Sofa 3]", All());
        Assert.True(s.Model.IsSettingsOpen);

        Click(s, ButtonOn(s, b => b.DataContext is ProfileRow { Index: 0 }));
        await s.Frames(60);
        Assert.Equal("[Default] Sofa 2 Sofa 3", All());
        Click(s, s.Window.GetVisualDescendants().OfType<Button>().Last(b => b.DataContext is ProfileRow { Index: 1 } && b.Content is Avalonia.Controls.Shapes.Path));
        await s.Frames(60);
        await s.Shot($"profiles-{angle}");
        await Press("Delete");
        Assert.Equal(3, s.Settings.Profiles.Count); // once more to be sure
        await Press("Tap again");
        Assert.Equal("[Default] Sofa 3", All());

        // The first by its grip to the bottom, on a page that may lie on its side.
        await Menu(0, "Duplicate");
        await Name("Default 2");
        Assert.Equal("Default [Default 2] Sofa 3", All());
        s.Window.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Page").Offset = default;
        await s.Frames(100);
        var grip = s.Window.GetVisualDescendants().OfType<Border>().First(b => Equals(b.Tag, "grip"));
        Point Down(double by) => grip.TranslatePoint(new Point(24, 28 + by), s.Window)!.Value;
        var way = Enumerable.Range(0, 16).Select(i => Down(i * 10)).ToList();
        s.Window.MouseDown(way[0], MouseButton.Left);
        foreach (var at in way)
        {
            s.Window.MouseMove(at);
            await s.Frames(16);
        }
        await s.Shot($"profiles-dragging-{angle}");
        Assert.Equal("Default [Default 2] Sofa 3", All()); // not until it's let go
        s.Window.MouseUp(way[^1], MouseButton.Left);
        Assert.Equal("[Default 2] Sofa 3 Default", All());
        await s.Frames(60);
        await Press("Sizes and more");
        Assert.Equal((SettingsPage.Layout, angle == 0 ? 0 : 1), (s.Model.Page, s.Model.EditedSide));
        await s.Frames(400);
        await s.Shot($"layout-{angle}");
    });

    [Theory, InlineData(0), InlineData(90)]
    public Task Containers_are_removed_added_and_dragged_by_any_part_while_editing(int angle) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Deck.SetStatus("DESK", true, Viewing.None, hasApps: true);
        await s.Frames(500);
        LayoutSide Side() => angle == 0 ? s.Settings.Portrait : s.Settings.Landscape;
        Assert.Null(s.Deck.Find("handle.Buttons"));
        await s.Tap("swap", hold: 600);
        Assert.True(s.Deck.IsEditing);
        await s.Frames(500);
        s.Sent.Clear();
        Assert.Null(s.Deck.Find("settings"));
        await s.Tap("key4.0");
        await s.Tap("left");
        Assert.Empty(s.Sent); // nothing works meanwhile
        await s.Tap("remove.Wheel");
        Assert.False(Side().Shows(DeckGroup.Wheel));
        Assert.True((angle == 0 ? s.Settings.Landscape : s.Settings.Portrait).Shows(DeckGroup.Wheel));
        await s.Frames(500);
        await s.Tap("add.Apps");
        await s.Frames(500);
        Assert.Contains(new Message.WatchApps(true), s.Sent);
        await s.Tap("remove.Keyboard");
        await s.Frames(500);
        await s.Shot($"editing-{angle}");
        await s.Tap("add.Wheel");
        await s.Tap("add.Keyboard");
        await s.Frames(500);
        await s.Shot($"editing-all-{angle}");
        Assert.All(Enum.GetValues<DeckGroup>().Where(g => g is not (DeckGroup.Shortcuts or DeckGroup.Volume)), g => Assert.True(Side().Shows(g)));

        // By its middle: it stays under the finger, and goes where it's let go.
        var before = Side().Arrangement;
        var (from, to) = (s.Find("card.Pad"), s.Find("card.Keyboard"));
        s.Window.MouseDown(from, MouseButton.Left);
        for (var i = 1; i <= 20; i++)
        {
            s.Window.MouseMove(from + (to - from) * i / 20 * 1.3);
            await s.Frames(16);
        }
        await s.Shot($"editing-drag-{angle}");
        s.Window.MouseUp(from + (to - from) * 1.3, MouseButton.Left);
        Assert.NotEqual(before, Side().Arrangement);
        await s.Frames(500);

        foreach (var group in new[] { "Keyboard", "Pad", "Buttons", "Wheel" })
        {
            await s.Tap($"remove.{group}");
            await s.Frames(400);
        }
        Assert.Null(s.Deck.Find("remove.Apps")); // the last one stays
        await s.Shot($"editing-one-{angle}");
        await s.Tap("add.Pad");
        await s.Tap("done");
        await s.Frames(500);
        Assert.NotNull(s.Deck.Find("settings"));
        await s.Tap("pad");
        await s.Frames(400);
        Assert.Contains(s.Sent, m => m is Message.Button);
    });

    [Theory, InlineData(0, false), InlineData(90, false), InlineData(0, true), InlineData(90, true)]
    public Task Apps_switch_list_their_windows_and_scroll(int angle, bool isUpright) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Settings.Portrait = s.Settings.Portrait with { Arrangement = isUpright ? "Pad,Apps|Buttons,Wheel|Keyboard" : "Pad,Wheel|Buttons|Apps|Keyboard" };
        s.Settings.Landscape = s.Settings.Landscape with { Arrangement = isUpright ? "Keyboard|Pad,Buttons|Apps|Wheel" : "Keyboard,Apps|Pad,Buttons|Wheel" };
        await s.Frames(500);
        await s.Shot($"apps-none-{angle}-{isUpright}");
        s.Deck.SetStatus("DESK", true, Viewing.None, hasApps: true);
        Assert.Equal([new Message.WatchApps(true)], s.Sent);
        static Message.App App(int id, params string[] titles) => new((ushort)id, $"App {id}", (uint)(id * 100 + 1), [.. titles.Select((t, i) => new Message.AppWindow((uint)(id * 100 + 1 + i), t))]);
        s.Deck.ShowApps(new Message.Apps(101, [App(1, "Inbox"), App(2, "Notes on a rather long subject that can't all fit in here", "Plan", "Budget 2027"), App(3, "Music")]));
        foreach (var id in new ushort[] { 1, 2 })
        {
            using var icon = new SkiaSharp.SKBitmap(96, 96);
            icon.Erase(id == 1 ? SkiaSharp.SKColors.Teal : SkiaSharp.SKColors.Goldenrod);
            s.Deck.ShowApps(new Message.AppIcon(id, icon.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray()));
        }
        await s.Frames(100);
        s.Sent.Clear();
        Point Along(double by) => s.Find("apps") + (isUpright ^ angle == 90 ? new Point(angle == 90 ? -by * (isUpright ? 1 : 0) : 0, by) : angle == 90 ? new Point(-by, 0) : new Point(by, 0));
        async Task Tap(double by)
        {
            s.Window.MouseDown(Along(by), MouseButton.Left);
            await s.Frames(30);
            s.Window.MouseUp(Along(by), MouseButton.Left);
            await s.Frames(30);
        }
        uint[] Shown() => [.. s.Sent.OfType<Message.ShowWindow>().Select(m => m.Window)];
        await Tap(-48); // in front already, and has no other window: to be minimized
        await Tap(0);
        await Tap(0);
        await Tap(0);
        await Tap(0);
        await Tap(48);
        await Tap(100); // past the last
        Assert.Equal([101u, 201u, 202u, 203u, 201u, 301u], Shown());

        s.Sent.Clear();
        s.Window.MouseDown(Along(0), MouseButton.Left);
        await s.Frames(420);
        var towards = angle == 0 ? isUpright ? new Vector(-150, 0) : new Vector(0, -90) : isUpright ? new Vector(0, -150) : new Vector(90, 0);
        for (var i = 1; i <= 10; i++)
            s.Window.MouseMove(Along(0) + towards * i / 10);
        await s.Frames(150);
        await s.Shot($"apps-listed-{angle}-{isUpright}");
        s.Window.MouseUp(Along(0) + towards, MouseButton.Left);
        Assert.Single(Shown());
        s.Window.MouseDown(Along(0), MouseButton.Left); // held and let go where it was
        await s.Frames(420);
        s.Window.MouseUp(Along(0), MouseButton.Left);
        Assert.Single(Shown());

        // More than fit.
        s.Sent.Clear();
        s.Deck.ShowApps(new Message.Apps(0, [.. Enumerable.Range(1, 30).Select(i => App(i, "One", "Two"))]));
        await s.Frames(60);
        await s.Shot($"apps-many-{angle}-{isUpright}");
        s.Window.MouseDown(Along(60), MouseButton.Left);
        for (var i = 60; i >= -60; i -= 10)
        {
            s.Window.MouseMove(Along(i));
            await s.Frames(16);
        }
        await s.Frames(100); // at rest, so it doesn't glide on
        s.Window.MouseUp(Along(-60), MouseButton.Left);
        Assert.Empty(Shown());
        await Tap(0);
        var first = Assert.Single(Shown()) / 100;
        await s.Shot($"apps-scrolled-{angle}-{isUpright}");
        Assert.InRange(first, 4u, 12u);

        // Nothing's sent while the settings cover it, or it's not in the layout.
        s.Sent.Clear();
        s.Model.ShowSettings(false);
        s.Model.GoBack();
        Assert.Equal([new Message.WatchApps(false), new Message.WatchApps(true)], s.Sent);
        s.Settings.Portrait = s.Settings.Portrait.Showing(DeckGroup.Apps, false);
        s.Settings.Landscape = s.Settings.Landscape.Showing(DeckGroup.Apps, false);
        Assert.Equal(new Message.WatchApps(false), s.Sent[^1]);
        s.Deck.SetStatus("DESK", true); // an earlier PC, which would hang up
        s.Settings.Portrait = s.Settings.Portrait.Showing(DeckGroup.Apps, true);
        s.Settings.Landscape = s.Settings.Landscape.Showing(DeckGroup.Apps, true);
        Assert.Equal(3, s.Sent.Count);
        await s.Frames(100);
        await s.Shot($"apps-old-{angle}-{isUpright}");
    });

    [Theory, InlineData(0, false), InlineData(90, false), InlineData(90, true)]
    public Task The_clipboard_history_takes_the_keyboards_place(int angle, bool isSplit) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Settings.Landscape = s.Settings.Landscape with { SplitKeyboard = isSplit };
        var name = $"{angle}-{isSplit}";
        var copied = new List<string>();
        s.Deck.CopyRequested += copied.Add;
        await s.Frames(500);
        await s.Tap("clipboard");
        await s.Frames(400);
        await s.Shot($"clips-none-{name}");
        Assert.Equal(isSplit, s.Deck.Find(isSplit ? "key4.9" : "key4.0") is not null);
        s.Deck.SetStatus("DESK", true); // an earlier PC, which would hang up
        Assert.Empty(s.Sent);
        s.Deck.SetStatus("DESK", true, Viewing.None, hasApps: true, hasClips: true);
        Assert.Equal([new Message.WatchClips(true, true)], s.Sent);
        s.Deck.ShowClips(new Message.Clips(ClipsState.HistoryOff, []));
        await s.Frames(60);
        await s.Shot($"clips-off-{name}");
        s.Deck.ShowClips(new Message.Clips(ClipsState.Ready, [Message.Clip.Of(1, "hello there"), new(2, true, "", false),
            .. Enumerable.Range(3, 20).Select(i => Message.Clip.Of((ushort)i, $"Number {i}\n" + string.Concat(Enumerable.Repeat("which goes on ", i))))]));
        using (var picture = new SkiaSharp.SKBitmap(300, 120))
        {
            picture.Erase(SkiaSharp.SKColors.Teal);
            s.Deck.ShowClips(new Message.ClipPicture(2, picture.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80).ToArray()));
        }
        await s.Frames(100);
        await s.Shot($"clips-{name}");

        // From the list's middle, up along the page.
        Point Up(double by) => s.Find("clips") + (angle == 0 ? new Point(0, -by) : new Point(by, 0));
        async Task Touch(double from, double to, int hold = 30)
        {
            s.Window.MouseDown(Up(from), MouseButton.Left);
            await s.Frames(hold);
            for (var i = 1; i <= 8 && from != to; i++)
            {
                s.Window.MouseMove(Up(from + (to - from) * i / 8));
                await s.Frames(16);
            }
            await s.Frames(from == to ? 0 : 100); // at rest, so it doesn't glide on
            s.Window.MouseUp(Up(to), MouseButton.Left);
            await s.Frames(30);
        }
        s.Sent.Clear();
        await Touch(-60, 60);
        Assert.Empty(s.Sent); // it only scrolled
        await s.Shot($"clips-scrolled-{name}");

        await Touch(0, 0, hold: 450);
        var asked = Assert.IsType<Message.ReadClip>(Assert.Single(s.Sent)).Id;
        s.Deck.ShowClips(new Message.ClipText(asked, ClipPart.More, "one "));
        s.Deck.ShowClips(new Message.ClipText((ushort)(asked + 1), ClipPart.Last, "another's"));
        await s.Frames(30);
        Assert.Empty(copied);
        s.Deck.ShowClips(new Message.ClipText(asked, ClipPart.Last, "two"));
        await s.Frames(60);
        Assert.Equal(["one two"], copied);
        await s.Shot($"clips-copied-{name}");
        await Touch(-60, 200); // on, and back to the top
        for (var i = 0; i < 4; i++)
            await Touch(60, -100);

        s.Sent.Clear();
        s.Deck.ShowClips(new Message.Clips(ClipsState.Ready, [Message.Clip.Of(1, "hello there")]));
        await s.Frames(30);
        var top = 0.0;
        while (s.Sent.Count == 0 && top < 170) // the first is near the top, however tall the list is
            await Touch(top += 25, top);
        Assert.Equal([new Message.PasteClip(1), new Message.WatchClips(false)], s.Sent);
        Assert.Equal("hello there", s.Deck.Typed.Text);
        Assert.False(s.Deck.HasClipsOpen);
        await s.Frames(400);
        Assert.NotNull(s.Deck.Find("key4.0"));

        // Not while something covers it, nor while editing.
        await s.Tap("clipboard");
        s.Model.ShowSettings(false);
        Assert.Equal(new Message.WatchClips(false), s.Sent[^1]);
        s.Model.GoBack();
        Assert.Equal(new Message.WatchClips(true, true), s.Sent[^1]);
        s.Deck.Edit();
        Assert.Equal(new Message.WatchClips(false), s.Sent[^1]);
        s.Deck.EndEdit();
        await s.Tap("clipboard");
        Assert.Equal(new Message.WatchClips(false), s.Sent[^1]);
    });

    [Theory, InlineData(0, false), InlineData(90, false), InlineData(90, true)]
    public Task A_radial_keyboard_types_from_two_circles(int angle, bool isSplit) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Model.EditedSide = angle == 0 ? 0 : 1;
        s.Model.SideRadialKeyboard = true;
        s.Model.SideSplitKeyboard = isSplit;
        var name = $"{angle}-{isSplit}";
        s.Deck.SetStatus("DESK", true);
        await s.Frames(500);
        await s.Shot($"radial-{name}");
        foreach (var key in new[] { "inner1.5", "inner0.0", "outer1.0", "space0", "below0.1", "outer0.1", "inner1.2", "space1", "outer1.3" })
            await s.Tap(key);
        await s.Tap("inner0.0", hold: 450);
        await s.Frames(300);
        Assert.Equal(["h", "e", "y", " ", "W", "o", " ", ".", "3"], s.Sent.OfType<Message.Text>().Select(t => t.Value));
        await s.Shot($"radial-typed-{name}");

        // Slid onto the one that was meant.
        s.Sent.Clear();
        var (from, to) = (s.Find("inner0.1"), s.Find("inner0.2"));
        s.Window.MouseDown(from, MouseButton.Left);
        await SlideTo(s, from, to);
        s.Window.MouseUp(to, MouseButton.Left);
        Assert.Equal([new Message.Text("t")], s.Sent);

        // Space, in the middle, still moves the caret.
        s.Sent.Clear();
        var space = s.Find("space1");
        s.Window.MouseDown(space, MouseButton.Left);
        await SlideTo(s, space, space - (angle == 0 ? new Point(60, 0) : new Point(0, 60)));
        s.Window.MouseUp(space - (angle == 0 ? new Point(60, 0) : new Point(0, 60)), MouseButton.Left);
        Assert.NotEmpty(s.Sent);
        Assert.All(s.Sent, m => Assert.Equal(PcKey.Left, Assert.IsType<Message.Key>(m).Which));

        // And Backspace opens its slider.
        s.Sent.Clear();
        var backspace = s.Find("below1.1");
        var left = angle == 0 ? new Point(60, 0) : new Point(0, 60);
        s.Window.MouseDown(backspace, MouseButton.Left);
        await s.Frames(450);
        await SlideTo(s, backspace, backspace - left);
        await s.Frames(100);
        Assert.True(s.Deck.Sliding!.Value.Words > 0);
        await s.Shot($"radial-slide-{name}");
        s.Window.MouseUp(backspace - left, MouseButton.Left);
        await s.Frames(60);
        Assert.Equal(1, Backspaces(s));

        await s.Tap("below0.0");
        await s.Frames(300);
        await s.Shot($"radial-symbols-{name}");
        s.Sent.Clear();
        await s.Tap("inner0.0");
        Assert.Equal([new Message.Text("1")], s.Sent);
        await s.Tap("below0.1");
        await s.Frames(300);
        await s.Shot($"radial-more-{name}");
        await s.Tap("above10.0"); // Fn
        await s.Frames(300);
        await s.Shot($"radial-function-{name}");
        await s.Tap("above10.0");
        await s.Tap("inner1.1");
        Assert.Equal(new Message.Text("i"), s.Sent[^1]);
        s.Model.SideNumberRow = true;
        await s.Frames(500);
        await s.Shot($"radial-numbers-{name}");
        await s.Tap("above11.4");
        Assert.Equal(new Message.Text("0"), s.Sent[^1]);
    });

    [Fact]
    public Task A_split_keyboard_types_from_both_ends_in_landscape_only() => Run(async s =>
    {
        s.Settings.Portrait = s.Settings.Portrait with { SplitKeyboard = true }; // which has no switch for it
        await s.Frames(400);
        Assert.Null(s.Deck.Find("card.Keyboard.2"));
        s.Settings.Portrait = s.Settings.Portrait with { SplitKeyboard = false };

        s.Platform.Hold(90);
        await s.Frames(400);
        var together = s.Find("key4.9");
        s.Model.ShowSettings(false);
        s.Model.OpenPageCommand.Execute(SettingsPage.Layout);
        s.Model.EditedSide = 0;
        Assert.False(s.Model.SideCanSplit);
        s.Model.EditedSide = 1;
        Assert.True(s.Model.SideCanSplit);
        s.Model.SideSplitKeyboard = true;
        await s.Frames(200);
        await s.Shot("split-settings");
        s.Model.CloseSettingsCommand.Execute(null);
        await s.Frames(500);
        Assert.NotEqual(together, s.Find("key4.9"));
        Assert.True(s.Find("key4.4").Y < s.Find("pad").Y && s.Find("pad").Y < s.Find("key4.5").Y); // turned, so down is along
        await s.Shot("split");

        await TypeTestQ(s); // the left's space
        foreach (var key in new[] { "key1.space", "key4.9", "key3.8", "key1.3" })
            await s.Tap(key);
        Assert.Equal([" ", "p", "l", "."], s.Sent.OfType<Message.Text>().Select(m => m.Value));
        await s.Frames(300);
        await s.Shot("split-typed");

        // Backspace's slider keeps to its half.
        s.Sent.Clear();
        var backspace = s.Find("key2.8");
        s.Window.MouseDown(backspace, MouseButton.Left);
        await s.Frames(450);
        await SlideTo(s, backspace, backspace - new Point(0, 40));
        await s.Frames(100);
        Assert.InRange(s.Deck.Sliding!.Value.Words, 1, 3);
        await s.Shot("split-slide");
        s.Window.MouseUp(backspace - new Point(0, 40), MouseButton.Left);
        await s.Frames(60);
        Assert.Equal(1, Backspaces(s));

        // Each half and the typed text can be moved by themselves, and the arrangement for when it's together stays.
        await s.Frames(400);
        await s.Tap("swap", hold: 600);
        Assert.True(s.Deck.IsEditing);
        await s.Frames(500);
        await s.Shot("split-editing");
        async Task<string?> Move(string id, Func<Point> where, string shot)
        {
            var (from, to) = (s.Find(id), where());
            s.Window.MouseDown(from, MouseButton.Left);
            await SlideTo(s, from, to);
            await s.Frames(100);
            await s.Shot(shot);
            s.Window.MouseUp(to, MouseButton.Left);
            await s.Frames(500);
            return s.Settings.Landscape.SplitArrangement;
        }
        // Canvas (x, y) is at window (411 - y, x).
        Assert.Equal("Keyboard|Typed,Pad,Buttons|KeyboardRight|Wheel", await Move("handle.Keyboard.2", () => s.Find("handle.Keyboard.2") - new Point(0, 90), "split-drag"));
        Assert.Equal("Typed,Keyboard|Pad,Buttons|KeyboardRight|Wheel", await Move("handle.Typed", () => new(s.Find("handle.Typed").X, s.Find("handle.Keyboard").Y), "split-drag-typed"));
        await s.Shot("split-moved");
        await Move("handle.Keyboard", () => new(s.Find("handle.Keyboard").X, 890 - 100), "split-drag-left");
        Assert.True(s.Find("card.Keyboard").Y > s.Find("card.Pad").Y);
        await s.Shot("split-moved-left");
        Assert.Null(s.Settings.Landscape.Arrangement);
        await s.Tap("remove.Typed");
        await s.Frames(400);
        Assert.False(s.Settings.Landscape.ShowTyped);
        await s.Shot("split-no-text");
        await s.Tap("add.Typed");
        await s.Frames(400);
        Assert.NotNull(s.Deck.Find("card.Typed"));
        s.Settings.Landscape = s.Settings.Landscape with { SplitArrangement = null };
        await s.Frames(500);
        await s.Tap("add.Apps");
        await s.Frames(500);
        await s.Shot("split-apps");
        foreach (var group in new[] { "Pad", "Apps", "Buttons" })
        {
            await s.Tap($"remove.{group}");
            await s.Frames(400);
        }
        await s.Shot("split-wheel");
        await s.Tap("remove.Wheel");
        await s.Frames(400);
        await s.Shot("split-alone");
        Assert.Null(s.Deck.Find("remove.Keyboard"));
        await s.Tap("add.Pad");
        await s.Frames(300);
        await s.Tap("remove.Keyboard.2"); // both go
        await s.Frames(400);
        Assert.Null(s.Deck.Find("card.Keyboard"));
        Assert.False(s.Settings.Landscape.Shows(DeckGroup.Keyboard));
        Assert.True(s.Settings.Portrait.Shows(DeckGroup.Keyboard));
    });

    [Fact]
    public Task Beside_a_radial_keyboard_things_only_go_where_they_are_shown() => Run(async s =>
    {
        s.Settings.Landscape = s.Settings.Landscape with { SplitKeyboard = true, RadialKeyboard = true };
        s.Platform.Hold(90);
        s.Deck.Edit();
        await s.Frames(600);
        // Canvas (x, y) is at window (411 - y, x).
        async Task Move(string id, Func<Point> where)
        {
            var (from, to) = (s.Find(id), where());
            s.Window.MouseDown(from, MouseButton.Left);
            await SlideTo(s, from, to);
            await s.Frames(100);
            s.Window.MouseUp(to, MouseButton.Left);
            await s.Frames(500);
        }
        await Move("card.Wheel", () => s.Find("handle.Keyboard.2") - new Point(40, 0) + (s.Find("card.Wheel") - s.Find("handle.Wheel")));
        Assert.DoesNotContain(s.Settings.Landscape.SplitArrangement?.Split('|') ?? [], l => l.Contains("Wheel") && l.Contains("Keyboard"));
        Assert.NotNull(s.Settings.Landscape.SplitArrangement);
        var wheel = s.Find("card.Wheel").Y - s.Find("card.Keyboard.2").Y;
        await Move("handle.Typed", () => new(s.Find("handle.Typed").X, s.Find("handle.Keyboard").Y));
        Assert.StartsWith("Typed,Keyboard|", s.Settings.Landscape.SplitArrangement);
        Assert.Equal(wheel, s.Find("card.Wheel").Y - s.Find("card.Keyboard.2").Y, 1.0); // which hasn't jumped to the pad
        await s.Shot("split-radial-typed");
    });

    [Fact]
    public Task Holding_the_profiles_button_and_sliding_switches() => Run(async s =>
    {
        s.Deck.SetStatus("DESK", true);
        var button = s.Find("profiles");
        async Task Slide(double by, string shot = "")
        {
            s.Window.MouseDown(button, MouseButton.Left);
            await s.Frames(420);
            await SlideTo(s, button, button + new Point(by, 0));
            await s.Frames(220);
            if (shot != "")
                await s.Shot(shot);
            s.Window.MouseUp(button + new Point(by, 0), MouseButton.Left);
        }
        await Slide(60, "switcher-one"); // nothing else to go to
        Assert.Equal(0, s.Settings.ActiveProfile);
        Assert.False(s.Model.IsSettingsOpen); // and holding isn't a tap

        s.Settings.CopyProfile(0);
        s.Settings.RenameProfile(1, "Couch");
        s.Settings.Portrait = s.Settings.Portrait.Showing(DeckGroup.Keyboard, false);
        await s.Frames(500);
        await s.Shot("no-keyboard");
        Assert.Null(s.Deck.Find("key4.0"));
        s.Settings.CopyProfile(1);
        s.Settings.RenameProfile(2, "Presentation mode");
        s.Settings.Portrait = new LayoutSide().Showing(DeckGroup.Pad, false).Showing(DeckGroup.Wheel, false);
        await s.Frames(500);
        await s.Shot("no-pad");

        await Slide(20); // not far enough
        Assert.Equal(2, s.Settings.ActiveProfile);
        await Slide(60, "switcher"); // round to the first
        Assert.Equal(0, s.Settings.ActiveProfile);
        await s.Frames(120);
        await s.Shot("switching");
        await s.Frames(500);
        Assert.NotNull(s.Deck.Find("pad"));
        await s.Tap("key4.0"); // everything's where it looks
        Assert.Equal("q", s.Sent.OfType<Message.Text>().Last().Value);
        await Slide(-60);
        Assert.Equal(2, s.Settings.ActiveProfile);
        await s.Frames(500);

        // Moving things goes into this one alone.
        var before = s.Settings.Profiles[0];
        await s.Tap("swap");
        await s.Tap("swap");
        Assert.NotNull(s.Settings.Portrait.Arrangement);
        Assert.Equal(before, s.Settings.Profiles[0]);

        // Straight off it, without waiting; and an interruption switches nothing.
        s.Window.MouseDown(button, MouseButton.Left);
        await SlideTo(s, button, button + new Point(70, 0));
        Assert.Equal(1, s.Deck.SwitchingTo);
        s.Model.ShowSettings(false);
        s.Window.MouseUp(button + new Point(70, 0), MouseButton.Left);
        Assert.Equal(2, s.Settings.ActiveProfile);
    });

    [Fact]
    public Task Swapping_takes_two_taps() => Run(async s =>
    {
        await s.Tap("swap");
        Assert.Null(s.Settings.Portrait.Arrangement);
        await s.Shot("swap-armed");
        await s.Tap("swap");
        Assert.Equal("Keyboard|Pad,Wheel|Buttons", s.Settings.Portrait.Arrangement);
        Assert.Null(s.Settings.Landscape.Arrangement);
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
        Assert.Null(s.Settings.Portrait.Arrangement);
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
        s.Model.ShowSettings(atPc: false);
        s.Model.OpenPageCommand.Execute(SettingsPage.Layout);
        s.Platform.Hold(angle);
        await s.Frames(600);
        var page = s.Window.GetVisualDescendants().OfType<SettingsView>().Single().GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Page");
        Assert.Equal(0, page.Offset.Y); // turning alone leaves it where it was
        // Upward as the person sees it, starting on a button, which mustn't then be pressed.
        var button = page.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content is "Add, remove or move containers");
        Point At(double up) => button.TranslatePoint(new Point(40, 20 - up), s.Window)!.Value;
        var points = Enumerable.Range(0, 20).Select(i => At(i * 10)).ToList(); // before it scrolls away
        s.Window.MouseDown(points[0], MouseButton.Left);
        points.ForEach(p => s.Window.MouseMove(p));
        await s.Frames(100); // resting before it lifts, so it doesn't glide on
        s.Window.MouseUp(points[^1], MouseButton.Left);
        Assert.InRange(page.Offset.Y, 150, 200);
        Assert.True(s.Model.IsSettingsOpen);
        Assert.False(s.Deck.IsEditing);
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
        s.Deck.Edit();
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
        Assert.Null(s.Settings.Landscape.Arrangement); // not until it's let go
        s.Window.MouseUp(to, MouseButton.Left);
        Assert.Equal("Buttons|Keyboard|Pad|Wheel", s.Settings.Landscape.Arrangement);
        Assert.Null(s.Settings.Portrait.Arrangement);
        await s.Frames(500);
        await s.Shot("landscape-three-columns");
        s.Settings.Landscape = s.Settings.Landscape with { Arrangement = "Buttons,Keyboard|Pad,Wheel" };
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
        s.Settings.Portrait = s.Settings.Portrait with { Arrangement = "Wheel|Buttons,Keyboard|Pad" };
        await s.Frames(500);
        var right = s.Find("scroll") + new Point(130, 0);
        s.Window.MouseDown(right, MouseButton.Left);
        await s.Frames(400);
        await s.Shot("wheel-lying");
        s.Window.MouseUp(right, MouseButton.Left);
        Assert.NotEmpty(s.Sent);
        Assert.All(s.Sent, m => Assert.True(Assert.IsType<Message.Wheel>(m).Dy < 0)); // down
        s.Settings.Portrait = s.Settings.Portrait with { Arrangement = "Pad,Buttons|Keyboard,Wheel" };
        await s.Frames(500);
        await s.Shot("portrait-beside");
        s.Platform.Hold(90);
        s.Settings.Landscape = s.Settings.Landscape with { Arrangement = "Keyboard,Wheel|Buttons,Pad" };
        await s.Frames(600);
        await s.Shot("landscape-stacked");
    });

    [Fact]
    public Task Dragging_the_wheel_beside_the_keyboard() => Run(async s =>
    {
        s.Deck.Edit();
        await s.Frames(500);
        var from = s.Find("card.Wheel"); // by its middle, as the × is over much of so narrow a one's handle
        var to = s.Find("handle.Keyboard") - new Point(170, 0) + (from - s.Find("handle.Wheel"));
        s.Window.MouseDown(from, MouseButton.Left);
        for (var i = 1; i <= 10; i++)
        {
            s.Window.MouseMove(from + (to - from) * (i / 10.0));
            await s.Frames(25);
        }
        s.Window.MouseUp(to, MouseButton.Left);
        Assert.Equal("Pad|Buttons|Wheel,Keyboard", s.Settings.Portrait.Arrangement);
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

    [Fact]
    public Task Every_icon_can_be_drawn() => Run(s =>
    {
        Assert.All(MaterialIcons.All, icon =>
        {
            var bounds = icon.Shape.Bounds;
            Assert.True(bounds.Width > 1 && bounds.Height > 1 && new Rect(-3, -3, 30, 30).Contains(bounds), $"{icon.Name} {bounds}");
        });
        return Task.CompletedTask;
    });

    [Theory, InlineData(0, false, false), InlineData(90, false, false), InlineData(90, true, false), InlineData(0, false, true), InlineData(90, true, true)]
    public Task The_numbers_have_a_page_of_their_own(int angle, bool isSplit, bool isRadial) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Settings.Portrait = s.Settings.Portrait with { RadialKeyboard = isRadial };
        s.Settings.Landscape = s.Settings.Landscape with { SplitKeyboard = isSplit, RadialKeyboard = isRadial };
        await s.Frames(500);
        var size = s.Find("card.Pad");
        await s.Tap(isRadial ? "below0.0" : "key1.0"); // ?123
        await s.Frames(200);
        await s.Shot($"symbols-{angle}-{isSplit}-{isRadial}");
        await s.Tap(isRadial ? "below0.2" : "key1.2");
        await s.Frames(200);
        Assert.Equal(size, s.Find("card.Pad")); // nothing else moves
        await s.Shot($"numbers-{angle}-{isSplit}-{isRadial}");
        s.Sent.Clear();
        foreach (var key in isSplit ? new[] { "key4.4", "key4.0", "key3.5", "key1.2" } : ["key4.1", "key3.4", "key3.2", "key1.2"])
            await s.Tap(key);
        Assert.Equal(isSplit ? "7+50" : "7*50", string.Concat(s.Sent.OfType<Message.Text>().Select(t => t.Value)));
        await s.Tap("key1.0"); // ABC
        await s.Frames(200);
        await s.Tap(isRadial ? "inner0.0" : "key4.2");
        Assert.Equal(new Message.Text("e"), s.Sent[^1]);
    });

    [Theory, InlineData(0), InlineData(90)]
    public Task The_volume_goes_by_how_far_the_finger_does(int angle) => Run(async s =>
    {
        s.Platform.Hold(angle);
        await s.Frames(500);
        await s.Tap("swap", hold: 600);
        await s.Frames(500);
        await s.Shot($"volume-adding-{angle}");
        await s.Tap("add.Volume");
        await s.Tap("done");
        await s.Frames(500);
        await s.Shot($"volume-none-{angle}");
        Assert.DoesNotContain(s.Sent, m => m is Message.WatchSound);
        s.Deck.SetStatus("DESK", true); // an earlier PC, which would hang up
        await s.Tap("mute");
        await s.Shot($"volume-old-{angle}");
        Assert.Empty(s.Sent);
        s.Deck.SetStatus("DESK", true, hasSound: true);
        Assert.Equal([new Message.WatchSound(true)], s.Sent);
        s.Deck.ShowSound(new Message.Sound(40, false, Microphone.On));
        await s.Frames(200);
        await s.Shot($"volume-{angle}");

        s.Sent.Clear();
        await s.Tap("volume"); // only a touch changes nothing
        Assert.Empty(s.Sent);
        var (from, up) = (s.Find("volume"), angle == 0 ? new Point(0, -60) : new Point(60, 0));
        s.Window.MouseDown(from, MouseButton.Left);
        await SlideTo(s, from, from + up);
        s.Deck.ShowSound(new Message.Sound(41, false, Microphone.On)); // from before the last of it
        await s.Frames(60);
        await s.Shot($"volume-sliding-{angle}");
        s.Window.MouseUp(from + up, MouseButton.Left);
        var set = s.Sent.Cast<Message.SetVolume>().Select(m => (int)m.Percent).ToList();
        Assert.Equal(set.Order(), set);
        Assert.InRange(set[^1], 55, 80);

        s.Sent.Clear();
        s.Deck.ShowSound(new Message.Sound((byte)set[^1], false, Microphone.On));
        await s.Frames(50);
        await s.Tap("mute");
        await s.Tap("microphone");
        await s.Tap("microphone");
        Assert.Equal([new Message.SetMuted(false, true), new Message.SetMuted(true, true), new Message.SetMuted(true, false)], s.Sent);
        await s.Tap("microphone");
        await s.Frames(800);
        await s.Shot($"volume-muted-{angle}");
        s.Deck.ShowSound(new Message.Sound(null, false, Microphone.None));
        await s.Frames(60);
        await s.Shot($"volume-nothing-{angle}");
        s.Sent.Clear();
        s.Model.ShowSettings(false);
        Assert.Equal([new Message.WatchSound(false)], s.Sent);
    });

    [Theory, InlineData(0), InlineData(90)]
    public Task Shortcuts_press_type_scroll_and_open_their_settings(int angle) => Run(async s =>
    {
        s.Platform.Hold(angle);
        s.Deck.SetStatus("DESK", true);
        s.Deck.Edit();
        await s.Frames(500);
        await s.Tap("add.Shortcuts");
        s.Deck.EndEdit();
        await s.Frames(500);
        await s.Shot($"shortcuts-{angle}");
        // The canvas's (x, y) is at the window's (411 - y, x) in landscape.
        Point Along(double x, double y = 0) => s.Find("shortcuts") + (angle == 0 ? new Point(x, y) : new Point(-y, x));
        async Task Tap(Point at, int hold = 30)
        {
            s.Window.MouseDown(at, MouseButton.Left);
            await s.Frames(hold);
            s.Window.MouseUp(at, MouseButton.Left);
            await s.Frames(30);
        }

        s.Settings.Shortcuts = [new("Tab back", "keyboard_tab", "Ctrl+Shift+t")];
        s.Sent.Clear();
        await Tap(Along(0));
        Assert.Equal([new Message.Key(PcKey.Ctrl, true), new Message.Key(PcKey.Shift, true), new Message.Text("t"), new Message.Key(PcKey.Shift, false), new Message.Key(PcKey.Ctrl, false)], s.Sent);
        s.Settings.Shortcuts = [new("Bye", null, null, new string('x', 299) + "😀\nTemoto")];
        s.Sent.Clear();
        await Tap(Along(0));
        Assert.Equal([new Message.Text(new string('x', 299)), new Message.Text("😀"), new Message.Key(PcKey.Enter, true), new Message.Key(PcKey.Enter, false), new Message.Text("Temoto")], s.Sent);
        await s.Shot($"shortcuts-one-{angle}");
        s.Settings.Shortcuts = [new("Next", null, "NextTrack")];
        s.Sent.Clear();
        await Tap(Along(0));
        Assert.Empty(s.Sent); // that PC would hang up
        await s.Shot($"shortcuts-old-{angle}");
        s.Deck.SetStatus("DESK", true, hasSound: true);
        await Tap(Along(0));
        Assert.Equal(new Message.Key(PcKey.NextTrack, true), s.Sent[0]);

        // More than fit.
        s.Settings.Shortcuts = [.. Enumerable.Range(0, 40).Select(i => new Shortcut($"No. {i}", i % 3 == 0 ? null : "bolt", null, $"{i},"))];
        await s.Frames(100);
        s.Sent.Clear();
        s.Window.MouseDown(Along(60), MouseButton.Left);
        await SlideTo(s, Along(60), Along(-90));
        await s.Frames(100); // at rest, so it doesn't glide on
        s.Window.MouseUp(Along(-90), MouseButton.Left);
        Assert.Empty(s.Sent);
        await s.Shot($"shortcuts-many-{angle}");
        await Tap(Along(0, -10));
        var hit = int.Parse(Assert.IsType<Message.Text>(Assert.Single(s.Sent)).Value.TrimEnd(','));
        Assert.InRange(hit, 3, 12);

        s.Sent.Clear();
        await Tap(Along(0, -10), hold: 600);
        Assert.Empty(s.Sent.OfType<Message.Text>());
        Assert.True(s.Model.IsSettingsOpen);
        Assert.Equal((SettingsPage.Shortcut, $"No. {hit}"), (s.Model.Page, s.Model.PageTitle));
        s.Model.CloseSettingsCommand.Execute(null);
        s.Settings.Shortcuts = [];
        await s.Frames(100);
        await s.Shot($"shortcuts-empty-{angle}");
        await Tap(Along(0));
        Assert.Equal(SettingsPage.Shortcuts, s.Model.Page);
    });

    [Fact]
    public Task Shortcuts_are_made_in_the_settings_and_belong_to_the_profile() => Run(async s =>
    {
        s.Model.ShowSettings(false);
        await s.Frames(300);
        await s.Frames(400);
        await s.Shot("shortcut-home");
        s.Model.OpenPageCommand.Execute(SettingsPage.Shortcuts);
        await s.Frames(400);
        await s.Shot("shortcut-list");
        Assert.Equal(12, s.Model.Shortcuts.Count);
        s.Model.AddShortcutsCommand.Execute("Editing"); // all there
        Assert.Equal(12, s.Model.Shortcuts.Count);
        s.Model.AddShortcutsCommand.Execute("Media");
        Assert.Equal(18, s.Model.Shortcuts.Count);
        s.Model.MoveShortcut(0, 2);
        Assert.Equal(["Redo", "Cut", "Undo"], s.Model.Shortcuts.Take(3).Select(r => r.Name));

        s.Model.AddShortcutCommand.Execute(null);
        s.Model.EntryText = "Mine";
        s.Model.SaveEntryCommand.Execute(null);
        Assert.Equal((SettingsPage.Shortcut, "Mine", "No key yet"), (s.Model.Page, s.Model.PageTitle, s.Model.ShortcutDetail));
        s.Model.WithCtrl = s.Model.WithShift = true;
        Assert.Null(s.Settings.Shortcuts[^1].Keys);
        s.Model.ShortcutKey = s.Model.KeyOptions.First(k => k.Label == "F5");
        Assert.Equal("Ctrl+Shift+F5", s.Settings.Shortcuts[^1].Keys);
        s.Model.ChooseIconCommand.Execute(null);
        await s.Frames(400);
        await s.Shot("shortcut-icons");
        var first = s.Model.Icons.Count;
        s.Model.ShowMoreIconsCommand.Execute(null);
        Assert.Equal(2 * first, s.Model.Icons.Count);
        s.Model.SearchIconsCommand.Execute(null);
        s.Model.EntryText = "rocket";
        s.Model.SaveEntryCommand.Execute(null);
        await s.Frames(400);
        await s.Shot("shortcut-icons-found");
        Assert.False(s.Model.HasMoreIcons);
        s.Model.UseIconCommand.Execute(s.Model.Icons[0]);
        Assert.Contains("rocket", s.Settings.Shortcuts[^1].Icon);
        await s.Frames(400);
        await s.Shot("shortcut-keys");

        s.Model.ShortcutKind = 1;
        s.Model.EditShortcutTextCommand.Execute(null);
        await s.Frames(1200);
        s.Model.EntryText = "Best,\nme";
        await s.Frames(400);
        await s.Shot("shortcut-typing");
        s.Model.SaveEntryCommand.Execute(null);
        await s.Frames(400);
        await s.Shot("shortcut-text");
        Assert.Equal("Best,\nme", s.Settings.Shortcuts[^1].Text);
        s.Model.ShortcutKind = 0; // and back again, which forgets neither
        Assert.Equal("Ctrl + Shift + F5", s.Model.ShortcutDetail);

        // Kept in the file, and apart from another profile's.
        using (var folder = new TempFolder())
        {
            using (var store = new SettingsStore(folder.Path))
                store.Current.Shortcuts = s.Settings.Shortcuts;
            using var again = new SettingsStore(folder.Path);
            Assert.Equal(s.Settings.Shortcuts, again.Current.Shortcuts);
        }
        s.Settings.CopyProfile(0);
        s.Settings.Shortcuts = [];
        s.Settings.UseProfile(0);
        Assert.Equal(19, s.Settings.Shortcuts.Count);
        s.Model.GoBack();
        Assert.Equal((SettingsPage.Shortcuts, 19), (s.Model.Page, s.Model.Shortcuts.Count));
        s.Model.OpenShortcutCommand.Execute(s.Model.Shortcuts[^1]);
        s.Model.DeleteShortcutCommand.Execute(null);
        Assert.Equal(19, s.Settings.Shortcuts.Count);
        s.Model.DeleteShortcutCommand.Execute(null);
        Assert.Equal((SettingsPage.Shortcuts, 18), (s.Model.Page, s.Model.Shortcuts.Count));

        s.Platform.Hold(90);
        s.Settings.Landscape = s.Settings.Landscape with { Arrangement = Arrangement.With(null, DeckGroup.Shortcuts, isPortrait: false) };
        await s.Frames(400);
        await s.Frames(400);
        await s.Shot("shortcut-list-landscape");
        s.Model.OpenPageCommand.Execute(SettingsPage.Layout);
        s.Model.EditedSide = 1;
        Assert.Equal(0, s.Model.SideShortcutLines);
        s.Model.SideShortcutLines = 2;
        Assert.Equal(3, s.Settings.Landscape.ShortcutLines);
        s.Model.CloseSettingsCommand.Execute(null);
        await s.Frames(400);
        await s.Frames(400);
        await s.Shot("shortcut-three-rows");
    });
}
