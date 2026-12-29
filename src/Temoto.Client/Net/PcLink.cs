using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client.Net;

public enum LinkState { Idle, Connecting, ConfirmCode, WaitingForPc, Connected, Retrying }

/// <summary>What the link is doing, for showing. <paramref name="Digits"/> while pairing, <paramref name="Problem"/> after a failure, <paramref name="Viewing"/> for how the connected PC can show its screen, <paramref name="HasApps"/>, <paramref name="HasClips"/> and <paramref name="HasSound"/> for whether it can list its apps and what was copied, and tell its volume.</summary>
public sealed record LinkStatus(LinkState State, string PcName = "", string? Digits = null, string? Problem = null, Viewing Viewing = Viewing.None, bool HasApps = false, bool HasClips = false, bool HasSound = false);

/// <summary>
/// The connection to a PC: keeps one up to the chosen PC, finding it again if its address changed.
/// Trusts a PC only by the certificate that was compared when pairing.
/// </summary>
public sealed class PcLink(X509Certificate2 certificate, ClientSettings settings, string deviceName, Action<Action> onUi)
{
    /// <summary>Something the person can act on; not worth trying again by itself.</summary>
    private sealed class LinkException(string message) : Exception(message);

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan PairingTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromSeconds(6);

    private readonly string _fingerprint = Identity.Fingerprint(certificate);
    private CancellationTokenSource? _run;
    private volatile Channel<Message>? _outgoing;
    private TaskCompletionSource? _codesMatch;

    public LinkStatus Status { get; private set; } = new(LinkState.Idle);

    /// <summary>Raised on the UI thread.</summary>
    public event Action? StatusChanged;

    /// <summary>A picture of the PC's screen came; raised off the UI thread, and the next comes once this returns.</summary>
    public event Action<Message.View>? Viewed;
    /// <summary>Where the PC's pointer is, a <see cref="Message.Pointer"/>, or what it looks like, a <see cref="Message.PointerShape"/>; not on the UI's thread either.</summary>
    public event Action<Message>? Pointed;

    /// <summary>The PC's open apps, <see cref="Message.Apps"/>, or what one looks like, a <see cref="Message.AppIcon"/>; not on the UI's thread either.</summary>
    public event Action<Message>? AppsChanged;
    /// <summary>The clipboard's history, <see cref="Message.Clips"/>, a <see cref="Message.ClipPicture"/> or <see cref="Message.ClipText"/>; not on the UI's thread either.</summary>
    public event Action<Message>? ClipsChanged;
    /// <summary>The PC's volume; not on the UI's thread either.</summary>
    public event Action<Message.Sound>? SoundChanged;

    /// <summary>Queues input for the PC; dropped while there's no connection.</summary>
    public void Send(Message message) => _outgoing?.Writer.TryWrite(message);

    /// <summary>Connects to the last PC, if there is one. From the UI thread, like the rest.</summary>
    public void Resume()
    {
        if (_run is null && settings.KnownPcs.FirstOrDefault(p => p.Fingerprint == settings.LastPc) is { } pc)
            Connect(pc);
    }

    /// <summary>Hangs up, as when the app leaves the screen; the PC lets go of anything held.</summary>
    public void Pause()
    {
        _run?.Cancel();
        _run = null;
        Set(new(LinkState.Idle));
    }

    public void Connect(KnownPc pc)
    {
        settings.LastPc = pc.Fingerprint;
        Start(cancel => KeepConnectedAsync(pc, cancel));
    }

    /// <summary>Connects to a PC not paired with yet; <paramref name="fingerprint"/> as it announced itself, if it did.</summary>
    public void Pair(string host, int port, string? fingerprint) => Start(async cancel =>
    {
        try
        {
            await RunOnceAsync(host, port, fingerprint, cancel);
        }
        catch (Exception e) when (IsNetwork(e) && !cancel.IsCancellationRequested)
        {
            Report(new(LinkState.Idle, Problem: $"Couldn't reach {host}. Is Temoto running on the PC, and allowed through its firewall?"), cancel);
            return;
        }
        // It was connected, then dropped: from here on it's a known PC.
        if (settings.KnownPcs.FirstOrDefault(p => p.Fingerprint == settings.LastPc) is { } pc)
            await KeepConnectedAsync(pc, cancel);
    });

    public void ConfirmCode()
    {
        _codesMatch?.TrySetResult();
    }

    public void Forget(KnownPc pc)
    {
        if (settings.LastPc == pc.Fingerprint)
        {
            Pause();
            settings.LastPc = null;
        }
        settings.KnownPcs = [.. settings.KnownPcs.Where(p => p.Fingerprint != pc.Fingerprint)];
    }

