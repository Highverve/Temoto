using System.Net.Security;
using System.Net.Sockets;
using Temoto.Client.Net;
using Temoto.Client.Settings;
using Temoto.Host;
using Temoto.Protocol;

namespace Temoto.Tests;

/// <summary>The real client against the real server, over TLS on this PC; only the input is faked.</summary>
public sealed class LinkTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeInjector _injector = new();
    private readonly HostSettings _hostSettings;
    private readonly HostServer _server;
    private readonly ClientSettings _settings = new();
    private readonly PcLink _link;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _log = new();
    private string? _pcDigits;

    public LinkTests()
    {
        _hostSettings = new HostSettings(_folder.Path);
        _server = new HostServer(Identity.Load(Identity.CreatePfx("pc")), _hostSettings, _injector, "TEST-PC", () => new FakeScreen(), () => new FakeApps(), () => new FakeClips(), () => new FakeSound()) { Log = _log.Enqueue };
        _server.Start(0, null);
        _link = new PcLink(Identity.Load(Identity.CreatePfx("phone")), _settings, "Phone", action => { lock (this) action(); });
    }

    public void Dispose()
    {
        _link.Pause();
        _server.Dispose();
        _folder.Dispose();
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }
        Assert.Fail($"Timed out waiting: {what}");
    }

    private Task UntilState(LinkState state) => Until(() => _link.Status.State == state, $"{state}, is {_link.Status}");

    private async Task PairAsync()
    {
        _server.AskToPair = (_, digits, _) => { _pcDigits = digits; return Task.FromResult(true); };
        _link.Pair("127.0.0.1", _server.Port, null);
        await UntilState(LinkState.ConfirmCode);
        await Until(() => _pcDigits is not null, "the PC's digits");
        Assert.Equal(_pcDigits, _link.Status.Digits);
        _link.ConfirmCode();
        await UntilState(LinkState.Connected);
    }

    [Fact]
    public async Task Notes_who_connects_and_how_it_ends()
    {
        await PairAsync();
        await Until(() => _log.Any(l => l.StartsWith("Phone connected from 127.0.0.1")), "the note of the phone");
        _server.Disconnect(_hostSettings.Phones[0].Fingerprint);
        await Until(() => _log.Contains("Phone was removed"), "the note of the end");
        _link.Pause();
        using (var stranger = new TcpClient("127.0.0.1", _server.Port))
            stranger.GetStream().Write("not TLS at all, not TLS at all"u8);
        await Until(() => _log.Any(l => l.StartsWith("A connection from 127.0.0.1") && l.Contains("didn't get through")), "the note of the stranger");
    }

    [Fact]
    public async Task Pairs_then_controls_and_lets_go_when_the_phone_leaves()
    {
        await PairAsync();
        Assert.Single(_hostSettings.Phones);
        Assert.Single(_settings.KnownPcs);

        _link.Send(new Message.Text("hé"));
        _link.Send(new Message.Key(PcKey.Ctrl, true));
        _link.Send(new Message.Text("c"));
        _link.Send(new Message.Button(MouseButton.Left, true));
        await Until(() => _injector.Log.Length == 4, "the input");
        Assert.Equal(["text hé", "Ctrl down", "shortcut c", "Left down"], _injector.Log);

        _link.Pause();
        await Until(() => _injector.Log.Length == 6, "the release");
        Assert.Equal(["Left up", "Ctrl up"], _injector.Log[4..]);
    }

    [Fact]
    public async Task Shows_the_screen_only_while_asked_and_allowed()
    {
        var views = new List<Message.View>();
        _link.Viewed += view => { lock (views) views.Add(view); };
        int Count() { lock (views) return views.Count; }
        await PairAsync();
        Assert.Equal(Viewing.Pointed, _link.Status.Viewing);
        await Task.Delay(100);
        Assert.Equal((0, 0), (Count(), FakeScreen.Open));

        _link.Send(new Message.Watch(300, 60000));
        await Until(() => Count() >= 6, "pictures, more than go ahead without an answer");
        Assert.Equal((300, 4096), (views[0].Width, views[0].Height));
        Assert.Null(views[0].Mouse); // an earlier phone hangs up on that
        _link.Send(new Message.Watch(300, 200, Viewing.Placed));
        await Until(() => { lock (views) return views[^1].Mouse == (-5, 7); }, "where the mouse is");
        var news = new List<Message>();
        _link.Pointed += n => { lock (news) news.Add(n); };
        await Task.Delay(60);
        Assert.Empty(news); // 0.5 would hang up on those
        _link.Send(new Message.Watch(300, 200, Viewing.Pointed));
        await Until(() => { lock (news) return news.Count >= 4; }, "news of the pointer");
        Assert.IsType<Message.PointerShape>(news[0]);
        Assert.True(((Message.Pointer)news[3]).X > ((Message.Pointer)news[1]).X);
        _link.Send(new Message.Text("x")); // and input goes on meanwhile
        await Until(() => _injector.Log.Length == 1, "the input");

        _hostSettings.AllowView = false;
        await Until(() => { lock (views) return views[^1].Width == 0; }, "being told it's off");
        var told = Count();
        await Task.Delay(150);
        Assert.Equal(told, Count()); // once
        _hostSettings.AllowView = true;
        await Until(() => Count() > told + 2, "pictures again");

        _link.Send(new Message.Watch(0, 0));
        await Until(() => FakeScreen.Open == 0, "the screen let go of");
        _link.Send(new Message.Watch(300, 200));
        await Until(() => FakeScreen.Open == 1, "the screen again");
        _link.Pause();
        await Until(() => FakeScreen.Open == 0, "the screen let go of with the connection");
    }

    [Fact]
    public async Task Tells_of_the_open_apps_while_asked_and_allowed_and_switches()
    {
        var news = new List<Message>();
        _link.AppsChanged += m => { lock (news) news.Add(m); };
        T[] All<T>() { lock (news) return [.. news.OfType<T>()]; }
        await PairAsync();
        Assert.True(_link.Status.HasApps);
        await Task.Delay(400);
        Assert.Empty(news);

        _link.Send(new Message.WatchApps(true));
        await Until(() => All<Message.AppIcon>().Length == 2, "the icons");
        Assert.Equal(FakeApps.Now, Assert.Single(All<Message.Apps>())); // told once, all of it intact
        Assert.Equal([1, 9], All<Message.AppIcon>()[1].Image);
        _link.Send(new Message.ShowWindow(3));
        await Until(() => All<Message.Apps>().Length == 2, "the switch");
        Assert.Equal(3u, All<Message.Apps>()[1].Active);
        Assert.Equal([3u], FakeApps.Shown);

        _hostSettings.AllowApps = false;
        await Until(() => All<Message.Apps>().Length == 3, "being told it's off");
        Assert.False(All<Message.Apps>()[2].IsAllowed);
        _link.Send(new Message.ShowWindow(1));
        await Task.Delay(400);
        Assert.Equal([3u], FakeApps.Shown);
        _hostSettings.AllowApps = true;
        await Until(() => All<Message.Apps>().Length == 4, "them again");
        Assert.Equal(2, All<Message.AppIcon>().Length);
        Assert.Equal([3u], FakeApps.Shown); // what was refused isn't done later
        _link.Send(new Message.WatchApps(false));
        await Task.Delay(100);
        FakeApps.Now = FakeApps.Now with { Active = 2 };
        await Task.Delay(500);
        Assert.Equal(4, All<Message.Apps>().Length);
        _link.Send(new Message.Text("x")); // and all's still well
        await Until(() => _injector.Log.Length == 1, "the input");
    }

    [Fact]
    public void What_a_PC_can_do_survives_the_wire_and_an_earlier_phone_reads_the_same()
    {
        foreach (var viewing in Enum.GetValues<Viewing>())
        foreach (var hasApps in new[] { true, false })
        foreach (var hasClips in new[] { true, false })
        foreach (var hasSound in new[] { true, false })
        {
            var welcome = new Message.Welcome(1, true, "PC", viewing, hasApps, hasClips, hasSound);
            Assert.Equal(welcome, Message.Decode(welcome.Encode().AsSpan(2)));
            var paired = new Message.PairResult(true, viewing, hasApps, hasClips, hasSound);
            Assert.Equal(paired, Message.Decode(paired.Encode().AsSpan(2)));
        }
        foreach (var sound in new[] { new Message.Sound(0, true, Microphone.None), new(100, false, Microphone.Muted), new(null, false, Microphone.On) })
            Assert.Equal(sound, Message.Decode(sound.Encode().AsSpan(2)));
        Assert.Equal(new Message.PairResult(false), Message.Decode(new Message.PairResult(false, Viewing.Pointed, true, true).Encode().AsSpan(2)));
        var windows = Enumerable.Range(0, Message.Apps.MostWindows / Message.Apps.Most).Select(i => new Message.AppWindow((uint)i, new string('漢', 80))).ToList();
        var most = new Message.Apps(7, [.. Enumerable.Range(0, Message.Apps.Most).Select(i => new Message.App((ushort)i, new string('漢', 80), 1, windows))]);
        Assert.ThrowsAny<InvalidDataException>(() => Message.Decode([40, 1, 0, 0, 0, 0, 3, 1]));
        Assert.Equal(most, Message.Decode(most.Encode().AsSpan(2)));
    }

    [Fact]
    public async Task Tells_of_the_clipboard_history_while_asked_and_allowed_pastes_and_copies()
    {
        var news = new List<Message>();
        _link.ClipsChanged += m => { lock (news) news.Add(m); };
        T[] All<T>() { lock (news) return [.. news.OfType<T>()]; }
        await PairAsync();
        Assert.True(_link.Status.HasClips);
        _link.Send(new Message.PasteClip(1)); // before it was told of any
        await Task.Delay(300);
        Assert.Empty(news);
        Assert.Empty(FakeClips.Used);

        _link.Send(new Message.WatchClips(true, WithEnds: true));
        await Until(() => All<Message.ClipPicture>().Length == 1, "the picture");
        Assert.Equal(FakeClips.Now, Assert.Single(All<Message.Clips>()));
        Assert.Equal([2, 9], All<Message.ClipPicture>()[0].Image);
        await Task.Delay(900);
        Assert.Single(All<Message.Clips>()); // once
        Assert.EndsWith(All<Message.Clips>()[0].Items[2].End!, FakeClips.Long);
        _link.Send(new Message.WatchClips(true)); // as an earlier phone does, which can't read them
        await Until(() => All<Message.Clips>()[^1].Items.All(c => c is { End: null, IsEndAll: false }), "none of the ends");

        _link.Send(new Message.ReadClip(3));
        await Until(() => All<Message.ClipText>().Any(t => t.Part == ClipPart.Last), "the text");
        Assert.True(All<Message.ClipText>().Length > 1);
        Assert.Equal(FakeClips.Long, string.Concat(All<Message.ClipText>().Select(t => t.Value)));
        foreach (var refused in new ushort[] { 2, 4 }) // an image, and too long
        {
            _link.Send(new Message.ReadClip(refused));
            await Until(() => All<Message.ClipText>()[^1] == new Message.ClipText(refused, ClipPart.Refused, ""), "a no");
        }

        _link.Send(new Message.PasteClip(3));
        _link.Send(new Message.WatchClips(false)); // the phone closes the list at once
        await Until(() => _injector.Log.Length == 3, "the paste");
        Assert.Equal(["Ctrl down", "shortcut v", "Ctrl up"], _injector.Log);
        _link.Send(new Message.PasteClip(9)); // gone by now
        await Until(() => FakeClips.Used.Count == 2, "the try");
        await Task.Delay(100);
        Assert.Equal(3, _injector.Log.Length);

        _hostSettings.AllowClips = false;
        _link.Send(new Message.WatchClips(true));
        await Until(() => All<Message.Clips>()[^1].State == ClipsState.TurnedOff, "being told it's off");
        var told = All<Message.ClipText>().Length;
        _link.Send(new Message.PasteClip(1));
        _link.Send(new Message.ReadClip(1));
        await Until(() => All<Message.ClipText>().Length == told + 1, "a no");
        Assert.Equal(ClipPart.Refused, All<Message.ClipText>()[^1].Part);
        Assert.Equal([3, 9], FakeClips.Used);
        Assert.False(new HostSettings(_folder.Path).AllowClips);
    }

    [Fact]
    public void Clips_survive_the_wire()
    {
        var most = new Message.Clips(ClipsState.Ready, [.. Enumerable.Range(0, Message.Clips.Most).Select(i => Message.Clip.Of((ushort)i, new string('漢', 500)))]);
        Assert.Equal(most, Message.Decode(most.Encode().AsSpan(2)));
        var part = new Message.ClipText(1, ClipPart.More, new string('漢', Message.ClipText.LongestPart));
        Assert.Equal(part, Message.Decode(part.Encode().AsSpan(2)));
        Assert.ThrowsAny<InvalidDataException>(() => Message.Decode([42, 0, 3, 1]));
        Assert.Equal(new Message.Clip(1, false, "a b", true), Message.Clip.Of(1, "a b"));
        Assert.Equal(new Message.Clip(1, false, "a b ", false), WithoutEnd(Message.Clip.Of(1, "\r\n a\t\n  b\n")));
        Assert.Equal(("\n a\t\n  b\n", true), (Message.Clip.Of(1, "\r\n a\t\n  b\n").End, Message.Clip.Of(1, "\r\n a\t\n  b\n").IsEndAll));
        Assert.Equal(new Message.Clip(1, false, new string('x', 199), false), WithoutEnd(Message.Clip.Of(1, new string('x', 199) + "😀")));
        static Message.Clip WithoutEnd(Message.Clip clip) => clip with { End = null, IsEndAll = false };
    }

    [Fact]
    public async Task Reconnects_without_pairing_again()
    {
        await PairAsync();
        _link.Pause();
        _server.AskToPair = (_, _, _) => throw new InvalidOperationException("Asked again.");
        _link.Resume();
        await UntilState(LinkState.Connected);
    }

    [Fact]
    public async Task The_phones_yes_alone_does_not_pair()
    {
        _server.AskToPair = (_, _, _) => Task.FromResult(false);
        _link.Pair("127.0.0.1", _server.Port, null);
        await Until(() => _link.Status.Problem is not null, "a refusal");
        Assert.Empty(_hostSettings.Phones);
        Assert.Empty(_settings.KnownPcs);
    }

    [Fact]
    public async Task The_PCs_yes_alone_does_not_pair()
    {
        _server.AskToPair = (_, _, _) => Task.FromResult(true);
        _link.Pair("127.0.0.1", _server.Port, null);
        await UntilState(LinkState.ConfirmCode);
        await Task.Delay(200);
        Assert.Empty(_hostSettings.Phones);
        _link.Pause();
        await Task.Delay(200);
        Assert.Empty(_hostSettings.Phones);
    }

    [Fact]
    public async Task The_question_goes_away_when_the_phone_leaves()
    {
        var left = new TaskCompletionSource();
        _server.AskToPair = async (_, _, cancel) =>
        {
            using var _ = cancel.Register(() => left.TrySetResult());
            await left.Task;
            return false;
        };
        _link.Pair("127.0.0.1", _server.Port, null);
        await UntilState(LinkState.ConfirmCode);
        _link.Pause();
        await left.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task An_unpaired_phone_cannot_send_input()
    {
        using var certificate = Identity.Load(Identity.CreatePfx("stranger"));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", _server.Port);
        await using var tls = new SslStream(client.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "x", ClientCertificates = [certificate], RemoteCertificateValidationCallback = (_, _, _, _) => true,
        });
        await tls.WriteAsync(new Message.Hello(Discovery.ProtocolVersion, "Stranger").Encode());
        Assert.False(Assert.IsType<Message.Welcome>(await Message.ReadAsync(tls, default)).Paired);
        await tls.WriteAsync(new Message.Text("gotcha").Encode());
        await Task.Delay(300);
        Assert.Empty(_injector.Log);
    }

    [Fact]
    public async Task Removing_the_phone_on_the_PC_disconnects_it()
    {
        await PairAsync();
        var phone = _hostSettings.Phones[0].Fingerprint;
        _hostSettings.AllowNewPhones = false;
        _hostSettings.Remove(phone);
        _server.Disconnect(phone);
        await Until(() => _link.Status.Problem is not null, "being refused");
        _link.Send(new Message.Text("x"));
        await Task.Delay(200);
        Assert.Empty(_injector.Log);
    }

    [Fact]
    public async Task Another_PC_at_the_same_address_is_refused()
    {
        await PairAsync();
        _link.Pause();
        using var folder = new TempFolder();
        using var impostor = new HostServer(Identity.Load(Identity.CreatePfx("impostor")), new HostSettings(folder.Path), new FakeInjector(), "TEST-PC", () => new FakeScreen(), () => new FakeApps(), () => new FakeClips(), () => new FakeSound());
        impostor.Start(0, null);
        _link.Connect(_settings.KnownPcs[0] with { Port = impostor.Port });
        await UntilState(LinkState.Retrying);
        Assert.Null(_link.Status.Digits);
    }

    [Fact]
    public async Task Tells_the_volume_while_asked_and_changes_it()
    {
        var news = new List<Message.Sound>();
        _link.SoundChanged += m => { lock (news) news.Add(m); };
        Message.Sound? Last() { lock (news) return news.LastOrDefault(); }
        FakeSound.Now = new(40, false, Microphone.On);
        await PairAsync();
        Assert.True(_link.Status.HasSound);
        await Task.Delay(300);
        Assert.Null(Last());
        _link.Send(new Message.WatchSound(true));
        await Until(() => Last() == new Message.Sound(40, false, Microphone.On), "the volume");
        _link.Send(new Message.SetVolume(55));
        _link.Send(new Message.SetVolume(60));
        _link.Send(new Message.SetMuted(true, true));
        await Until(() => Last() == new Message.Sound(60, false, Microphone.Muted), "the change");
        FakeSound.Now = FakeSound.Now with { Muted = true }; // on the PC itself
        await Until(() => Last()!.Muted, "news of it");
        _link.Send(new Message.WatchSound(false));
        await Task.Delay(100);
        FakeSound.Now = new(1, false, Microphone.On);
        await Task.Delay(500);
        Assert.Equal<byte?>(60, Last()!.Percent);
    }
}
