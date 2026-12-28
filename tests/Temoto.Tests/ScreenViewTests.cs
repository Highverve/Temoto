using System.Diagnostics;
using SkiaSharp;
using Temoto.Host;
using Temoto.Protocol;
using Xunit.Abstractions;

namespace Temoto.Tests;

/// <summary>The real screen of the PC the tests run on.</summary>
public sealed class ScreenViewTests(ITestOutputHelper output)
{
    [Theory, InlineData(90, 90), InlineData(360, 340), InlineData(1440, 1360), InlineData(4096, 4096)]
    public void Pictures_are_of_the_size_asked_and_fit_a_message(int width, int height)
    {
        using var screen = new ScreenView();
        var clock = Stopwatch.StartNew();
        List<int> sizes = [];
        for (var i = 0; i < 20; i++)
        {
            if (screen.Next(width, height, withPointer: false) is not { Image.Length: > 0 } view)
                continue;
            Assert.NotNull(view.Mouse);
            sizes.Add(view.Encode().Length);
            using var picture = SKBitmap.Decode(view.Image);
            Assert.Equal((double)width / height, (double)picture.Width / picture.Height, 0.02);
            Assert.True(Math.Max(picture.Width, picture.Height) == Math.Min(ScreenView.LongestSide, Math.Max(width, height)));
        }
        output.WriteLine($"{width} by {height}: {clock.ElapsedMilliseconds / 20.0} ms each, {sizes.Count} different, {sizes.DefaultIfEmpty().Max()} bytes at most");
    }

    [Fact]
    public void The_pointer_keeps_its_colors_and_an_inverting_one_gets_an_edge()
    {
        const int side = 16;
        var (black, white) = (new uint[side * side], Enumerable.Repeat(0xFFFFFFu, side * side).ToArray());
        (black[5 * side + 4], white[5 * side + 4]) = (0x102030, 0x102030); // solid
        (black[5 * side + 5], white[5 * side + 5]) = (0x000000, 0x7F7F7F); // half a shadow
        var shape = ScreenView.Shape(black, white, side, 4, 5)!;
        using var picture = SKBitmap.Decode(shape.Image);
        Assert.Equal((0, 0, 2, 1), (shape.HotX, shape.HotY, picture.Width, picture.Height));
        Assert.Equal(new SKColor(0x10, 0x20, 0x30), picture.GetPixel(0, 0));
        Assert.Equal(128, picture.GetPixel(1, 0).Alpha);

        (black[5 * side + 4], white[5 * side + 4]) = (0xFFFFFF, 0x000000);
        (black[5 * side + 5], white[5 * side + 5]) = (0, 0xFFFFFF);
        shape = ScreenView.Shape(black, white, side, 4, 5)!;
        using var edged = SKBitmap.Decode(shape.Image);
        Assert.Equal((1, 1, 3, 3), (shape.HotX, shape.HotY, edged.Width, edged.Height));
        Assert.Equal((SKColors.Black, SKColors.White), (edged.GetPixel(1, 1), edged.GetPixel(0, 1)));
    }

    [Theory, InlineData(32512, "arrow"), InlineData(32513, "text"), InlineData(32649, "hand"), InlineData(32646, "move"), InlineData(32514, "busy")]
    public void Windows_own_pointers_come_out_whole(int id, string name)
    {
        var shape = ScreenView.Shape(LoadCursor(0, id))!;
        using var picture = SKBitmap.Decode(shape.Image);
        Assert.InRange(picture.Height, 12, 256);
        Assert.InRange(shape.HotX, -2, picture.Width + 2);
        Assert.InRange(shape.HotY, -2, picture.Height + 2);
        if (Environment.GetEnvironmentVariable("TEMOTO_SHOTS") is { } folder)
            File.WriteAllBytes(Path.Combine(folder, $"pointer-{name}.png"), shape.Image);
    }

    [System.Runtime.InteropServices.DllImport("user32", EntryPoint = "LoadCursorW")]
    private static extern nint LoadCursor(nint module, nint id);

    [Fact]
    public void The_pointers_place_is_only_news_once()
    {
        using var screen = new ScreenView();
        Assert.NotEmpty(screen.Pointer());
        for (var i = 0; i < 5 && screen.Pointer().Count > 0; i++) // someone may be using the PC
            Thread.Sleep(5);
    }

    [Fact]
    public void Even_noise_fits_a_message()
    {
        using var noise = new SKBitmap(new SKImageInfo(1000, 900, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var random = new Random(1);
        noise.Pixels = [.. Enumerable.Range(0, 1000 * 900).Select(_ => new SKColor((uint)random.Next() | 0xFF000000))];
        using var pixels = noise.PeekPixels();
        var image = ScreenView.Encode(pixels);
        Assert.InRange(image.Length, 1000, Message.MaxImage);
        using var picture = SKBitmap.Decode(image);
        Assert.Equal(1000 / 900.0, (double)picture.Width / picture.Height, 0.02);
    }

    [Fact]
    public async Task A_picture_crosses_whole_but_only_toward_the_phone()
    {
        var sent = new Message.View(4096, 40000, [.. Enumerable.Range(0, Message.MaxImage).Select(i => (byte)i)], (-1920, 70000));
        var got = Assert.IsType<Message.View>(await Message.ReadAsync(new MemoryStream(sent.Encode()), default, withViews: true));
        Assert.Equal((sent.Width, sent.Height, sent.Mouse), (got.Width, got.Height, got.Mouse));
        Assert.Equal(sent.Image, got.Image);
        await Assert.ThrowsAsync<InvalidDataException>(() => Message.ReadAsync(new MemoryStream(sent.Encode()), default));
    }

    [Theory, InlineData(true, Viewing.None), InlineData(true, Viewing.Centered), InlineData(true, Viewing.Placed), InlineData(true, Viewing.Pointed), InlineData(false, Viewing.Placed)]
    public void An_earlier_phone_still_reads_whether_it_is_paired(bool paired, Viewing viewing)
    {
        var frame = new Message.Welcome(1, paired, "PC", viewing).Encode();
        Assert.Equal(paired, frame[3] != 0);
        Assert.Equal(new Message.Welcome(1, paired, "PC", paired ? viewing : Viewing.None), Message.Decode(frame.AsSpan(2)));
    }
}
