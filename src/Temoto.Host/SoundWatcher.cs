using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Tells one phone how loud the PC is, for as long as it wants to know, and turns it up or down for it.</summary>
internal sealed class SoundWatcher(Func<ISound> open, Func<Message, CancellationToken, Task> send)
{
    private const int EveryMs = 200;

    private readonly SemaphoreSlim _changed = new(0);
    private readonly Lock _lock = new();
    private bool _isWanted;
    private int? _volume;
    private bool? _muted, _microphoneMuted;

    /// <summary>A <see cref="Message.WatchSound"/>, <see cref="Message.SetVolume"/> or <see cref="Message.SetMuted"/>. Of several of a kind only the last counts.</summary>
    public void Take(Message message)
    {
        lock (_lock)
        {
            switch (message)
            {
                case Message.WatchSound watch:
                    _isWanted = watch.On;
                    break;
                case Message.SetVolume set:
                    _volume = set.Percent;
                    break;
                case Message.SetMuted { IsMicrophone: true } set:
                    _microphoneMuted = set.Muted;
                    break;
                case Message.SetMuted set:
                    _muted = set.Muted;
                    break;
            }
            if (_changed.CurrentCount == 0)
                _changed.Release();
        }
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        ISound? sound = null;
        Message.Sound? told = null;
        while (true)
        {
            bool isWanted;
            int? volume;
            bool? muted, microphoneMuted;
            lock (_lock)
            {
                (isWanted, volume, muted, microphoneMuted) = (_isWanted, _volume, _muted, _microphoneMuted);
                (_volume, _muted, _microphoneMuted) = (null, null, null);
            }
            if (volume is not null || muted is not null || microphoneMuted is not null || isWanted)
                sound ??= open();
            if (volume is { } percent)
                sound!.SetVolume(percent);
            if (muted is { } mute)
                sound!.SetMuted(false, mute);
            if (microphoneMuted is { } muteMicrophone)
                sound!.SetMuted(true, muteMicrophone);
            if (!isWanted)
            {
                told = null;
                await _changed.WaitAsync(cancel);
                continue;
            }
            var now = sound!.Read();
            if (now != told)
                await send(told = now, cancel);
            await _changed.WaitAsync(EveryMs, cancel);
        }
    }
}
