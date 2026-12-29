using System.Collections.Concurrent;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Tells one phone of the clipboard's history, for as long as it wants it, and pastes from it or sends it a text.</summary>
internal sealed class ClipsWatcher(Func<IClipboardHistory> open, Func<bool> isAllowed, IInputInjector injector, Func<Message, CancellationToken, Task> send)
{
    private const int EveryMs = 400, MostAsked = 8;

    private readonly SemaphoreSlim _changed = new(0);
    private readonly ConcurrentQueue<Message> _asked = new();
    private volatile Message.WatchClips _wanted = new(false);

    public void Watch(Message.WatchClips wanted)
    {
        _wanted = wanted;
        _changed.Release();
    }

    /// <summary>A <see cref="Message.PasteClip"/> or <see cref="Message.ReadClip"/>.</summary>
    public void Ask(Message message)
    {
        if (_asked.Count >= MostAsked)
            return;
        _asked.Enqueue(message);
        _changed.Release();
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        IClipboardHistory? history = null;
        Message.Clips? told = null;
        HashSet<ushort> pictured = [];
        while (true)
        {
            while (_asked.TryDequeue(out var asked))
            {
                // Only what the phone was told of has a number.
                var from = isAllowed() ? history : null;
                if (asked is Message.ReadClip read)
                    await SendTextAsync(read.Id, from is null ? null : await from.TextAsync(read.Id), cancel);
                else if (asked is Message.PasteClip paste && from is not null && await from.UseAsync(paste.Id))
                    Paste();
            }
            if (!_wanted.On)
            {
                told = null;
                await _changed.WaitAsync(cancel);
                continue;
            }
            var now = isAllowed() ? await (history ??= open()).ListAsync() : Message.Clips.TurnedOff;
            if (!_wanted.WithEnds)
                now = now with { Items = [.. now.Items.Select(c => c with { End = null, IsEndAll = false })] };
            if (!now.Equals(told))
            {
                await send(told = now, cancel);
                foreach (var clip in now.Items.Where(c => c.IsImage && pictured.Add(c.Id)))
                    await send(new Message.ClipPicture(clip.Id, await history!.PictureAsync(clip.Id)), cancel);
            }
            await _changed.WaitAsync(EveryMs, cancel);
        }
    }

    private void Paste()
    {
        injector.Key(PcKey.Ctrl, true);
        injector.Text("v", asShortcut: true);
        injector.Key(PcKey.Ctrl, false);
    }

    private async Task SendTextAsync(ushort id, string? text, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(text) || text.Length > Message.ClipText.Longest)
        {
            await send(new Message.ClipText(id, ClipPart.Refused, ""), cancel);
            return;
        }
        for (var at = 0; at < text.Length;)
        {
            var end = Math.Min(text.Length, at + Message.ClipText.LongestPart);
            if (end < text.Length && char.IsHighSurrogate(text[end - 1]))
                end--; // both halves of a character go together
            await send(new Message.ClipText(id, end == text.Length ? ClipPart.Last : ClipPart.More, text[at..end]), cancel);
            at = end;
        }
    }
}
