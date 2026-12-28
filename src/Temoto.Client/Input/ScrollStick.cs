using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client.Input;

/// <summary>
/// The scroll bar's dot: it glides to the finger, and while held there scrolls steadily, faster the farther it is
/// from the middle. Let go, scrolling stops at once and it glides back. Positions run from -1 (top) to 1 (bottom).
/// </summary>
public sealed class ScrollStick(Action<Message> send, ClientSettings settings)
{
    private const double FastestNotches = 25; // a second, at an end
    private const double DeadZone = 0.06;
    private const double GlideMs = 55;
    private const double Settled = 0.002;

    private double _target, _owed;
    private long _last;

    public double Position { get; private set; }
    public bool IsHeld { get; private set; }
    public bool IsActive => IsHeld || Position != 0;
    /// <summary>Notches scrolled in all, for the ridges behind the dot.</summary>
    public double Travelled { get; private set; }

    public void Hold(double at, long now)
    {
        if (!IsActive)
            _last = now;
        if (!IsHeld)
            _owed = 0;
        IsHeld = true;
        _target = Math.Clamp(at, -1, 1);
    }

    public void LetGo() => (IsHeld, _target) = (false, 0);

    public void Tick(long now)
    {
        if (!IsActive)
            return;
        var ms = Math.Clamp(now - _last, 0, 100);
        _last = now;
        Position += (_target - Position) * (1 - Math.Exp(-ms / GlideMs));
        if (Math.Abs(_target - Position) < Settled)
            Position = _target;
        if (!IsHeld)
            return;

        // By where the dot is, not the finger, so the speed eases in with it.
        var speed = Math.Max(0, Math.Abs(Position) - DeadZone) / (1 - DeadZone) * Math.Sign(Position);
        var notches = speed * FastestNotches * settings.ScrollSpeed * ms / 1000;
        Travelled += notches;
        _owed += notches * 120;
        var step = settings.SmoothScroll ? 20 : 120;
        var units = (int)(_owed / step) * step;
        if (units == 0)
            return;
        _owed -= units;
        send(new Message.Wheel(0, (short)Math.Clamp(-units, short.MinValue, short.MaxValue))); // Windows' wheel is positive up
    }
}
