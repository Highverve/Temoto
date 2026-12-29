using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

/// <summary>The PC's screen around its mouse, behind the fingers on the pad, and the bar that zooms it.</summary>
public sealed partial class DeckControl
{
    private const double LeastZoom = 0.25, MostZoom = 4, ZoomEnd = 44, ZoomThumb = 20;
    /// <summary>What a tap on the bar's minus or plus does, as a share of its length.</summary>
    private const double ZoomStep = 0.125;
    private const int LargestView = 4096;
    private const double ThumbMs = 45, ShownZoomMs = 70, AppearMs = 180;
    /// <summary>Just enough to even out how irregularly the network brings its places.</summary>
    private const double PointerMs = 16, TrailMs = 250;
    /// <summary>How much more than fits is asked for, on each side as a share of the pad: to zoom out into, and for the view to lag in.</summary>
    private const double Spare = 0.06, SpareAtLeastSmooth = 0.1, SpareAtMostSmooth = 0.24;

    /// <summary>What came last, off the UI thread, and not drawn yet.</summary>
    private (Bitmap? Picture, Message.View View)? _arrived;
    private readonly Lock _arriving = new();
    private Bitmap? _picture;
    private Message.View? _view;
    private Message.Watch _watched = new(0, 0);
    /// <summary>Along the bar, 0 to 1: its thumb, and what the pad shows, both on their way to <see cref="ZoomAt"/>.</summary>
    private double _thumbAt, _shownAt;
    /// <summary>What's in the middle of the pad, in the PC's pixels, on its way to the mouse.</summary>
    private Vector? _camera;
    /// <summary>Where the pointer is on the PC and, on its way there, where it's shown; null while the PC draws it into the pictures.</summary>
    private Vector? _pointerGoal, _pointerHalfway, _pointer;
    /// <summary>How far the pictures trail the pointer, evened out, and how much that varies from one to the next.</summary>
    private Vector _trail, _trailSpread;
    /// <summary>Where the view would be if there were picture without end.</summary>
    private Vector? _glide;
    private Bitmap? _pointerShape;
    private Vector _hot;
    private long _appearedAt;
    /// <summary>Which end of the bar was tapped last.</summary>
    private int _zoomEnd;

    /// <summary>Something is over the deck, so there's no use for pictures.</summary>
    public bool IsCovered
    {
        get;
        set
        {
            field = value;
            Watch();
            WatchApps();
            WatchClips();
            WatchSound();
        }
    }

    /// <summary>Takes a picture, from any thread. If they come faster than they can be drawn, only the newest is.</summary>
    public void ShowView(Message.View view)
    {
        Bitmap? picture = null;
        if (view.Image.Length > 0)
        {
            try
            {
                picture = new Bitmap(new MemoryStream(view.Image));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return; // not a picture; the next may be
            }
        }
        lock (_arriving)
        {
            var isPosted = _arrived is not null;
            _arrived?.Picture?.Dispose();
            _arrived = (picture, view);
            if (isPosted)
                return;
        }
        Dispatcher.UIThread.Post(TakeView);
    }