    private void Start(Func<CancellationToken, Task> work)
    {
        _run?.Cancel();
        var run = _run = new CancellationTokenSource();
        Set(new(LinkState.Connecting));
        _ = Task.Run(async () =>
        {
            try
            {
                await work(run.Token);
            }
            catch (LinkException e)
            {
                Report(new(LinkState.Idle, Problem: e.Message), run.Token);
            }
            catch (Exception e) when (run.IsCancellationRequested && (e is OperationCanceledException || IsNetwork(e)))
            {
            }
        });
    }

    private async Task KeepConnectedAsync(KnownPc pc, CancellationToken cancel)
    {
        for (var failures = 0; ; failures++)
        {
            cancel.ThrowIfCancellationRequested();
            Report(new(failures == 0 ? LinkState.Connecting : LinkState.Retrying, pc.Name), cancel);
            try
            {
                if (await RunOnceAsync(pc.Host, pc.Port, pc.Fingerprint, cancel))
                    failures = 0;
            }
            catch (Exception e) when (IsNetwork(e) && !cancel.IsCancellationRequested)
            {
            }
            Report(new(LinkState.Retrying, pc.Name), cancel);
            // The router may have given the PC another address.
            try
            {
                await foreach (var found in PcFinder.FindAsync(cancel))
                {
                    if (found.Fingerprint != pc.Fingerprint)
                        continue;
                    pc = pc with { Host = found.Host, Port = found.Port };
                    Remember(pc, cancel);
                    break;
                }
            }
            catch (SocketException)
            {
                // No network at all; it may come back.
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(failures, 4)), cancel);
        }
    }

    /// <summary>One connection from start to end; true if it got as far as controlling the PC.</summary>
    private async Task<bool> RunOnceAsync(string host, int port, string? expected, CancellationToken cancel)
    {
        using var client = new TcpClient { NoDelay = true };
        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        connecting.CancelAfter(ConnectTimeout);
        await client.ConnectAsync(host, port, connecting.Token);
        await using var tls = new SslStream(client.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "temoto",
            ClientCertificates = [certificate],
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            // Self-signed: exactly the expected one, or (typed by address) whichever, then compared by code.
            RemoteCertificateValidationCallback = (_, remote, _, _) =>
                remote is not null && (expected is null || Identity.Fingerprint(remote) == expected),
        }, connecting.Token);
        var pc = Identity.Fingerprint(tls.RemoteCertificate!);

        await tls.WriteAsync(new Message.Hello(Discovery.ProtocolVersion, deviceName).Encode(), connecting.Token);
        if (await Message.ReadAsync(tls, connecting.Token) is not Message.Welcome welcome)
            return false;
        if (welcome.Version != Discovery.ProtocolVersion)
            throw new LinkException("The PC runs another version of Temoto. Update both to the same one.");

        var known = settings.KnownPcs.Any(p => p.Fingerprint == pc);
        if (welcome.Paired && !known)
            throw new LinkException($"{welcome.PcName} still has this phone from an earlier pairing. Remove it in Temoto on the PC, then try again.");
        var status = new LinkStatus(LinkState.Connected, welcome.PcName, Viewing: welcome.Viewing, HasApps: welcome.HasApps, HasClips: welcome.HasClips, HasSound: welcome.HasSound);
        if (!welcome.Paired)
            status = await PairAsync(tls, pc, welcome.PcName, cancel);
        Remember(new KnownPc(pc, welcome.PcName, host, port), cancel);

        await ControlAsync(tls, status, cancel);
        return true;
    }

    /// <summary>Pairs, or throws; tells what the PC can do.</summary>
    private async Task<LinkStatus> PairAsync(SslStream tls, string pc, string pcName, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(PairingTimeout);
        try
        {
            var nonce = PairingCode.NewNonce();
            await tls.WriteAsync(new Message.PairCommit(PairingCode.Commit(nonce, _fingerprint, pc)).Encode(), timeout.Token);
            if (await Message.ReadAsync(tls, timeout.Token) is not Message.PairNonce theirs)
                throw new LinkException($"{pcName} isn't taking new phones right now. Check Temoto on the PC.");
            await tls.WriteAsync(new Message.PairReveal(nonce).Encode(), timeout.Token);

            // Both people-checks are needed: a PC in between could claim the real one said yes.
            var match = _codesMatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var digits = PairingCode.Digits(nonce, theirs.Nonce, _fingerprint, pc);
            Report(new(LinkState.ConfirmCode, pcName, digits), cancel);
            var result = Message.ReadAsync(tls, timeout.Token);
            if (await Task.WhenAny(match.Task, result) == result)
                throw new LinkException($"{pcName} didn't pair.");
            Report(new(LinkState.WaitingForPc, pcName, digits), cancel);
            await tls.WriteAsync(new Message.PairConfirm().Encode(), timeout.Token);
            if (await result is not Message.PairResult { Accepted: true } paired)
                throw new LinkException($"{pcName} didn't pair.");
            return new(LinkState.Connected, pcName, Viewing: paired.Viewing, HasApps: paired.HasApps, HasClips: paired.HasClips, HasSound: paired.HasSound);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && (e is OperationCanceledException || IsNetwork(e)))
        {
            throw new LinkException($"Pairing with {pcName} didn't finish.");
        }
    }

    private async Task ControlAsync(SslStream tls, LinkStatus status, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var outgoing = Channel.CreateUnbounded<Message>(new() { SingleReader = true });
        _outgoing = outgoing;
        Report(status, cancel);
        try
        {
            Task[] all = [WriteAsync(tls, outgoing.Reader, stop.Token), ReadAsync(tls, outgoing.Writer, stop.Token), PingAsync(outgoing.Writer, stop.Token)];
            var ends = await Task.WhenAny(all);
            await stop.CancelAsync();
            // All of them, before the caller closes the connection: on Android that's native code, which mustn't be freed while in use.
            await Task.WhenAll(all).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await ends;
        }
        catch (Exception e) when (IsNetwork(e) && !cancel.IsCancellationRequested)
        {
            // Dropped after working: the caller tries again.
        }
        finally
        {
            Interlocked.CompareExchange(ref _outgoing, null, outgoing);
        }
    }

    private static async Task WriteAsync(SslStream tls, ChannelReader<Message> outgoing, CancellationToken cancel)
    {
        var batch = new List<Message>();
        while (await outgoing.WaitToReadAsync(cancel))
        {
            batch.Clear();
            while (outgoing.TryRead(out var message))
                Merge(batch, message);
            await tls.WriteAsync(batch.SelectMany(m => m.Encode()).ToArray(), cancel);
        }
    }

    /// <summary>Adds a message, joining it to the last if both are movement, the volume or what to watch, so a slow moment doesn't leave a trail to catch up on.</summary>
    internal static void Merge(List<Message> batch, Message message)
    {
        Message? joined = (batch.LastOrDefault(), message) switch
        {
            (Message.Move a, Message.Move b) when Fits(a.Dx + b.Dx) && Fits(a.Dy + b.Dy) => new Message.Move((short)(a.Dx + b.Dx), (short)(a.Dy + b.Dy)),
            (Message.Wheel a, Message.Wheel b) when Fits(a.Dx + b.Dx) && Fits(a.Dy + b.Dy) => new Message.Wheel((short)(a.Dx + b.Dx), (short)(a.Dy + b.Dy)),
            (Message.Watch, Message.Watch) or (Message.SetVolume, Message.SetVolume) => message,
            _ => null,
        };
        if (joined is null)
            batch.Add(message);
        else
            batch[^1] = joined;

        static bool Fits(int value) => value is >= short.MinValue and <= short.MaxValue;
    }

    private async Task ReadAsync(SslStream tls, ChannelWriter<Message> outgoing, CancellationToken cancel)
    {
        while (true)
        {
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            silence.CancelAfter(SilenceTimeout);
            var message = await Message.ReadAsync(tls, silence.Token, withViews: true);
            if (message is null)
                return;
            if (message is Message.Pointer or Message.PointerShape)
                Pointed?.Invoke(message);
            if (message is Message.Apps or Message.AppIcon)
                AppsChanged?.Invoke(message);
            if (message is Message.Clips or Message.ClipPicture or Message.ClipText)
                ClipsChanged?.Invoke(message);
            if (message is Message.Sound sound)
                SoundChanged?.Invoke(sound);
            if (message is not Message.View view)
                continue;
            Viewed?.Invoke(view);
            outgoing.TryWrite(new Message.Seen());
        }
    }

    private static async Task PingAsync(ChannelWriter<Message> outgoing, CancellationToken cancel)
    {
        while (true)
        {
            await Task.Delay(PingEvery, cancel);
            outgoing.TryWrite(new Message.Ping(Environment.TickCount64));
        }
    }

    private void Remember(KnownPc pc, CancellationToken cancel) => onUi(() =>
    {
        if (cancel.IsCancellationRequested)
            return;
        settings.KnownPcs = [pc, .. settings.KnownPcs.Where(p => p.Fingerprint != pc.Fingerprint)];
        settings.LastPc = pc.Fingerprint;
    });

    private void Report(LinkStatus status, CancellationToken cancel) => onUi(() =>
    {
        if (!cancel.IsCancellationRequested)
            Set(status);
    });

    private void Set(LinkStatus status)
    {
        Status = status;
        StatusChanged?.Invoke();
    }

    // A timeout of ours counts: callers check their own cancellation first.
    private static bool IsNetwork(Exception e) => e is IOException or SocketException or AuthenticationException or OperationCanceledException or ObjectDisposedException;
}
