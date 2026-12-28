using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>What was copied on the PC lately. Used from one thread at a time.</summary>
public interface IClipboardHistory
{
    /// <summary>What's in it now, the latest first; a clip keeps its number for as long as this object lives.</summary>
    Task<Message.Clips> ListAsync();
    /// <summary>A small picture of an image, a JPEG; empty if there's none.</summary>
    Task<byte[]> PictureAsync(ushort clip);
    /// <summary>All of a text; null if it isn't one, or is gone.</summary>
    Task<string?> TextAsync(ushort clip);
    /// <summary>Puts a clip on the clipboard again, ready to paste; false if it's gone.</summary>
    Task<bool> UseAsync(ushort clip);
}
