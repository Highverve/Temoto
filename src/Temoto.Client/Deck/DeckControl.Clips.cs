using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

// What was copied on the PC, in place of the keyboard: a tap pastes one there, and holding copies its text to the phone.
public sealed partial class DeckControl
{
    private const double ClipHeight = 58, ClipGap = 5, ClipsDecayMs = 325, ClipsStill = 0.02;
    private const long ClipSaidMs = 1600;

    private sealed class ClipTouch(Touch touch, Message.Clip? clip)
    {
        public readonly Touch Touch = touch;
        /// <summary>The one that was there when it was touched, whatever comes in above it since.</summary>
        public readonly Message.Clip? Clip = clip;
        public bool IsScrolling, IsHeld;
        public double Along = touch.Start.Y;
        public long MovedAt = touch.Began;
    }

    private Message.Clips? _clips;
    private readonly Dictionary<ushort, Bitmap> _clipPictures = [];
    private bool _isWatchingClips;
    private ClipTouch? _clipTouch;
    private double _clipsOffset, _clipsSpeed;
    /// <summary>A text on its way to the phone.</summary>
    private (ushort Id, StringBuilder Text)? _copying;
    /// <summary>What to say on one of them, and until when.</summary>
    private (ushort Id, string Text, long Until)? _clipSaid;

    /// <summary>The clipboard's history shows, where the keyboard was.</summary>
    public bool HasClipsOpen { get; private set; }

    /// <summary>A text for the phone's own clipboard.</summary>
    public event Action<string>? CopyRequested;

    public void ToggleClips()
    {
        CancelTouches();
        HasClipsOpen = !HasClipsOpen;
        (_clipsOffset, _clipsSpeed, _clipSaid, _copying) = (0, 0, null, null);
        Rearrange(animate: true);
    }

    /// <summary>The history, a picture or a text from it, from any thread.</summary>
    public void ShowClips(Message news)
    {
        Bitmap? picture = null;
        if (news is Message.ClipPicture { Image.Length: > 0 } drawn)
        {
            try
            {
                picture = new Bitmap(new MemoryStream(drawn.Image));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return; // the word for it will do
            }
        }
        Dispatcher.UIThread.Post(() =>
        {
            switch (news)
            {
                case Message.ClipPicture { Id: var id } when picture is not null:
                    if (_clipPictures.Remove(id, out var old))
                        old.Dispose();
                    _clipPictures[id] = picture;
                    break;
                case Message.Clips clips when _isWatchingClips:
                    _clips = clips;
                    foreach (var gone in _clipPictures.Keys.Where(k => clips.Items.Count > 0 && clips.Items.All(c => c.Id != k)).ToList())
                    {
                        _clipPictures.Remove(gone, out var picture);
                        picture!.Dispose();
                    }
                    break;
                case Message.ClipText text when _copying is { } copying && copying.Id == text.Id:
                    copying.Text.Append(text.Value);
                    if (text.Part == ClipPart.More)
                        break;
                    _copying = null;
                    if (text.Part == ClipPart.Last)
                        CopyRequested?.Invoke(copying.Text.ToString());
                    Say(text.Id, text.Part == ClipPart.Last ? "Copied to the phone" : "Too long to copy, or gone");
                    break;
            }
            Wake();
            InvalidateVisual();
        });
    }

    private void Say(ushort clip, string text)
    {
        _clipSaid = (clip, text, Now + ClipSaidMs);
        Wake();
    }

    private bool ShowsClips => HasClipsOpen && !IsEditing && Side.Shows(DeckGroup.Keyboard);

    /// <summary>Tells the PC whether the history is in sight, if that changed.</summary>
    private void WatchClips()
    {
        var isWanted = _status is { IsConnected: true, HasClips: true } && !IsCovered && ShowsClips;
        if (isWanted == _isWatchingClips)
            return;
        _isWatchingClips = isWanted;
        if (!isWanted)
            _clips = null; // no longer than it's looked at
        if (_status.IsConnected)
            _send(new Message.WatchClips(isWanted, WithEnds: isWanted));
    }

    private void ForgetClips()
    {
        (_clips, _isWatchingClips, _copying, _clipSaid) = (null, false, null, null);
        foreach (var picture in _clipPictures.Values)
            picture.Dispose();
        _clipPictures.Clear(); // the next connection numbers them anew
    }

    private IReadOnlyList<Message.Clip> ClipItems => _clips?.Items ?? [];
    private double MostClipsOffset(Rect r) => Math.Max(0, ClipItems.Count * ClipHeight + ClipGap - r.Height);
    private Rect ClipCell(Rect r, int index) =>
        new Rect(r.X, r.Y - Math.Min(_clipsOffset, MostClipsOffset(r)) + index * ClipHeight, r.Width, ClipHeight + ClipGap).Deflate(ClipGap);

    private void PressClips(Touch touch, long now)
    {
        if (_clipTouch is not null)
        {
            touch.IsDone = true;
            return;
        }
        var r = touch.On.Place.Bounds;
        // Stopping it is all that a touch on a gliding list does.
        var wasGliding = Math.Abs(_clipsSpeed) > ClipsStill;
        _clipsSpeed = 0;
        _clipsOffset = Math.Min(_clipsOffset, MostClipsOffset(r));
        var index = wasGliding ? -1 : Enumerable.Range(0, ClipItems.Count).Where(i => ClipCell(r, i).Contains(touch.Start)).DefaultIfEmpty(-1).First();
        _clipTouch = new ClipTouch(touch, index < 0 ? null : ClipItems[index]);
        if (index >= 0 && _settings.Haptics)
            _platform.Haptic();
    }

