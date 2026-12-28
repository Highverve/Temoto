using System.Text;

namespace Temoto.Client;

/// <summary>
/// Reads what Android keeps of a crash in native code: a protobuf message, "Tombstone" in Android's own source
/// (system/core/debuggerd/proto/tombstone.proto). Only what says where it happened; anything unexpected is passed over.
/// </summary>
public static class Tombstone
{
    private const int MostFrames = 24, LongestName = 90;

    /// <summary>The signal, what was said about it, and the calls that led there; null if it isn't readable.</summary>
    public static string? Describe(ReadOnlySpan<byte> data)
    {
        try
        {
            ulong crashed = 0;
            string signal = "", message = "", causes = "";
            var threads = new Dictionary<ulong, (string Name, string Frames)>();
            while (Next(ref data, out var field, out var number, out var bytes))
            {
                switch (field)
                {
                    case 6:
                        crashed = number;
                        break;
                    case 10:
                        signal = Signal(bytes);
                        break;
                    case 14:
                        message = Encoding.UTF8.GetString(bytes);
                        break;
                    case 15:
                        while (Next(ref bytes, out var part, out _, out var cause))
                            causes += part == 1 ? "\n" + Encoding.UTF8.GetString(cause) : "";
                        break;
                    case 16:
                        ulong id = 0;
                        while (Next(ref bytes, out var part, out var key, out var thread))
                        {
                            if (part == 1)
                                id = key;
                            else if (part == 2)
                                threads[id] = Thread(thread);
                        }
                        break;
                }
            }
            if (signal.Length == 0)
                return null;
            var (name, frames) = threads.GetValueOrDefault(crashed, ("?", ""));
            return $"{signal}{causes}{(message.Length > 0 ? "\n" + message : "")}\nThread {name}{frames}";
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // cut short, or something else
        }
    }

    private static string Signal(ReadOnlySpan<byte> data)
    {
        string name = "", code = "", at = "";
        while (Next(ref data, out var field, out var number, out var bytes))
        {
            if (field == 2)
                name = Encoding.UTF8.GetString(bytes);
            else if (field == 4)
                code = " " + Encoding.UTF8.GetString(bytes);
            else if (field == 9)
                at = $" at 0x{number:x}";
        }
        return name + code + at;
    }

    private static (string Name, string Frames) Thread(ReadOnlySpan<byte> data)
    {
        var name = "?";
        var frames = new StringBuilder();
        var count = 0;
        while (Next(ref data, out var field, out _, out var bytes))
        {
            if (field == 2)
                name = Encoding.UTF8.GetString(bytes);
            else if (field == 4 && count++ < MostFrames)
                frames.Append('\n').Append(Frame(bytes));
        }
        return (name, frames.ToString());
    }

    private static string Frame(ReadOnlySpan<byte> data)
    {
        ulong at = 0, offset = 0;
        string function = "", file = "?";
        while (Next(ref data, out var field, out var number, out var bytes))
        {
            switch (field)
            {
                case 1:
                    at = number;
                    break;
                case 4:
                    function = Encoding.UTF8.GetString(bytes);
                    break;
                case 5:
                    offset = number;
                    break;
                case 6:
                    file = Encoding.UTF8.GetString(bytes);
                    break;
            }
        }
        return $"{file[(file.LastIndexOf('/') + 1)..]} {at:x}{(function.Length > 0 ? $" {function[..Math.Min(function.Length, LongestName)]}+{offset}" : "")}";
    }

    /// <summary>Takes the next field off a message: a number, or bytes.</summary>
    private static bool Next(ref ReadOnlySpan<byte> data, out int field, out ulong number, out ReadOnlySpan<byte> bytes)
    {
        (field, number) = (0, 0);
        bytes = default;
        if (data.IsEmpty)
            return false;
        var tag = Number(ref data);
        field = (int)(tag >> 3);
        switch (tag & 7)
        {
            case 0:
                number = Number(ref data);
                break;
            case 1:
                data = data[8..];
                break;
            case 2:
                var length = Number(ref data);
                bytes = data[..(int)Math.Min(length, int.MaxValue)];
                data = data[bytes.Length..];
                break;
            case 5:
                data = data[4..];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(data));
        }
        return true;
    }

    private static ulong Number(ref ReadOnlySpan<byte> data)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var next = data[..1][0];
            data = data[1..];
            value |= (ulong)(next & 0x7F) << shift;
            if (next < 0x80)
                return value;
        }
        throw new ArgumentOutOfRangeException(nameof(data));
    }
}
