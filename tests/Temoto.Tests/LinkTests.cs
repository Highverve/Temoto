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
    private string? _pcDigits;

    public LinkTests()
    {
        _hostSettings = new HostSettings(_folder.Path);
        _server = new HostServer(Identity.Load(Identity.CreatePfx("pc")), _hostSettings, _injector, "TEST-PC", () => new FakeScreen());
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
        using var impostor = new HostServer(Identity.Load(Identity.CreatePfx("impostor")), new HostSettings(folder.Path), new FakeInjector(), "TEST-PC", () => new FakeScreen());
        impostor.Start(0, null);
        _link.Connect(_settings.KnownPcs[0] with { Port = impostor.Port });
        await UntilState(LinkState.Retrying);
        Assert.Null(_link.Status.Digits);
    }
}
