using System.Diagnostics;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Keeps one phone supplied with pictures of the screen, for as long as it wants them and no faster than it takes them.</summary>
internal sealed class Viewer(Func<IScreenView> open, Func<bool> isAllowed, Func<Message, CancellationToken, Task> send)
{
    private const int EveryMs = 33, PointEveryMs = 8;
    /// <summary>How many may be on their way: with one more than is being looked at, the network's delay doesn't slow it all down.</summary>
    private const int Ahead = 2;

    private readonly SemaphoreSlim _room = new(Ahead, Ahead);
    private readonly SemaphoreSlim _changed = new(0), _pointing = new(0);
    private volatile IScreenView? _screen;
    private volatile Message.Watch _want = new(0, 0);

    /// <summary>What the phone wants to see from now on.</summary>
    public void Watch(Message.Watch want)
    {
        _want = want;
        if (_changed.CurrentCount == 0)
            _changed.Release();
        if (_pointing.CurrentCount == 0)
            _pointing.Release();
    }

    /// <summary>The phone has one more.</summary>
    public void Seen()
    {
        if (_room.CurrentCount < Ahead)
            _room.Release();
    }

    public Task RunAsync(CancellationToken cancel) => Task.WhenAll(ShowAsync(cancel), PointAsync(cancel));

    /// <summary>Says where the pointer is as often as Windows' timers allow, some sixty times a second: too little to need an answer.</summary>
    private async Task PointAsync(CancellationToken cancel)
    {
        while (true)
        {
            if (_want.IsNothing || _want.How != Viewing.Pointed)
            {
                await _pointing.WaitAsync(cancel);
                continue;
            }
            if (isAllowed() && _screen is { } screen)
            {
                foreach (var news in screen.Pointer())
                    await send(news, cancel);
            }
            await Task.Delay(PointEveryMs, cancel);
        }
    }

    private async Task ShowAsync(CancellationToken cancel)
    {
        try
        {
            var wasEmpty = false;
            while (true)
            {
                var want = _want;
                if (want.IsNothing)
                {
                    _screen?.Dispose();
                    (_screen, wasEmpty) = (null, false);
                    await _changed.WaitAsync(cancel);
                    continue;
                }
                await _room.WaitAsync(cancel);
                var began = Stopwatch.GetTimestamp();
                var view = isAllowed() ? (_screen ??= open()).Next(want.Width, want.Height, withPointer: want.How != Viewing.Pointed) : Message.View.TurnedOff;
                if (want.How == Viewing.Centered && view?.Mouse is not null)
                    view = view with { Mouse = null }; // an earlier phone, which would hang up
                if (view is null || (view.Image.Length == 0 && wasEmpty))
                {
                    _room.Release();
                }
                else
                {
                    wasEmpty = view.Image.Length == 0;
                    await send(view, cancel);
                }
                await Task.Delay(Math.Max(1, EveryMs - (int)Stopwatch.GetElapsedTime(began).TotalMilliseconds), cancel);
            }
        }
        finally
        {
            _screen?.Dispose();
        }
    }
}
