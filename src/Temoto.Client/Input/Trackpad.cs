using Avalonia;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client.Input;

/// <summary>
/// One finger moves; a tap clicks, with two fingers right-clicks, with three middle-clicks; a tap then
/// straight away a drag drags; two fingers scroll. Positions are in DIP, times in ms.
/// </summary>
public sealed class Trackpad(Action<Message> send, ModifierKeys modifiers, ClientSettings settings)
{
    private const double Slop = 5;
    private const long TapMs = 220;
    /// <summary>How long a tap's button stays down, waiting to become a drag.</summary>
    private const long DragWaitMs = 160;
    private const double PixelsPerDip = 1.5;

    private enum Mode { Undecided, Moving, Scrolling, Spent }

    private readonly Dictionary<long, Point> _fingers = [];
    private Mode _mode;
    private int _most;
    private long _began, _lastMove;
    private Vector _total, _owed;
    private bool? _vertical;
    private long? _releaseAt;
    private bool _dragging;

    public Scroller Scroller { get; } = new(send, settings, notchDip: 34);

    public bool NeedsTicks => Scroller.IsGliding || _releaseAt is not null;

    public void Down(long finger, Point at, long now)
    {
        Tick(now);
        if (_fingers.Count == 0)
        {
            (_mode, _most, _began, _lastMove, _total, _vertical) = (Mode.Undecided, 0, now, now, default, null);
            Scroller.Halt();
            if (_releaseAt is not null)
                (_releaseAt, _dragging) = (null, true); // the tap's button is still down: hold on to it
        }
        _fingers[finger] = at;
        _most = Math.Max(_most, _fingers.Count);
        if (_most == 2 && _mode is Mode.Undecided or Mode.Moving && !_dragging)
            (_mode, _total) = (Mode.Undecided, default);
    }

    public void Move(long finger, Point at, long now)
    {
        if (!_fingers.TryGetValue(finger, out var from))
            return;
        _fingers[finger] = at;
        var by = (at - from) / _fingers.Count; // what the middle of the fingers did
        _total += by;
        if (_mode == Mode.Undecided && _total.Length > Slop)
            Decide(now);
        else if (_mode == Mode.Moving)
            Point(by, now);
        else if (_mode == Mode.Scrolling)
            Scroll(by, now);
    }

    public void Up(long finger, long now)
    {
        if (!_fingers.Remove(finger))
            return;
        if (_mode == Mode.Scrolling)
        {
            Scroller.Stop(now, glide: !modifiers.HasShortcut && !modifiers.IsShifted);
            modifiers.End();
            _mode = Mode.Spent;
        }
        else if (_mode == Mode.Moving)
        {
            _mode = Mode.Spent; // the last of several fingers lifting mustn't nudge the pointer
        }
        if (_fingers.Count > 0)
            return;

        var tapped = _mode == Mode.Undecided && now - _began <= TapMs && settings.TapToClick;
        if (_dragging)
        {
            _dragging = false;
            SetLeft(false);
            if (tapped)
                TapLeft(now); // it wasn't a drag but a double tap
        }
        else if (tapped)
        {
            if (_most == 1)
                TapLeft(now);
            else
                Click(_most == 2 ? MouseButton.Right : MouseButton.Middle);
        }
    }

    public void Tick(long now)
    {
        Scroller.Tick(now);
        if (_releaseAt <= now)
        {
            _releaseAt = null;
            SetLeft(false);
        }
    }

    /// <summary>Drops everything under way.</summary>
    public void Cancel()
    {
        if (_dragging || _releaseAt is not null)
            SetLeft(false);
        if (_mode == Mode.Scrolling)
            modifiers.End();
        (_dragging, _releaseAt, _mode) = (false, null, Mode.Spent);
        _fingers.Clear();
        Scroller.Halt();
    }

    private void Decide(long now)
    {
        _lastMove = now;
        if (_fingers.Count == 1 && (_most == 1 || _dragging))
        {
            _mode = Mode.Moving;
        }
        else if (_fingers.Count == 2)
        {
            _mode = Mode.Scrolling;
            _vertical = Math.Abs(_total.Y) >= Math.Abs(_total.X);
            modifiers.Begin();
            Scroller.Start(now);
        }
        else
        {
            _mode = Mode.Spent;
        }
    }

    private void Point(Vector by, long now)
    {
        var speed = by.Length / Math.Max(1, now - _lastMove); // DIP per ms
        _lastMove = now;
        var gain = PixelsPerDip * settings.PointerSpeed * (1 + settings.Acceleration * 3 * Math.Clamp((speed - 0.15) / 1.5, 0, 1));
        _owed += by * gain;
        var (x, y) = ((int)_owed.X, (int)_owed.Y);
        if (x == 0 && y == 0)
            return;
        _owed -= new Vector(x, y);
        send(new Message.Move((short)Math.Clamp(x, short.MinValue, short.MaxValue), (short)Math.Clamp(y, short.MinValue, short.MaxValue)));
    }

    private void Scroll(Vector by, long now)
    {
        by = _vertical == true ? by.WithX(0) : by.WithY(0);
        // The page follows the fingers, as on the phone itself.
        Scroller.Drag(settings.InvertTwoFingerScroll ? by : -by, now);
    }

    private void TapLeft(long now)
    {
        if (!settings.TapAndDrag)
        {
            Click(MouseButton.Left);
            return;
        }
        SetLeft(true);
        _releaseAt = now + DragWaitMs;
    }

    private void SetLeft(bool down)
    {
        if (down)
            modifiers.Begin();
        send(new Message.Button(MouseButton.Left, down));
        if (!down)
            modifiers.End();
    }

    private void Click(MouseButton button)
    {
        modifiers.Begin();
        send(new Message.Button(button, true));
        send(new Message.Button(button, false));
        modifiers.End();
    }
}
