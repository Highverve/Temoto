using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>
/// Listens for phones. Every connection is TLS with a certificate on both sides; one from an unknown phone can
/// do nothing but ask to pair, which takes a yes on the PC and on the phone.
/// </summary>
public sealed class HostServer(X509Certificate2 certificate, HostSettings settings, IInputInjector injector, string pcName, Func<IScreenView> openView, Func<IOpenApps> openApps, Func<IClipboardHistory> openClips, Func<ISound> openSound) : IDisposable
{
    /// <summary>Asks the person at the PC about a phone (its name, the digits); cancelled if the phone leaves.</summary>
    public delegate Task<bool> PairingQuestion(string phoneName, string digits, CancellationToken cancel);

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PairingTimeout = TimeSpan.FromMinutes(2);
    /// <summary>Phones ping every two seconds; one silent this long is gone.</summary>
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromSeconds(6);
    private const int MaxConnections = 16;
    private static readonly TimeSpan TellSearchEvery = TimeSpan.FromMinutes(1);
    private const int MostSearchers = 64;
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(5);
    /// <summary>The most of the screen a phone can ask for, each way.</summary>
    private const int LargestView = 4096;

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _pairing = new(1, 1);
    private readonly ConcurrentDictionary<Guid, (string Fingerprint, string Name, CancellationTokenSource Stop)> _connected = new();
    private readonly string _fingerprint = Identity.Fingerprint(certificate);
    private TcpListener? _listener;
    private UdpClient? _finder;
    private int _connections;

    public PairingQuestion? AskToPair { get; set; }

    /// <summary>Takes notes on phones that search, connect and leave; called from any thread.</summary>
    public Action<string>? Log { get; init; }

    /// <summary>Raised from any thread when a phone connects or leaves.</summary>
    public event Action? ConnectedChanged;

    public IReadOnlyList<string> ConnectedFingerprints => [.. _connected.Values.Select(c => c.Fingerprint)];
    public int Port => ((IPEndPoint)_listener!.LocalEndpoint).Port;

    /// <exception cref="SocketException">The port is taken.</exception>
    public void Start(int tcpPort = Discovery.TcpPort, int? udpPort = Discovery.UdpPort)
    {
        _listener = new TcpListener(IPAddress.Any, tcpPort);
        _listener.Start();
        _ = AcceptAsync(_listener);
        if (udpPort is { } port)
        {
            _finder = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            _ = AnswerFindersAsync(_finder);
        }
    }

    /// <summary>Ends a phone's connections, as after unpairing it.</summary>
    public void Disconnect(string fingerprint)
    {
        foreach (var connection in _connected.Values.Where(c => c.Fingerprint == fingerprint))
            connection.Stop.Cancel();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        _finder?.Dispose();
    }

