using System.Net;
using Temoto.Host;

namespace Temoto.Tests;

public sealed class HostLogTests
{
    private static readonly IPAddress Home = IPAddress.Parse("10.0.0.1");

    [Fact]
    public void A_line_each_and_a_new_file_once_it_is_big()
    {
        using var folder = new TempFolder();
        var log = new HostLog(folder.Path);
        log.Write("Pixel\r\n2026 connected");
        Assert.EndsWith("  Pixel  2026 connected", Assert.Single(File.ReadAllLines(log.Path)));

        File.WriteAllText(log.Path, new string('x', (int)HostLog.Largest + 1));
        log.Write("after");
        Assert.EndsWith("  after", Assert.Single(File.ReadAllLines(log.Path)));
        Assert.Equal(2, Directory.GetFiles(folder.Path).Length);
    }

    [Fact]
    public async Task Tells_when_the_router_stops_and_starts_answering()
    {
        List<string> told = [];
        IReadOnlyList<IPAddress> routers = [Home];
        var (answers, screensaver) = (true, false);
        var keeper = new NetworkKeeper(told.Add, () => routers, (_, _) => Task.FromResult(answers), () => screensaver, TimeSpan.FromMilliseconds(1));
        async Task<string[]> LookAsync(int times)
        {
            told.Clear();
            for (var i = 0; i < times; i++)
                await keeper.LookAsync(default);
            return [.. told];
        }

        Assert.Equal(["Connected to a network"], await LookAsync(3));
        answers = false;
        Assert.Empty(await LookAsync(NetworkKeeper.MissesToTell - 1));
        Assert.StartsWith("The router stopped", Assert.Single(await LookAsync(5)));
        answers = true;
        Assert.StartsWith("The router answers again", Assert.Single(await LookAsync(5)));
        screensaver = true;
        Assert.Equal(["Screensaver on"], await LookAsync(3));
        screensaver = false;
        Assert.Equal(["Screensaver off"], await LookAsync(3));
        routers = [];
        Assert.Equal(["No network"], await LookAsync(3));
    }

    [Fact]
    public async Task A_router_that_never_answers_is_told_of_once()
    {
        List<string> told = [];
        var keeper = new NetworkKeeper(told.Add, () => [Home], (_, _) => Task.FromResult(false), () => false, TimeSpan.FromMilliseconds(1));
        for (var i = 0; i < 20; i++)
            await keeper.LookAsync(default);
        Assert.Equal(2, told.Count);
        Assert.StartsWith("The router doesn't answer pings", told[1]);
    }
}
