using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

/// <summary>The PC's screen around its mouse, behind the fingers on the pad, and the bar that zooms it.</summary>
public sealed partial class DeckControl
{
    private const double LeastZoom = 0.25, MostZoom = 4, ZoomEnd = 44, ZoomThumb = 20;
    /// <summary>What a tap on the bar's minus or plus does, as a share of its length.</summary>
    private const double ZoomStep = 0.125;
    private const int LargestView = 4096;

    /// <summary>What came last, off the UI thread, and not drawn yet.</summary>
    private (Bitmap? Picture, Message.View View)? _arrived;
    private readonly Lock _arriving = new();
    private Bitmap? _picture;
    private Message.View? _view;
    private Message.Watch _watched = new(0, 0);

    /// <summary>Something is over the deck, so there's no use for pictures.</summary>
    public bool IsCovered
    {
        get;
        set
        {
            field = value;
            Watch();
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

    private void TakeView()
    {
        lock (_arriving)
        {
            _picture?.Dispose();
            (_picture, _view) = _arrived!.Value;
            _arrived = null;
        }
        if (_watched.IsNothing)
            ForgetView(); // it was still on its way
        InvalidateVisual();
    }

    private void ForgetView()
    {
        _picture?.Dispose();
        (_picture, _view) = (null, null);
    }

    /// <summary>Tells the PC what to show, if that changed.</summary>
    private void Watch()
    {
        var pad = _elements.Find(e => e.Place.Part == Part.Pad)?.Place.Bounds.Size ?? default;
        var isOn = _settings.ShowView && !IsCovered && _status is { IsConnected: true, CanView: true } && pad.Width > 0;
        ushort Pixels(double dip) => (ushort)Math.Clamp(Math.Round(dip / Zoom), 16, LargestView);
        var want = isOn ? new Message.Watch(Pixels(pad.Width), Pixels(pad.Height)) : new(0, 0);
        InvalidateVisual();
        if (want == _watched)
            return;
        _watched = want;
        if (!isOn)
            ForgetView();
        if (_status is { IsConnected: true, CanView: true })
            _send(want);
    }

    private double Zoom => Math.Clamp(_settings.ViewZoom, LeastZoom, MostZoom);

    /// <summary>Where the zoom is along the bar, 0 to 1; each stretch of it multiplies by as much.</summary>
    private double ZoomAt
    {
        get => Math.Log(Zoom / LeastZoom) / Math.Log(MostZoom / LeastZoom);
        set => _settings.ViewZoom = LeastZoom * Math.Pow(MostZoom / LeastZoom, Math.Clamp(value, 0, 1));
    }

    private void PressZoom(Touch touch)
    {
        var bar = touch.On.Place.Bounds;
        var end = touch.Start.X < bar.X + ZoomEnd ? -1 : touch.Start.X > bar.Right - ZoomEnd ? 1 : 0;
        if (end == 0)
        {
            SlideZoom(touch);
            return;
        }
        touch.IsDone = true;
        ZoomAt += end * ZoomStep;
        if (_settings.Haptics)
            _platform.Haptic();
    }

    private void SlideZoom(Touch touch)
    {
        var track = touch.On.Place.Bounds.Deflate(new Thickness(ZoomEnd, 0));
        ZoomAt = (touch.Last.X - track.X) / track.Width;
    }

    private void DrawView(DrawingContext context, Rect r)
    {
        if (_picture is not null && _view is not null)
        {
            // By what it shows, not its own size, so zooming doesn't wait for the next.
            var size = new Size(_view.Width * Zoom, _view.Height * Zoom);
            using (context.PushClip(new RoundedRect(r, 14)))
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality }))
                context.DrawImage(_picture, new Rect(r.Center.X - size.Width / 2, r.Center.Y - size.Height / 2, size.Width, size.Height));
            return;
        }
        var text = _status switch
        {
            { IsConnected: false } => "Connect to a PC to see its screen here",
            { CanView: false } => "Update Temoto on the PC to see its screen here",
            _ when _view is { Width: 0 } => "The PC is set not to show its screen",
            _ when _view is not null => "Windows isn't showing its screen right now",
            _ => null,
        };
        if (text is not null)
            Write(context, text, r.Center, 13, _palette.Muted, r.Width - 24);
    }

    private void DrawZoom(DrawingContext context, Rect r, bool isHeld)
    {
        Fill(context, See(_palette.SpecialKey, 0.5), r, 10);
        DrawIcon(context, Icon.Minus, new Point(r.X + ZoomEnd / 2, r.Center.Y), 18, _palette.Muted);
        DrawIcon(context, Icon.Plus, new Point(r.Right - ZoomEnd / 2, r.Center.Y), 18, _palette.Muted);
        var track = r.Deflate(new Thickness(ZoomEnd, 0));
        var x = track.X + track.Width * ZoomAt;
        Fill(context, WithAlpha(_palette.Muted, 0.35), new Rect(track.X, r.Center.Y - 2, Math.Max(0, track.Width), 4), 2);
        Fill(context, _palette.Accent, new Rect(track.X, r.Center.Y - 2, Math.Max(0, x - track.X), 4), 2);
        var thumb = ZoomThumb + (isHeld ? 4 : 0);
        Fill(context, _palette.Accent, new Rect(x - thumb / 2, r.Center.Y - thumb / 2, thumb, thumb), thumb / 2);
    }
}
