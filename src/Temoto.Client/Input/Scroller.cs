using Avalonia;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client.Input;

/// <summary>Turns a dragging finger into wheel turns, rolling on after a flick.</summary>
public sealed class Scroller(Action<Message> send, ClientSettings settings, double notchDip)
{
    private const double GlideFrom = 0.35, GlideUntil = 0.03; // DIP per ms
    private const double GlideDecayMs = 325;
    private const long StaleMs = 60;

    private Vector _velocity, _owed;
    private long _last;
    private bool _dragging;

    public bool IsGliding { get; private set; }

    public void Start(long now)
    {
        (_velocity, _owed, _last) = (default, default, now);
        (_dragging, IsGliding) = (true, false);
    }

    /// <param name="by">Finger movement in DIP; down and right are positive, and scroll down and right.</param>
    public void Drag(Vector by, long now)
    {
        if (!_dragging)
            return;
        var ms = Math.Max(1, now - _last);
        _last = now;
        _velocity = _velocity * 0.6 + by / ms * 0.4;
        Scroll(by);
    }

    public void Stop(long now, bool glide)
    {
        if (!_dragging)
            return;
        _dragging = false;
        // A finger that rested before lifting meant to stop.
        IsGliding = glide && now - _last < StaleMs && _velocity.Length > GlideFrom;
        _last = now;
    }

    public void Halt() => (_dragging, IsGliding) = (false, false);

    public void Tick(long now)
    {
        if (!IsGliding)
            return;
        var ms = Math.Clamp(now - _last, 0, 100);
        _last = now;
        Scroll(_velocity * ms);
        _velocity *= Math.Exp(-ms / GlideDecayMs);
        if (_velocity.Length < GlideUntil)
            IsGliding = false;
    }

    private void Scroll(Vector by)
    {
        _owed += by * (120 / notchDip * settings.ScrollSpeed);
        var step = settings.SmoothScroll ? 20 : 120;
        var x = (int)(_owed.X / step) * step;
        var y = (int)(_owed.Y / step) * step;
        if (x == 0 && y == 0)
            return;
        _owed -= new Vector(x, y);
        send(new Message.Wheel(Clamp(x), Clamp(-y))); // Windows' wheel is positive up
    }

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