    /// <summary>Where the PC's pointer is, or its shape, from any thread.</summary>
    public void ShowPointer(Message news)
    {
        Bitmap? shape = null;
        try
        {
            if (news is Message.PointerShape { Image.Length: > 0 } drawn)
                shape = new Bitmap(new MemoryStream(drawn.Image));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (news is Message.PointerShape { HotX: var x, HotY: var y })
            {
                _pointerShape?.Dispose();
                (_pointerShape, _hot) = (shape, new Vector(x, y));
                InvalidateVisual();
            }
            else if (news is Message.Pointer at)
            {
                _pointerGoal = new Vector(at.X, at.Y);
            }
            Wake();
        });
    }

    private void TakeView()
    {
        lock (_arriving)
        {
            var (picture, view) = _arrived!.Value;
            _arrived = null;
            // Asked for before zooming out again: too small now, and the right one is on its way.
            if (_picture is not null && picture is not null && (view.Width, view.Height) != (_watched.Width, _watched.Height)
                && !_watched.IsNothing && LeastFor(view, PadSize) > ZoomOf(_shownAt) * 1.001 && LeastFor(_view!, PadSize) < LeastFor(view, PadSize))
            {
                picture.Dispose();
                return;
            }
            if (_picture is null)
                _appearedAt = Now;
            _picture?.Dispose();
            (_picture, _view) = (picture, view);
        }
        if (_watched.IsNothing)
            ForgetView(); // it was still on its way
        Wake();
        InvalidateVisual();
    }

    private void ForgetView()
    {
        _picture?.Dispose();
        (_picture, _view, _camera, _glide, _pointer, _pointerHalfway, _pointerGoal) = (null, null, null, null, null, null, null);
        _trail = _trailSpread = default;
    }

    private Size PadSize => _elements.Find(e => e.Place.Part == Part.Pad)?.Now.Size ?? default;

    /// <summary>The least zoom at which a picture still covers the pad.</summary>
    private static double LeastFor(Message.View view, Size pad) => Math.Max(pad.Width / Math.Max(1, (int)view.Width), pad.Height / Math.Max(1, (int)view.Height));

    private bool IsFollowing => _settings.SmoothView && _status.Viewing >= Viewing.Placed;

    /// <summary>Tells the PC what to show, if that changed.</summary>
    private void Watch()
    {
        var pad = _elements.Find(e => e.Place.Part == Part.Pad)?.Place.Bounds.Size ?? default;
        var isOn = _settings.ShowView && !IsCovered && _status is { IsConnected: true, Viewing: not Viewing.None } && pad.Width > 0;
        // Zooming in, all that's still in sight is needed until it's done.
        var zoom = Math.Min(Zoom, ZoomOf(_shownAt));
        var spare = 1 + 2 * (IsFollowing ? SpareAtLeastSmooth + (SpareAtMostSmooth - SpareAtLeastSmooth) * Smoothness : Spare);
        ushort Pixels(double dip) => (ushort)Math.Clamp(Math.Round(dip / zoom * spare), 16, LargestView);
        var want = isOn ? new Message.Watch(Pixels(pad.Width), Pixels(pad.Height), _status.Viewing) : new(0, 0);
        if (want == _watched)
            return;
        // Less is only sharper, so that can wait for the zoom to settle; too much for too long would be a blur.
        var isLess = isOn && !_watched.IsNothing && want.How == _watched.How && want.Width <= _watched.Width && want.Height <= _watched.Height;
        if (isLess && _shownAt != ZoomAt && want.Width * 1.6 > _watched.Width)
            return;
        _watched = want;
        if (!isOn)
            ForgetView();
        InvalidateVisual();
        if (_status is { IsConnected: true, Viewing: not Viewing.None })
            _send(want);
    }

    /// <summary>Brings the zoom to where it was set, and the view to the mouse.</summary>
    private bool MoveView(long now, double passed)
    {
        var (thumb, shown, camera, pointer) = (_thumbAt, _shownAt, _camera, _pointer);
        _thumbAt = Near(_thumbAt, ZoomAt, ThumbMs);
        _shownAt = Near(_shownAt, ZoomAt, ShownZoomMs);
        if (_picture is null || _view is null)
        {
            Watch();
            return thumb != _thumbAt || shown != _shownAt;
        }
        // No farther out than there's picture for; the PC has been asked for more.
        _shownAt = Math.Max(_shownAt, Math.Min(1, PlaceOf(LeastFor(_view, PadSize))));
        var isSettling = false;
        if (_view.Mouse is { } at)
        {
            var mouse = new Vector(at.X, at.Y);
            var zoom = ZoomOf(_shownAt);
            var goal = _pointerGoal ?? mouse;
            _pointerHalfway = Approach(_pointerHalfway ?? goal, goal);
            _pointer = Approach(_pointer ?? goal, _pointerHalfway.Value); // twice, or each piece of news would be a jolt
            Vector Approach(Vector from, Vector to) => (to - from).Length * zoom < 0.05 ? to : to - (to - from) * (1 - Ease.Toward(passed, PointerMs));
            var behind = _pointer.Value - (_glide ?? _pointer.Value);
            var trail = _pointer.Value - mouse;
            isSettling = (trail - _trail).Length * zoom > 0.3;
            _trail += (trail - _trail) * Ease.Toward(passed, TrailMs);
            var spread = new Vector(Math.Abs(trail.X - _trail.X), Math.Abs(trail.Y - _trail.Y));
            _trailSpread += (spread - _trailSpread) * Ease.Toward(passed, TrailMs);
            if (!IsFollowing || behind.Length * zoom < 0.3 && !isSettling)
            {
                _camera = _glide = IsFollowing ? _pointer : mouse;
            }
            else
            {
                // Closer in, the same way on the PC is a longer one on the pad, so it's covered sooner.
                var tau = (30 + 300 * Smoothness) / Math.Sqrt(zoom);
                var slack = Slack(_view, PadSize, zoom);
                behind *= 1 - Ease.Toward(passed, tau);
                _glide = _pointer.Value - behind;
                var next = _pointer.Value - new Vector(Within(behind.X, _trail.X, _trailSpread.X, slack.X), Within(behind.Y, _trail.Y, _trailSpread.Y, slack.Y));
                _camera = new Vector(Math.Clamp(next.X, mouse.X - slack.X, mouse.X + slack.X), Math.Clamp(next.Y, mouse.Y - slack.Y, mouse.Y + slack.Y));
            }
        }
        Watch();
        return isSettling || thumb != _thumbAt || shown != _shownAt || camera != _camera || _pointer != pointer || now - _appearedAt < AppearMs + 40;

        double Near(double value, double goal, double tau) => Math.Abs(goal - value) < 0.001 ? goal : value + (goal - value) * Ease.Toward(passed, tau);

        // How far behind the pointer to show: as far as it trails, up to what there's picture for. That's by where the
        // pictures are on the whole: going by each one's own edge, the view would jump along with them.
        static double Within(double behind, double trail, double spread, double slack)
        {
            var reach = Math.Max(0.15 * slack, slack - 2.4 * spread);
            if (reach <= 0)
                return trail;
            var share = (behind - trail) / reach;
            return trail + reach * share / Math.Pow(1 + Math.Pow(share, 4), 0.25); // all but itself till near the edge
        }
    }

    /// <summary>One frame of the view, for tests.</summary>
    internal void ViewFrame(double ms) => MoveView(Now, ms);

    /// <summary>Where the pointer is drawn, on the PC. For tests.</summary>
    internal Vector? PointerAt => _pointer;

    /// <summary>How far off its middle a picture can be shown without its edge coming into sight.</summary>
    private static Vector Slack(Message.View view, Size pad, double zoom) =>
        new(Math.Max(0, (view.Width - pad.Width / zoom) / 2), Math.Max(0, (view.Height - pad.Height / zoom) / 2));

    private double Smoothness => Math.Clamp(_settings.ViewSmoothness, 0, 1);
    private double Zoom => Math.Clamp(_settings.ViewZoom, LeastZoom, MostZoom);

    /// <summary>Where the zoom is set along the bar, 0 to 1; each stretch of it multiplies by as much.</summary>
    private double ZoomAt
    {
        get => PlaceOf(Zoom);
        set => _settings.ViewZoom = ZoomOf(Math.Clamp(value, 0, 1));
    }

    private static double PlaceOf(double zoom) => Math.Log(zoom / LeastZoom) / Math.Log(MostZoom / LeastZoom);
    private static double ZoomOf(double place) => LeastZoom * Math.Pow(MostZoom / LeastZoom, place);

    /// <summary>What the pad shows of the PC's screen, in its pixels, and what of that there's a picture for. For tests.</summary>
    internal (Rect Shown, Rect Picture)? Sight
    {
        get
        {
            if (_view is not { Mouse: var (x, y) } || _camera is not { } camera)
                return null;
            var size = PadSize / ZoomOf(_shownAt);
            return (new Rect(camera.X - size.Width / 2, camera.Y - size.Height / 2, size.Width, size.Height),
                new Rect(x - _view.Width / 2.0, y - _view.Height / 2.0, _view.Width, _view.Height));
        }
    }

    private void PressZoom(Touch touch)
    {
        var bar = touch.On.Place.Bounds;
        var end = touch.Start.X < bar.X + ZoomEnd ? -1 : touch.Start.X > bar.Right - ZoomEnd ? 1 : 0;
        _zoomEnd = 0;
        if (end == 0)
        {
            SlideZoom(touch);
            return;
        }
        touch.IsDone = true;
        _zoomEnd = end;
        ZoomAt += end * ZoomStep;
        if (_settings.Haptics)
            _platform.Haptic();
    }

    private void SlideZoom(Touch touch)
    {
        var track = touch.On.Place.Bounds.Deflate(new Thickness(ZoomEnd, 0));
        ZoomAt = (touch.Last.X - track.X) / track.Width;
    }

    /// <summary>
    /// How far the picture's middle is from the pad's, in the PC's pixels. A picture may be drawn before the camera has
    /// moved on to it, so without following it's always none.
    /// </summary>
    internal Vector PictureOff => IsFollowing && _view?.Mouse is var (x, y) && _camera is { } camera ? new Vector(x, y) - camera : default;

    private void DrawView(DrawingContext context, Rect r)
    {
        if (_picture is not null && _view is not null)
        {
            // By what it shows, not its own size, so zooming doesn't wait for the next. The pad may be growing just now.
            var zoom = Math.Max(ZoomOf(_shownAt), LeastFor(_view, r.Size));
            var slack = Slack(_view, r.Size, zoom);
            var off = PictureOff;
            off = new Vector(Math.Clamp(off.X, -slack.X, slack.X), Math.Clamp(off.Y, -slack.Y, slack.Y));
            var center = r.Center + off * zoom;
            var size = new Size(_view.Width * zoom, _view.Height * zoom);
            using (context.PushClip(new RoundedRect(r, 14)))
            using (context.PushOpacity(Math.Clamp((Now - _appearedAt) / AppearMs, 0, 1)))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                context.DrawImage(_picture, new Rect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height));
            if (_watched.How == Viewing.Pointed && _pointerShape is { } shape)
            {
                var at = r.Center - _hot * zoom + (IsFollowing && _view.Mouse is var (mx, my) && _pointer is { } pointer ? (pointer - new Vector(mx, my) + off) * zoom : default);
                using (context.PushClip(new RoundedRect(r, 14)))
                    context.DrawImage(shape, new Rect(at, new Size(shape.PixelSize.Width, shape.PixelSize.Height) * zoom));
            }
            return;
        }
        var text = _status switch
        {
            { IsConnected: false } => "Connect to a PC to see its screen here",
            { Viewing: Viewing.None } => "Update Temoto on the PC to see its screen here",
            _ when _view is { Width: 0 } => "The PC is set not to show its screen",
            _ when _view is not null => "Windows isn't showing its screen right now",
            _ => null,
        };
        if (text is not null)
            Write(context, text, r.Center, 13, _palette.Muted, r.Width - 24);
    }

    private void DrawZoom(DrawingContext context, Rect r, Element element)
    {
        Fill(context, See(_palette.SpecialKey, 0.5), r, 10);
        foreach (var (icon, end) in new[] { (Icon.Minus, -1), (Icon.Plus, 1) })
        {
            var (heat, growth) = end == _zoomEnd ? (element.Heat, element.Growth) : (0, 0);
            var x = end < 0 ? r.X + ZoomEnd / 2 : r.Right - ZoomEnd / 2;
            DrawIcon(context, icon, new Point(x, r.Center.Y), 18 * (1 + 0.45 * growth), Palette.Mix(_palette.Muted, _palette.Accent, heat));
        }
        var track = r.Deflate(new Thickness(ZoomEnd, 0));
        var at = track.X + track.Width * _thumbAt;
        Fill(context, WithAlpha(_palette.Muted, 0.35), new Rect(track.X, r.Center.Y - 2, Math.Max(0, track.Width), 4), 2);
        Fill(context, _palette.Accent, new Rect(track.X, r.Center.Y - 2, Math.Max(0, at - track.X), 4), 2);
        var thumb = ZoomThumb + (_zoomEnd == 0 ? 6 * element.Growth : 0);
        Fill(context, _palette.Accent, new Rect(at - thumb / 2, r.Center.Y - thumb / 2, thumb, thumb), thumb / 2);
    }

    // ---- The pad without a view: a sight over a grid of small crosses, which light up around the fingers ----

    private const double CrossEvery = 30, CrossArm = 3.5, GlowReach = 92;
    private (Size Size, StreamGeometry Lines, List<Point> Crosses) _pattern = (default, new StreamGeometry(), []);
    private const double SightMs = 38, SightHomeMs = 150;
    private Point _lastOnPad;
    /// <summary>The ring and dot, from the pad's middle: under the last finger, or on their way back.</summary>
    private Vector _sight;
    internal Vector SightAt => _sight;

    private bool MoveSight(double passed)
    {
        if (_settings.ShowView || _elements.Find(e => e.Place.Part == Part.Pad) is not { } pad)
        {
            _sight = default;
            return false;
        }
        var finger = _touches.Values.LastOrDefault(t => !t.IsDone && t.On.Id == pad.Id);
        Vector goal = finger is null ? default : finger.Last - pad.Place.Bounds.Center;
        if (_sight == goal)
            return false;
        _sight = (goal - _sight).Length < 0.2 ? goal : _sight + (goal - _sight) * Ease.Toward(passed, finger is null ? SightHomeMs : SightMs);
        return true;
    }

    private void DrawPattern(DrawingContext context, Rect r, Element pad)
    {
        var ring = Math.Min(26, Math.Min(r.Width, r.Height) * 0.16);
        if (_pattern.Size != r.Size)
            _pattern = MakePattern(r, ring);
        // Fading outward, relative to what's drawn, which is as good as the whole pad.
        var fade = new RadialGradientBrush { GradientStops = [new(WithAlpha(_palette.Muted, 0.55), 0), new(WithAlpha(_palette.Muted, 0.14), 1)],
            RadiusX = new RelativeScalar(0.6, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.6, RelativeUnit.Relative) };
        context.DrawGeometry(null, new Pen(fade, 1.2, lineCap: PenLineCap.Round), _pattern.Lines);
        var sight = Palette.Mix(WithAlpha(_palette.Muted, 0.6), _palette.Accent, pad.Heat);
        using (context.PushClip(new RoundedRect(r, 14)))
        {
            context.DrawEllipse(null, new Pen(Brush(sight), 1.5), r.Center + _sight, ring, ring);
            context.DrawEllipse(Brush(sight), null, r.Center + _sight, 2, 2);
        }
        if (pad.Heat <= 0.01)
            return;

        var middle = pad.Place.Bounds.Center;
        var fingers = _touches.Values.Where(t => !t.IsDone && t.On.Id == pad.Id).Select(t => t.Last).ToList();
        if (fingers.Count > 0)
            _lastOnPad = fingers[^1];
        else
            fingers.Add(_lastOnPad); // fading where it was
        foreach (var cross in _pattern.Crosses)
        {
            var near = 1 - fingers.Min(f => ((Vector)(f - middle - cross)).Length) / GlowReach;
            if (near <= 0)
                continue;
            var arm = CrossArm * (1 + near);
            var pen = new Pen(Brush(WithAlpha(_palette.Accent, near * pad.Heat)), 1.2 + near, lineCap: PenLineCap.Round);
            context.DrawLine(pen, cross - new Vector(arm, 0), cross + new Vector(arm, 0));
            context.DrawLine(pen, cross - new Vector(0, arm), cross + new Vector(0, arm));
        }
    }

    private static (Size, StreamGeometry, List<Point>) MakePattern(Rect r, double ring)
    {
        var crosses = new List<Point>();
        var geometry = new StreamGeometry();
        using var pen = geometry.Open();
        void Line(Point from, Point to)
        {
            pen.BeginFigure(from, isFilled: false);
            pen.LineTo(to);
            pen.EndFigure(isClosed: false);
        }
        var (across, down) = ((int)((r.Width / 2 - 12) / CrossEvery), (int)((r.Height / 2 - 12) / CrossEvery));
        for (var i = -across; i <= across; i++)
        {
            for (var j = -down; j <= down; j++)
            {
                if (i == 0 || j == 0)
                    continue; // the sight's lines are there
                var at = r.Center + new Vector(i, j) * CrossEvery;
                crosses.Add(at);
                Line(at - new Vector(CrossArm, 0), at + new Vector(CrossArm, 0));
                Line(at - new Vector(0, CrossArm), at + new Vector(0, CrossArm));
            }
        }
        foreach (var way in new[] { new Vector(1, 0), new Vector(-1, 0), new Vector(0, 1), new Vector(0, -1) })
        {
            var reach = (way.X != 0 ? r.Width : r.Height) / 2 - 14;
            Line(r.Center + way * (ring * 0.6), r.Center + way * Math.Max(ring, reach));
            // Marks along it, as on a scope.
            var side = new Vector(way.Y, way.X) * 4;
            for (var along = CrossEvery * 2; along <= reach; along += CrossEvery)
                Line(r.Center + way * along - side, r.Center + way * along + side);
        }
        return (r.Size, geometry, crosses);
    }
}