    private void SlideClips(Touch touch, long now)
    {
        if (_clipTouch is not { IsHeld: false } mine || mine.Touch != touch)
            return;
        var y = touch.Last.Y;
        if (!mine.IsScrolling && Math.Abs(y - touch.Start.Y) > SlideOff)
            (mine.IsScrolling, mine.Along) = (true, y);
        if (!mine.IsScrolling)
            return;
        var by = mine.Along - y;
        _clipsSpeed = _clipsSpeed * 0.6 + by / Math.Max(1, now - mine.MovedAt) * 0.4;
        (mine.Along, mine.MovedAt) = (y, now);
        _clipsOffset = Math.Clamp(_clipsOffset + by, 0, MostClipsOffset(touch.On.Place.Bounds));
        Wake();
        InvalidateVisual();
    }

    private void HoldClips(Touch touch, long now)
    {
        if (_clipTouch is not { IsScrolling: false, IsHeld: false, Clip: { } clip } mine || mine.Touch != touch || now - touch.Began < HoldMs)
            return;
        mine.IsHeld = true;
        if (_settings.Haptics)
            _platform.Haptic();
        if (clip.IsImage)
        {
            Say(clip.Id, "Only text can be copied to the phone");
        }
        else
        {
            _copying = (clip.Id, new StringBuilder());
            _send(new Message.ReadClip(clip.Id));
        }
        InvalidateVisual();
    }

    private void ReleaseClips(Touch touch, bool isMeant, bool isOver, long now)
    {
        if (_clipTouch is not { } mine || mine.Touch != touch)
            return;
        _clipTouch = null;
        if (mine.IsScrolling)
        {
            if (!isMeant || now - mine.MovedAt > 60)
                _clipsSpeed = 0;
            return;
        }
        if (!isMeant || !isOver || mine is not { IsHeld: false, Clip: { } clip })
            return;
        _modifiers.Reset(); // Shift left on would make it another shortcut
        _send(new Message.PasteClip(clip.Id));
        _typed.Paste(clip.IsImage ? null : clip.IsWhole ? clip.Start : clip.End, clip.IsWhole || clip.IsEndAll);
        SyncTyped(now);
        ToggleClips(); // as Win+V does, and there's the keyboard to go on with
    }

    private bool MoveClips(long now, double passed)
    {
        var isSaying = false;
        if (_clipSaid is { } said)
        {
            if (now >= said.Until)
                (_clipSaid, isSaying) = (null, true);
            else
                Wake(isStill: true);
        }
        if (_clipTouch is not null || Math.Abs(_clipsSpeed) < ClipsStill || _elements.Find(e => e.Place.Part == Part.Clips) is not { } list)
            return isSaying;
        var before = _clipsOffset;
        _clipsOffset = Math.Clamp(_clipsOffset + _clipsSpeed * passed, 0, MostClipsOffset(list.Place.Bounds));
        _clipsSpeed = _clipsOffset == before && passed > 0 ? 0 : _clipsSpeed * Math.Exp(-passed / ClipsDecayMs);
        return true;
    }

    private void DrawClips(DrawingContext context, Rect r, double heat)
    {
        Fill(context, See(_palette.Pad, 0.6), r, 12);
        var problem = !_status.IsConnected ? "Connect to a PC to see what was copied there" : !_status.HasClips ? "Update Temoto on the PC to see what was copied there"
            : _clips?.State switch
            {
                null => "",
                ClipsState.TurnedOff => "Turned off in Temoto on the PC",
                ClipsState.HistoryOff => "Clipboard history is off in Windows. Press Win+V on the PC to turn it on.",
                ClipsState.Unavailable => "Windows isn't sharing the clipboard right now",
                _ => _clips.Items.Count == 0 ? "Nothing was copied lately" : null,
            };
        if (problem is not null)
        {
            var words = Lines(problem, 14, _palette.Muted, r.Width - 32, 4, TextAlignment.Center);
            context.DrawText(words, new Point(r.X + 16, r.Center.Y - words.Height / 2));
            return;
        }
        using var clip = context.PushClip(new RoundedRect(r, 12));
        using var smooth = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        for (var i = 0; i < ClipItems.Count; i++)
        {
            var cell = ClipCell(r, i);
            if (!cell.Intersects(r))
                continue;
            var item = ClipItems[i];
            var isLit = _clipTouch is { IsScrolling: false } touch && touch.Clip?.Id == item.Id;
            Fill(context, Palette.Mix(See(_palette.Key, 0.32), _palette.Accent, isLit ? heat * 0.6 : 0), cell, 8);
            var inside = cell.Deflate(new Thickness(12, 4));
            var said = _clipSaid?.Id == item.Id ? _clipSaid.Value.Text : _copying?.Id == item.Id ? "Copying…" : null;
            if (said is not null)
            {
                Write(context, said, cell.Center, 14, isLit ? _palette.Text : _palette.Accent, inside.Width);
            }
            else if (item.IsImage && _clipPictures.TryGetValue(item.Id, out var picture))
            {
                var scale = Math.Min(inside.Width / picture.Size.Width, inside.Height / picture.Size.Height);
                var size = picture.Size * scale;
                context.DrawImage(picture, new Rect(new Point(inside.X, inside.Center.Y - size.Height / 2), size));
            }
            else
            {
                var text = Lines(item.IsImage ? "Image" : item.Start.Length == 0 ? "Blank" : item.Start, 14, item.IsImage || item.Start.Length == 0 ? _palette.Muted : _palette.Text, inside.Width, 2);
                context.DrawText(text, new Point(inside.X, inside.Center.Y - text.Height / 2));
            }
        }
    }

    private static FormattedText Lines(string text, double size, Color color, double width, int most, TextAlignment alignment = TextAlignment.Left) =>
        new(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush(color))
        {
            MaxTextWidth = Math.Max(20, width), MaxLineCount = most, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = alignment,
        };
}
