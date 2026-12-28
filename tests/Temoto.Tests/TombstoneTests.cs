using System.Text;
using Temoto.Client;

namespace Temoto.Tests;

public class TombstoneTests
{
    private static byte[] Number(int field, ulong value)
    {
        var bytes = Varint((ulong)field << 3).ToList();
        bytes.AddRange(Varint(value));
        return [.. bytes];
    }

    private static byte[] Bytes(int field, params byte[][] parts)
    {
        var all = parts.SelectMany(p => p).ToArray();
        return [.. Varint((ulong)field << 3 | 2), .. Varint((ulong)all.Length), .. all];
    }

    private static byte[] Text(int field, string text) => Bytes(field, Encoding.UTF8.GetBytes(text));

    private static IEnumerable<byte> Varint(ulong value)
    {
        for (; value >= 0x80; value >>= 7)
            yield return (byte)(value | 0x80);
        yield return (byte)value;
    }

    private static readonly byte[] Crash =
    [
        .. Text(2, "google/phone"), .. Number(5, 4000), .. Number(6, 4007),
        .. Bytes(10, Number(1, 11), Text(2, "SIGSEGV"), Number(3, 1), Text(4, "SEGV_MAPERR"), Number(8, 1), Number(9, 0x10)),
        .. Text(14, "it said why"),
        .. Bytes(16, Number(1, 4000), Bytes(2, Number(1, 4000), Text(2, "main"), Bytes(4, Number(1, 1), Text(6, "/not/this.so")))),
        .. Bytes(16, Number(1, 4007), Bytes(2, Number(1, 4007), Text(2, "Render"),
            Bytes(4, Number(1, 0x1a2b), Number(2, 0x7fffffffffff), Text(6, "/data/app/x/libSkiaSharp.so")),
            Bytes(4, Number(1, 0x99), Text(4, "abort"), Number(5, 164), Text(6, "/apex/libc.so")))),
    ];

    [Fact]
    public void Says_where_a_native_crash_was() =>
        Assert.Equal("SIGSEGV SEGV_MAPERR at 0x10\nit said why\nThread Render\nlibSkiaSharp.so 1a2b\nlibc.so 99 abort+164", Tombstone.Describe(Crash));

    [Fact]
    public void Anything_else_is_no_harm()
    {
        for (var length = 0; length < Crash.Length; length++)
            Tombstone.Describe(Crash.AsSpan(0, length));
        var random = new Random(1);
        var noise = new byte[200];
        for (var i = 0; i < 2000; i++)
        {
            random.NextBytes(noise);
            Tombstone.Describe(noise);
        }
        Assert.Null(Tombstone.Describe([]));
        Assert.Null(Tombstone.Describe("----- pid 4000 -----"u8));
    }
}
