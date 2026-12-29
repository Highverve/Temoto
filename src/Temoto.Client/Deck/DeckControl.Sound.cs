using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

// The PC's volume: a slider, and a button at its quiet end to mute that and one for the microphone.
public sealed partial class DeckControl
{
    /// <summary>For how long after a change here the PC's word on it may still be of before that.</summary>
    private const long SoundSettleMs = 600;
    private const double VolumeMs = 45, LeastVolumeSlide = 160;

    private Message.Sound? _sound;
    private bool _isWatchingSound;
    /// <summary>The finger on the slider, and how loud it was there then.</summary>
    private (Touch Touch, double From)? _volumeTouch;
    /// <summary>0 to 1: what it was last set to here, and what the slider shows on its way there.</summary>
    private double _volumeWanted, _volumeShown;
    private long _volumeSetAt = -10_000;

    /// <summary>The PC's volume, from any thread.</summary>
    public void ShowSound(Message.Sound news) => Dispatcher.UIThread.Post(() =>
    {
        if (!_isWatchingSound)
            return;
        if (_sound is null)
            _volumeShown = (news.Percent ?? 0) / 100.0;
        _sound = news;
        Wake();
        InvalidateVisual();
    });

    /// <summary>Tells the PC whether its volume is in sight, if that changed.</summary>
    private void WatchSound()
    {
        var isWanted = _status is { IsConnected: true, HasSound: true } && !IsCovered && Side.Shows(DeckGroup.Volume);
        if (isWanted == _isWatchingSound)
            return;
        _isWatchingSound = isWanted;
        if (_status.IsConnected)
            _send(new Message.WatchSound(isWanted));
    }

    private void ForgetSound() => (_sound, _isWatchingSound, _volumeTouch) = (null, false, null);

    private double Volume => _volumeTouch is not null || Now - _volumeSetAt < SoundSettleMs ? _volumeWanted : (_sound?.Percent ?? 0) / 100.0;

    private void PressVolume(Touch touch)
    {
        if (_volumeTouch is not null || _sound?.Percent is null)
        {
            touch.IsDone = true;
            return;
        }
        _volumeWanted = Volume;
        _volumeTouch = (touch, _volumeWanted);
        if (_settings.Haptics)
            _platform.Haptic();
    }

    /// <summary>By how far the finger goes, not to where it is: a stray touch can't make it blare.</summary>
    private void SlideVolume(Touch touch)
    {
        if (_volumeTouch is not var (mine, from) || mine != touch)
            return;
        var r = touch.On.Place.Bounds;
        var by = IsLying(r) ? touch.Last.X - touch.Start.X : touch.Start.Y - touch.Last.Y;
        var to = Math.Clamp(from + by / Math.Max(LeastVolumeSlide, Length(r)), 0, 1);
        var isNew = Percent(to) != Percent(_volumeWanted);
        _volumeWanted = to;
        if (isNew)
        {
            _send(new Message.SetVolume((byte)Percent(to)));
            _sound = _sound! with { Muted = _sound.Muted && Percent(to) == 0 }; // the PC says so too, in a moment
        }
        Wake();
        InvalidateVisual();
    }

    private static int Percent(double volume) => (int)Math.Round(volume * 100);

    private void EndVolume(Touch touch)
    {
        if (_volumeTouch?.Touch != touch)
            return;
        (_volumeTouch, _volumeSetAt) = (null, Now);
        Wake();
    }

    private void ToggleMute(bool isMicrophone)
    {
        if (_sound is null || (isMicrophone ? _sound.Microphone == Microphone.None : _sound.Percent is null))
            return;
        var muted = isMicrophone ? _sound.Microphone == Microphone.On : !_sound.Muted;
        _send(new Message.SetMuted(isMicrophone, muted));
        _sound = isMicrophone ? _sound with { Microphone = muted ? Microphone.Muted : Microphone.On } : _sound with { Muted = muted };
        InvalidateVisual();
    }

    private bool MoveSound(long now, double passed)
    {
        var to = Volume;
        var isSettling = now - _volumeSetAt < SoundSettleMs + 40;
        if (_volumeShown == to)
            return isSettling;
        _volumeShown = Math.Abs(to - _volumeShown) < 0.002 ? to : _volumeShown + (to - _volumeShown) * Ease.Toward(passed, VolumeMs);
        return true;
    }

    private void DrawVolume(DrawingContext context, Rect r)
    {
        const double round = 14;
        Fill(context, See(_palette.SpecialKey, 0.5), r, round);
        var problem = !_status.IsConnected ? "Not connected" : !_status.HasSound ? "Update Temoto on the PC" : _sound is { Percent: null } ? "No speakers" : null;
        if (problem is not null)
        {
            using (context.PushTransform(Matrix.CreateRotation(IsLying(r) ? 0 : -Math.PI / 2) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
                Write(context, problem, default, 13, _palette.Muted, Length(r) - 12);
            return;
        }
        if (_sound is null)
            return;
        var color = _sound.Muted ? Palette.Mix(_palette.SpecialKey, _palette.Muted, 0.5) : _palette.Accent;
        var full = Length(r) * _volumeShown;
        var filled = IsLying(r) ? r.WithWidth(full) : new Rect(r.X, r.Bottom - full, r.Width, full);
        using (context.PushClip(new RoundedRect(r, round)))
            context.FillRectangle(Brush(color), filled);
        var isCovered = _volumeShown > 0.5;
        Write(context, _sound.Muted ? "Muted" : $"{Percent(Volume)}", r.Center, 15, isCovered && !_sound.Muted ? _palette.OnAccent : _palette.Text, r.Width - 8);
    }

    private void DrawMute(DrawingContext context, Rect r, bool isMicrophone, double heat, double swell)
    {
        var isThere = _sound is not null && (isMicrophone ? _sound.Microphone != Microphone.None : _sound.Percent is not null);
        var isMuted = isThere && (isMicrophone ? _sound!.Microphone == Microphone.Muted : _sound!.Muted);
        Fill(context, Palette.Mix(See(_palette.Key, 0.35), _palette.Accent, Math.Max(heat, isMuted ? 0.45 : 0)), r, 10);
        var icon = isMicrophone ? isMuted ? Icon.MicrophoneOff : Icon.Microphone : isMuted ? Icon.SpeakerOff : Icon.Speaker;
        DrawIcon(context, icon, r.Center, 23 * swell, Palette.Mix(!isThere ? WithAlpha(_palette.Muted, 0.4) : _palette.Text, _palette.OnAccent, heat));
    }
}
