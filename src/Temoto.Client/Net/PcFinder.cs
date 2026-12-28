using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Temoto.Protocol;

namespace Temoto.Client.Net;

public sealed record FoundPc(string Fingerprint, string Name, string Host, int Port);

/// <summary>Asks the local network which PCs run Temoto.</summary>
public static class PcFinder
{
    private static readonly TimeSpan ListenFor = TimeSpan.FromMilliseconds(1500);
    private const int Questions = 3;

    /// <summary>Yields each PC once, as it answers.</summary>
    public static async IAsyncEnumerable<FoundPc> FindAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(ListenFor);
        _ = AskAsync(udp, stop.Token);

        var seen = new HashSet<string>();
        while (true)
        {
            UdpReceiveResult answer;
            try
            {
                answer = await udp.ReceiveAsync(stop.Token);
            }
            catch (OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
                yield break;
            }
            catch (SocketException)
            {
                continue;
            }
            if (Discovery.ReadAnswer(answer.Buffer) is { } pc && seen.Add(pc.Fingerprint))
                yield return new FoundPc(pc.Fingerprint, pc.Name, answer.RemoteEndPoint.Address.ToString(), pc.Port);
        }
    }

    private static async Task AskAsync(UdpClient udp, CancellationToken cancel)
    {
        try
        {
            var targets = Targets();
            // More than once, as Wi-Fi doesn't resend a lost broadcast.
            for (var i = 0; i < Questions; i++)
            {
                foreach (var target in targets)
                {
                    try
                    {
                        await udp.SendAsync(Discovery.Question, new IPEndPoint(target, Discovery.UdpPort), cancel);
                    }
                    catch (SocketException)
                    {
                        // No way out through that network.
                    }
                }
                await Task.Delay(300, cancel);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private static List<IPAddress> Targets()
    {
        List<IPAddress> targets = [IPAddress.Broadcast];
        try
        {
            foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up || network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (var address in network.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork || address.PrefixLength is <= 0 or >= 31)
                        continue;
                    var bytes = address.Address.GetAddressBytes();
                    var mask = uint.MaxValue << (32 - address.PrefixLength);
                    var broadcast = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes) | ~mask;
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, broadcast);
                    targets.Add(new IPAddress(bytes));
                }
            }
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException)
        {
            // Android may not say; the general broadcast still goes out.
        }
        return targets;
    }
}