    private async Task AnswerFindersAsync(UdpClient finder)
    {
        var answer = Discovery.Answer(Port, _fingerprint, pcName);
        Dictionary<IPAddress, long> told = []; // a phone that can't connect searches again and again
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var asked = await finder.ReceiveAsync(_stop.Token);
                if (!asked.Buffer.AsSpan().SequenceEqual(Discovery.Question))
                    continue;
                var from = asked.RemoteEndPoint.Address;
                if (!told.TryGetValue(from, out var last) || Stopwatch.GetElapsedTime(last) > TellSearchEvery)
                {
                    if (told.Count >= MostSearchers)
                        told.Clear();
                    told[from] = Stopwatch.GetTimestamp();
                    Log?.Invoke($"{from} searched for PCs");
                }
                await finder.SendAsync(answer, asked.RemoteEndPoint, _stop.Token);
            }
            catch (SocketException)
            {
                // The phone that asked is gone; Windows reports it on the next receive.
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token);
                if (Interlocked.Increment(ref _connections) > MaxConnections)
                {
                    Interlocked.Decrement(ref _connections);
                    client.Dispose();
                    Log?.Invoke($"Turned a connection away: there are {MaxConnections} already");
                    continue;
                }
                _ = Task.Run(() => ServeAsync(client));
            }
            catch (SocketException)
            {
                // That one connection failed; keep listening.
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        EndPoint? from = null;
        var isControlling = false; // which tells of its own end
        try
        {
            using var _ = client;
            from = client.Client.RemoteEndPoint;
            client.NoDelay = true;
            await using var tls = new SslStream(client.GetStream());
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            handshake.CancelAfter(HandshakeTimeout);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ClientCertificateRequired = true,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                // Self-signed: who it is gets settled by the fingerprint, below.
                RemoteCertificateValidationCallback = (_, remote, _, _) => remote is not null,
            }, handshake.Token);
            var phone = Identity.Fingerprint(tls.RemoteCertificate!);
            if (await Message.ReadAsync(tls, handshake.Token) is not Message.Hello hello)
                return;
            var paired = settings.IsPaired(phone);
            await SendAsync(tls, new Message.Welcome(Discovery.ProtocolVersion, paired, pcName, Viewing.Pointed, HasApps: true, HasClips: true, HasSound: true), handshake.Token);
            if (hello.Version != Discovery.ProtocolVersion)
                return;
            if (paired || await PairAsync(tls, phone, hello.DeviceName))
            {
                isControlling = true;
                Log?.Invoke($"{hello.DeviceName} connected from {from}");
                await ControlAsync(tls, phone, hello.DeviceName);
            }
        }
        catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The phone left, or was never one of ours.
            if (!isControlling && !_stop.IsCancellationRequested)
                Log?.Invoke($"A connection from {from} didn't get through: {(e is OperationCanceledException ? "it took too long" : e.Message)}");
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    private async Task<bool> PairAsync(SslStream tls, string phone, string name)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        cancel.CancelAfter(PairingTimeout);
        // One question at a time, so a stranger can't bury the PC in them.
        if (!settings.AllowNewPhones || AskToPair is not { } ask || !await _pairing.WaitAsync(0, cancel.Token))
        {
            await SendAsync(tls, new Message.PairResult(false), cancel.Token);
            return false;
        }
        try
        {
            if (await Message.ReadAsync(tls, cancel.Token) is not Message.PairCommit commit)
                return false;
            var nonce = PairingCode.NewNonce();
            await SendAsync(tls, new Message.PairNonce(nonce), cancel.Token);
            if (await Message.ReadAsync(tls, cancel.Token) is not Message.PairReveal reveal
                || !CryptographicOperations.FixedTimeEquals(commit.Hash, PairingCode.Commit(reveal.Nonce, phone, _fingerprint)))
                return false;

            var answer = ask(name, PairingCode.Digits(reveal.Nonce, nonce, phone, _fingerprint), cancel.Token);
            var confirm = Message.ReadAsync(tls, cancel.Token);
            if (await Task.WhenAny(answer, confirm) == confirm && await confirm is not Message.PairConfirm)
            {
                await cancel.CancelAsync(); // left, or said no: take the question away
                return false;
            }
            if (!await answer)
            {
                await SendAsync(tls, new Message.PairResult(false), cancel.Token);
                return false;
            }
            if (await confirm is not Message.PairConfirm)
                return false;
            settings.Add(new PairedPhone(phone, name, DateTimeOffset.Now));
            await SendAsync(tls, new Message.PairResult(true, Viewing.Pointed, HasApps: true, HasClips: true, HasSound: true), cancel.Token);
            return true;
        }
        finally
        {
            await cancel.CancelAsync();
            _pairing.Release();
        }
    }

    private async Task ControlAsync(SslStream tls, string phone, string name)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var id = Guid.NewGuid();
        var input = new PhoneInput(injector);
        using var writing = new SemaphoreSlim(1, 1); // the pictures and the pongs take turns
        async Task WriteAsync(Message message, CancellationToken cancel)
        {
            await writing.WaitAsync(cancel);
            try
            {
                await SendAsync(tls, message, cancel);
            }
            finally
            {
                writing.Release();
            }
        }
        var viewer = new Viewer(openView, () => settings.AllowView, WriteAsync);
        var apps = new AppsWatcher(openApps, () => settings.AllowApps, WriteAsync);
        var clips = new ClipsWatcher(openClips, () => settings.AllowClips, injector, WriteAsync);
        var sound = new SoundWatcher(openSound, WriteAsync);
        // Off this thread, as none may hold up the input.
        var showing = Task.WhenAll(viewer.RunAsync(stop.Token), Task.Run(() => apps.RunAsync(stop.Token)), Task.Run(() => clips.RunAsync(stop.Token)), Task.Run(() => sound.RunAsync(stop.Token)));
        _connected[id] = (phone, name, stop);
        ConnectedChanged?.Invoke();
        var ending = "hung up";
        try
        {
            // Unpaired between the check and here: the disconnect would have missed it.
            while (settings.IsPaired(phone))
            {
                using var silence = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                silence.CancelAfter(SilenceTimeout);
                var message = await Message.ReadAsync(tls, silence.Token);
                if (message is null)
                    return;
                switch (message)
                {
                    case Message.Ping ping:
                        await WriteAsync(new Message.Pong(ping.Stamp), silence.Token);
                        break;
                    case Message.Watch watch:
                        viewer.Watch(watch with { Width = Math.Min(watch.Width, (ushort)LargestView), Height = Math.Min(watch.Height, (ushort)LargestView) });
                        break;
                    case Message.Seen:
                        viewer.Seen();
                        break;
                    case Message.WatchApps watch:
                        apps.Watch(watch.On);
                        break;
                    case Message.ShowWindow show:
                        apps.Show(show.Window);
                        break;
                    case Message.WatchClips watch:
                        clips.Watch(watch);
                        break;
                    case Message.PasteClip or Message.ReadClip:
                        clips.Ask(message);
                        break;
                    case Message.WatchSound or Message.SetVolume or Message.SetMuted:
                        sound.Take(message);
                        break;
                    default:
                        input.Apply(message);
                        break;
                }
            }
            ending = "was removed";
        }
        catch (Exception e)
        {
            ending = e is not OperationCanceledException ? $"was cut off: {e.Message}"
                : _stop.IsCancellationRequested ? "was let go, as Temoto closed"
                : stop.IsCancellationRequested ? "was removed"
                : $"went silent for {SilenceTimeout.TotalSeconds:0} s";
            throw;
        }
        finally
        {
            Log?.Invoke($"{name} {ending}");
            input.ReleaseAll();
            _connected.TryRemove(id, out _);
            ConnectedChanged?.Invoke();
            await stop.CancelAsync();
            if (await Task.WhenAny(showing, Task.Delay(StuckAfter)) != showing)
                Log?.Invoke($"Something Windows was asked for {name} is stuck");
            await showing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); // they end with the connection, one way or the other
        }
    }

    private static async Task SendAsync(SslStream tls, Message message, CancellationToken cancel) => await tls.WriteAsync(message.Encode(), cancel);
}
