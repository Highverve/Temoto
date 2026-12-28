using System.Runtime.InteropServices;
using SkiaSharp;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Pictures of the PC's screen around the mouse, for one phone. Not safe to use from two threads at once.</summary>
public interface IScreenView : IDisposable
{
    /// <summary>What's there now; null if it's the same as last time and in the same place, and without an image if Windows won't show it.</summary>
    Message.View? Next(int width, int height);
}

/// <summary>
/// Copies the screen through GDI. Windows refuses while it shows the lock screen or an administrator's prompt.
/// Drawn in here and never kept: a picture exists until the next replaces it.
/// </summary>
public sealed partial class ScreenView : IScreenView
{
    /// <summary>The longest side of a picture; a bigger area is scaled down to it.</summary>
    public const int LongestSide = 900;

    private const uint SourceCopy = 0xCC0020;
    private const int CursorShowing = 1, DrawNormal = 3;

    private nint _context, _bitmap, _before;
    private unsafe void* _pixels;
    private (int Width, int Height) _size;
    private byte[] _last = [];
    private (int, int) _lastMouse;

    public unsafe Message.View? Next(int width, int height)
    {
        if (_size != (width, height) && !Resize(width, height))
            return new Message.View((ushort)width, (ushort)height, []);
        var pixels = new Span<byte>(_pixels, width * height * 4);
        var cursor = new CursorInfo { Size = sizeof(CursorInfo) };
        if (!GetCursorInfo(ref cursor) || !Copy(cursor, pixels))
        {
            _last = [];
            return new Message.View((ushort)width, (ushort)height, []);
        }
        var mouse = (cursor.X, cursor.Y);
        if (mouse == _lastMouse && pixels.SequenceEqual(_last))
            return null;
        _lastMouse = mouse;
        if (_last.Length != pixels.Length)
            _last = new byte[pixels.Length];
        pixels.CopyTo(_last);
        return new Message.View((ushort)width, (ushort)height, Encode(width, height), mouse);
    }

    /// <summary>The mouse is always in the middle; past the screen's edge it's black.</summary>
    private bool Copy(CursorInfo cursor, Span<byte> pixels)
    {
        pixels.Clear();
        var (width, height) = _size;
        var screen = GetDC(0);
        if (screen == 0)
            return false;
        try
        {
            if (!BitBlt(_context, 0, 0, width, height, screen, cursor.X - width / 2, cursor.Y - height / 2, SourceCopy))
                return false;
        }
        finally
        {
            ReleaseDC(0, screen);
        }
        // Windows leaves the pointer out of the copy.
        if ((cursor.Flags & CursorShowing) != 0 && GetIconInfo(cursor.Cursor, out var icon))
        {
            DrawIconEx(_context, width / 2 - icon.HotspotX, height / 2 - icon.HotspotY, cursor.Cursor, 0, 0, 0, 0, DrawNormal);
            DeleteObject(icon.Mask);
            DeleteObject(icon.Color);
        }
        GdiFlush();
        return true;
    }

    private unsafe byte[] Encode(int width, int height)
    {
        using var whole = new SKPixmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), (nint)_pixels);
        return Encode(whole);
    }

    /// <summary>As a JPEG small enough to send: a very busy picture gets less quality, and if that won't do, less detail.</summary>
    internal static byte[] Encode(SKPixmap whole)
    {
        for (var longest = Math.Min(LongestSide, Math.Max(whole.Width, whole.Height)); longest > 0; longest /= 2)
        {
            if (Encode(whole, longest) is { } image)
                return image;
        }
        return [];
    }

    private static byte[]? Encode(SKPixmap whole, int longest)
    {
        var (width, height) = (whole.Width, whole.Height);
        var scale = (double)longest / Math.Max(width, height);
        if (scale == 1)
            return Compress(whole);
        using var small = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)), SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var pixels = small.PeekPixels();
        whole.ScalePixels(pixels, SKFilterQuality.Medium);
        return Compress(pixels);
    }

    private static byte[]? Compress(SKPixmap pixels)
    {
        foreach (var quality in new[] { 75, 50, 25 })
        {
            using var data = pixels.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (data is not null && data.Size <= Message.MaxImage)
                return data.ToArray();
        }
        return null;
    }

    /// <summary>False if Windows has no room for it.</summary>
    private unsafe bool Resize(int width, int height)
    {
        Free();
        _context = CreateCompatibleDC(0);
        var header = new BitmapHeader { Size = sizeof(BitmapHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        void* pixels;
        _bitmap = CreateDIBSection(0, header, 0, &pixels, 0, 0);
        if (_bitmap == 0)
        {
            Free();
            return false;
        }
        _pixels = pixels;
        _before = SelectObject(_context, _bitmap);
        _size = (width, height);
        return true;
    }

    private unsafe void Free()
    {
        if (_before != 0)
            SelectObject(_context, _before);
        if (_bitmap != 0)
            DeleteObject(_bitmap);
        if (_context != 0)
            DeleteDC(_context);
        (_context, _bitmap, _before, _size, _last) = (0, 0, 0, default, []);
        _pixels = null;
    }

    public void Dispose() => Free();

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon, HotspotX, HotspotY;
        public nint Mask, Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important;
    }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorInfo(ref CursorInfo info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetIconInfo(nint icon, out IconInfo info);
    [LibraryImport("user32.dll")] private static partial int DrawIconEx(nint context, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint context);
    [LibraryImport("gdi32.dll")] private static unsafe partial nint CreateDIBSection(nint context, in BitmapHeader header, uint usage, void** pixels, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint context, nint item);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint item);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint context);
    [LibraryImport("gdi32.dll")] private static partial int GdiFlush();
}
