using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Temoto.Host;

/// <summary>
/// Pings the router every few seconds. On an idle PC the Wi-Fi adapter may doze and miss a phone that calls;
/// a little traffic is meant to keep it up. Notes when the router stops answering, and when this program was held up.
/// </summary>
internal sealed partial class NetworkKeeper(Action<string> log, Func<IReadOnlyList<IPAddress>> routers, Func<IPAddress, CancellationToken, Task<bool>> ping, Func<bool> isScreensaverOn, TimeSpan every)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    /// <summary>One lost ping is nothing on Wi-Fi.</summary>
    internal const int MissesToTell = 3;

    private sealed class Router
    {
        public bool HasAnswered;
        public int Misses;
        public long LastAnswer;
    }

    private readonly Dictionary<IPAddress, Router> _routers = [];
    private bool? _hasNetwork;
    private bool _isScreensaverOn;

    public NetworkKeeper(Action<string> log) : this(log, Routers, PingAsync, IsScreensaverOn, Every)
    {
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        while (true)
        {
            var began = Stopwatch.GetTimestamp();
            await LookAsync(cancel);
            await Task.Delay(every, cancel);
            // Much longer than a round takes: the PC slept, or Windows didn't let this program run.
            var took = Stopwatch.GetElapsedTime(began);
            if (took > every + TimeSpan.FromSeconds(15))
                log($"Temoto didn't run for about {(took - every).TotalSeconds:0} s: the PC slept, or Windows held it up");
        }
    }

    internal async Task LookAsync(CancellationToken cancel)
    {
        var isOn = isScreensaverOn();
        if (isOn != _isScreensaverOn)
            log((_isScreensaverOn = isOn) ? "Screensaver on" : "Screensaver off");

        var now = routers();
        if (now.Count > 0 != _hasNetwork)
            log((_hasNetwork = now.Count > 0) == true ? "Connected to a network" : "No network");
        foreach (var gone in _routers.Keys.Except(now).ToList())
            _routers.Remove(gone);
        await Task.WhenAll(now.Select(address =>
        {
            if (!_routers.TryGetValue(address, out var router))
                _routers[address] = router = new Router();
            return LookAtAsync(address, router, cancel);
        }).ToList());
    }

    private async Task LookAtAsync(IPAddress address, Router router, CancellationToken cancel)
    {
        if (await ping(address, cancel))
        {
            if (router.Misses >= MissesToTell && router.HasAnswered)
                log($"The router answers again, after {Stopwatch.GetElapsedTime(router.LastAnswer).TotalSeconds:0} s");
            (router.HasAnswered, router.Misses, router.LastAnswer) = (true, 0, Stopwatch.GetTimestamp());
        }
        else if (++router.Misses == MissesToTell)
        {
            log(router.HasAnswered ? "The router stopped answering: this PC's network is down or asleep" : "The router doesn't answer pings, so this log can't tell when the network is down");
        }
    }

    private static async Task<bool> PingAsync(IPAddress address, CancellationToken cancel)
    {
        try
        {
            using var ping = new Ping();
            return (await ping.SendPingAsync(address, TimeSpan.FromSeconds(2), cancellationToken: cancel)).Status == IPStatus.Success;
        }
        catch (PingException)
        {
            return false;
        }
    }

    private static List<IPAddress> Routers()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                .Distinct()];
        }
        catch (NetworkInformationException)
        {
            return []; // changing right now
        }
    }

    private static bool IsScreensaverOn()
    {
        const uint isRunning = 0x72;
        return SystemParametersInfo(isRunning, 0, out var on, 0) && on != 0;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SystemParametersInfo(uint what, uint value, out int result, uint how);
}
