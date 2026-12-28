using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Tells one phone of the open apps, for as long as it wants them, whenever they change.</summary>
internal sealed class AppsWatcher(Func<IOpenApps> open, Func<bool> isAllowed, Func<Message, CancellationToken, Task> send)
{
    private const int EveryMs = 300;

    private readonly SemaphoreSlim _changed = new(0);
    private readonly Lock _lock = new();
    private volatile bool _isWanted;
    private uint? _show;

    public void Watch(bool isWanted)
    {
        _isWanted = isWanted;
        Hurry();
    }

    /// <summary>Brings a window to the front, if the phone may see it at all.</summary>
    public void Show(uint window)
    {
        lock (_lock)
            _show = window;
        Hurry();
    }

    private void Hurry()
    {
        lock (_lock)
        {
            if (_changed.CurrentCount == 0)
                _changed.Release();
        }
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        IOpenApps? apps = null;
        Message.Apps? told = null;
        HashSet<ushort> pictured = [];
        while (true)
        {
            if (!_isWanted)
            {
                told = null;
                await _changed.WaitAsync(cancel);
                continue;
            }
            uint? show;
            lock (_lock)
                (show, _show) = (_show, null);
            var now = Message.Apps.TurnedOff;
            if (isAllowed())
            {
                apps ??= open();
                if (show is { } window)
                    apps.Show(window);
                now = apps.List();
            }
            if (!now.Equals(told))
            {
                await send(told = now, cancel);
                foreach (var app in now.Open.Where(a => pictured.Add(a.Id)))
                    await send(new Message.AppIcon(app.Id, apps!.Icon(app.Id)), cancel);
            }
            await _changed.WaitAsync(EveryMs, cancel);
        }
    }
}
