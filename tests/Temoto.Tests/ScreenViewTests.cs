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
            if (screen.Next(width, height) is not { Image.Length: > 0 } view)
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

    [Theory, InlineData(true, Viewing.None), InlineData(true, Viewing.Centered), InlineData(true, Viewing.Placed), InlineData(false, Viewing.Placed)]
    public void An_earlier_phone_still_reads_whether_it_is_paired(bool paired, Viewing viewing)
    {
        var frame = new Message.Welcome(1, paired, "PC", viewing).Encode();
        Assert.Equal(paired, frame[3] != 0);
        Assert.Equal(new Message.Welcome(1, paired, "PC", paired ? viewing : Viewing.None), Message.Decode(frame.AsSpan(2)));
    }
}
