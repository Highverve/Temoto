using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Temoto.Client.Deck;

/// <summary>Holds ordinary controls upright, turned like the deck, and turns them smoothly when that changes.</summary>
public sealed class TurnHost : Decorator
{
    private const double TurnMs = 380;

    private readonly Stopwatch _since = new();
    private readonly RotateTransform _turn = new();
    private int _angle;
    private double _from;
    private bool _isTicking;

    public int Angle
    {
        get => _angle;
        set
        {
            if (_angle == value)
                return;
            _from = value - Turn.Shortest(_turn.Angle, value);
            _angle = value;
            _since.Restart();
            InvalidateMeasure();
            Tick();
        }
    }

    /// <summary>Turns at once, as when the window itself turned.</summary>
    public void Snap(int angle)
    {
        _angle = angle;
        _since.Reset();
        InvalidateMeasure();
        Tick();
    }

    protected override Size MeasureOverride(Size available)
    {
        Child?.Measure(Turn.Canvas(available, _angle));
        return available;
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is null)
            return size;
        Child.RenderTransform = _turn;
        Child.RenderTransformOrigin = RelativePoint.Center;
        Child.Arrange(new Rect(size).CenterRect(new Rect(Turn.Canvas(size, _angle))));
        return size;
    }

    private void Tick()
    {
        var t = _since.IsRunning ? Math.Clamp(_since.ElapsedMilliseconds / TurnMs, 0, 1) : 1;
        _turn.Angle = t >= 1 ? _angle : _from + (_angle - _from) * (t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2);
        if (t >= 1 || _isTicking)
            return;
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            _turn.Angle = _angle;
            return;
        }
        _isTicking = true;
        top.RequestAnimationFrame(_ =>
        {
            _isTicking = false;
            Tick();
        });
    }
}
