using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Temoto.Client;

/// <summary>
/// Scrolls a page by dragging it, whichever way the page is turned. Avalonia's own touch scrolling follows the
/// window's up and down, so on a turned page it goes sideways.
/// </summary>
internal sealed class PanScroll
{
    private const double Slop = 9, DecayMs = 325, StillBelow = 0.03;
    private const long StaleMs = 60;

    private readonly ScrollViewer _view;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int? _finger;
    private bool _isPanning;
    private Point _start, _last;
    private double _velocity;
    private long _lastAt;
    private bool _isGliding;

    public PanScroll(ScrollViewer view)
    {
        _view = view;
        view.TemplateApplied += (_, _) => view.LayoutUpdated += TurnOffBuiltIn;
        view.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        view.AddHandler(InputElement.PointerMovedEvent, Moved, RoutingStrategies.Tunnel, handledEventsToo: true);
        view.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>To the top, at once.</summary>
    public void Reset()
    {
        (_finger, _isPanning, _isGliding) = (null, false, false);
        _view.Offset = default;
    }

    private void TurnOffBuiltIn(object? sender, EventArgs e)
    {
        if (_view.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault() is not { } presenter)
            return;
        _view.LayoutUpdated -= TurnOffBuiltIn;
        foreach (var recognizer in presenter.GestureRecognizers.OfType<ScrollGestureRecognizer>())
        {
            recognizer.SetValue(ScrollGestureRecognizer.CanVerticallyScrollProperty, false);
            recognizer.SetValue(ScrollGestureRecognizer.CanHorizontallyScrollProperty, false);
        }
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        // Not from a grip: that drags what it's on.
        if (_finger is not null || (e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is Control { Tag: "grip" }) == true)
            return;
        (_finger, _isPanning, _isGliding, _velocity) = (e.Pointer.Id, false, false, 0);
        _start = _last = e.GetPosition(_view);
        _lastAt = _clock.ElapsedMilliseconds;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (_finger != e.Pointer.Id)
            return;
        var at = e.GetPosition(_view);
        if (!_isPanning)
        {
            Vector by = at - _start;
            if (by.Length < Slop)
                return;
            if (Math.Abs(by.X) > Math.Abs(by.Y))
            {
                _finger = null; // a slider's, or nothing
                return;
            }
            _isPanning = true;
            _last = at;
            _lastAt = _clock.ElapsedMilliseconds;
            e.Pointer.Capture(_view); // from the button under it, which then isn't pressed
        }
        var now = _clock.ElapsedMilliseconds;
        var moved = _last.Y - at.Y;
        _velocity = _velocity * 0.6 + moved / Math.Max(1, now - _lastAt) * 0.4;
        (_last, _lastAt) = (at, now);
        Scroll(moved);
        e.Handled = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_finger != e.Pointer.Id)
            return;
        _finger = null;
        if (!_isPanning)
            return;
        _isPanning = false;
        e.Handled = true;
        e.Pointer.Capture(null);
        var now = _clock.ElapsedMilliseconds;
        _isGliding = now - _lastAt < StaleMs;
        _lastAt = now;
        Glide();
    }

    private void Glide()
    {
        if (!_isGliding || Math.Abs(_velocity) < StillBelow || TopLevel.GetTopLevel(_view) is not { } top)
            return;
        top.RequestAnimationFrame(_ =>
        {
            if (!_isGliding)
                return;
            var now = _clock.ElapsedMilliseconds;
            var ms = Math.Min(now - _lastAt, 100);
            _lastAt = now;
            _velocity *= Math.Exp(-ms / DecayMs);
            // At an end nothing would be redrawn, and no more frames come: done there.
            _isGliding = Scroll(_velocity * ms) || ms == 0;
            Glide();
        });
    }

    private bool Scroll(double by)
    {
        var before = _view.Offset;
        _view.Offset = before.WithY(Math.Clamp(before.Y + by, 0, Math.Max(0, _view.Extent.Height - _view.Viewport.Height)));
        return _view.Offset != before;
    }
}
