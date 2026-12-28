using System.Runtime.InteropServices;
using SkiaSharp;
using Temoto.Protocol;
using Windows.ApplicationModel.DataTransfer;

namespace Temoto.Host;

/// <summary>
/// Windows' own history, as on Win+V. Whatever a program marked as private, as most password managers do, Windows
/// never puts in it. Nothing in it is kept here but the start of each text.
/// </summary>
public sealed partial class ClipboardHistory : IClipboardHistory
{
    private const int PictureWidth = 480, PictureHeight = 160;
    /// <summary>How long to give a clip to get onto the clipboard, unless it was there already.</summary>
    private const int ArriveMs = 150;

    private readonly Dictionary<string, Message.Clip?> _known = [];
    private readonly Dictionary<ushort, ClipboardHistoryItem> _items = [];
    private ushort _count;

    public async Task<Message.Clips> ListAsync()
    {
        try
        {
            if (!Clipboard.IsHistoryEnabled())
                return new(ClipsState.HistoryOff, []);
            var found = await Clipboard.GetHistoryItemsAsync();
            if (found.Status != ClipboardHistoryItemsResultStatus.Success)
                return new(found.Status == ClipboardHistoryItemsResultStatus.ClipboardHistoryDisabled ? ClipsState.HistoryOff : ClipsState.Unavailable, []);
            _items.Clear();
            List<Message.Clip> clips = [];
            foreach (var item in found.Items.Take(Message.Clips.Most))
            {
                if (!_known.TryGetValue(item.Id, out var clip))
                    _known[item.Id] = clip = await ReadAsync(item);
                if (clip is null)
                    continue;
                _items[clip.Id] = item;
                clips.Add(clip);
            }
            foreach (var gone in _known.Keys.Except(found.Items.Select(i => i.Id)).ToList())
                _known.Remove(gone);
            return new(ClipsState.Ready, clips);
        }
        catch (Exception e) when (IsRefusal(e))
        {
            return new(ClipsState.Unavailable, []);
        }
    }

    private async Task<Message.Clip?> ReadAsync(ClipboardHistoryItem item)
    {
        if (item.Content.Contains(StandardDataFormats.Text))
            return Message.Clip.Of(++_count, await item.Content.GetTextAsync());
        return item.Content.Contains(StandardDataFormats.Bitmap) ? new(++_count, true, "", false) : null;
    }

    public async Task<byte[]> PictureAsync(ushort clip)
    {
        try
        {
            if (!_items.TryGetValue(clip, out var item))
                return [];
            using var stream = await (await item.Content.GetBitmapAsync()).OpenReadAsync();
            using var image = SKBitmap.Decode(stream.AsStreamForRead());
            if (image is null)
                return [];
            var scale = Math.Min(1f, Math.Min((float)PictureWidth / image.Width, (float)PictureHeight / image.Height));
            using var small = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(small))
            using (var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium })
            {
                canvas.Clear(SKColors.White); // a JPEG has no see-through
                canvas.DrawBitmap(image, new SKRect(0, 0, small.Width, small.Height), paint);
            }
            using var pixels = small.PeekPixels();
            return ScreenView.Encode(pixels);
        }
        catch (Exception e) when (IsRefusal(e))
        {
            return [];
        }
    }

    public async Task<string?> TextAsync(ushort clip)
    {
        try
        {
            return _items.TryGetValue(clip, out var item) && item.Content.Contains(StandardDataFormats.Text) ? await item.Content.GetTextAsync() : null;
        }
        catch (Exception e) when (IsRefusal(e))
        {
            return null;
        }
    }

    public async Task<bool> UseAsync(ushort clip)
    {
        try
        {
            var before = GetClipboardSequenceNumber();
            if (!_items.TryGetValue(clip, out var item) || Clipboard.SetHistoryItemAsContent(item) != SetHistoryItemAsContentStatus.Success)
                return false;
            for (var waited = 0; waited < ArriveMs && GetClipboardSequenceNumber() == before; waited += 15)
                await Task.Delay(15);
            return true;
        }
        catch (Exception e) when (IsRefusal(e))
        {
            return false;
        }
    }

    // Another program has the clipboard open, or took the item back.
    private static bool IsRefusal(Exception e) => e is COMException or UnauthorizedAccessException or InvalidOperationException or IOException or ArgumentException;

    [LibraryImport("user32.dll")] private static partial uint GetClipboardSequenceNumber();
}
