using System.Buffers.Binary;
using System.Text;

namespace Temoto.Protocol;

/// <summary>How a PC can show its screen, by its version: not at all, the mouse's surroundings with its pointer, those and where on the screen they are, or that with the pointer apart.</summary>
public enum Viewing : byte { None, Centered, Placed, Pointed }

/// <summary>Everything that crosses the connection. On the wire: length (u16, of what follows), type (u8), payload; little-endian.</summary>
public abstract record Message
{
    /// <summary>Most a payload may hold; anything longer is refused before it's read.</summary>
    public const int MaxPayload = 1024;
    /// <summary>But for a picture from the PC, which only the phone reads.</summary>
    public const int MaxImage = 60_000;
    private const int MaxView = MaxImage + 12;

    // Phone to PC
    public sealed record Hello(byte Version, string DeviceName) : Message;
    public sealed record PairCommit(byte[] Hash) : Message;
    public sealed record PairReveal(byte[] Nonce) : Message;
    /// <summary>The person said, on the phone, that the codes match.</summary>
    public sealed record PairConfirm : Message;
    public sealed record Move(short Dx, short Dy) : Message;
    public sealed record Button(MouseButton Which, bool Down) : Message;
    /// <summary>In Windows' wheel units: 120 is one notch. Positive Y scrolls up, positive X right.</summary>
    public sealed record Wheel(short Dx, short Dy) : Message;
    public sealed record Key(PcKey Which, bool Down) : Message;
    public sealed record Text(string Value) : Message;
    public sealed record Ping(long Stamp) : Message;

    /// <summary>Asks for pictures of this much of the screen around the mouse, in its pixels, until told otherwise; 0 by 0 ends them.</summary>
    /// <param name="How">No more than the PC said it can.</param>
    public sealed record Watch(ushort Width, ushort Height, Viewing How = Viewing.Centered) : Message
    {
        public bool IsNothing => Width == 0 || Height == 0;
    }
    /// <summary>A picture arrived: there's room for another.</summary>
    public sealed record Seen : Message;

    // PC to phone
    /// <param name="Viewing">Whether it knows <see cref="Watch"/>; earlier versions hang up on it. Said once paired, here or in the <see cref="PairResult"/>.</param>
    public sealed record Welcome(byte Version, bool Paired, string PcName, Viewing Viewing = Viewing.None) : Message;
    public sealed record PairNonce(byte[] Nonce) : Message;
    public sealed record PairResult(bool Accepted, Viewing Viewing = Viewing.None) : Message;
    public sealed record Pong(long Stamp) : Message;
    /// <summary>A JPEG of this much of the screen, the mouse in its middle. Without an image Windows isn't showing it, and 0 by 0 is <see cref="TurnedOff"/>.</summary>
    /// <param name="Mouse">Where on the PC's screens the mouse, and so the middle, is, if that was asked for.</param>
    public sealed record View(ushort Width, ushort Height, byte[] Image, (int X, int Y)? Mouse = null) : Message
    {
        /// <summary>The PC's owner doesn't want it shown.</summary>
        public static readonly View TurnedOff = new(0, 0, []);
    }
    /// <summary>Where the mouse is now: far more often than there are pictures, which <see cref="Viewing.Pointed"/> leaves it out of.</summary>
    public sealed record Pointer(int X, int Y) : Message;
    /// <summary>What the pointer looks like from now on, a PNG, and which of its pixels points; without an image it's hidden.</summary>
    public sealed record PointerShape(short HotX, short HotY, byte[] Image) : Message;

    public byte[] Encode()
    {
        var (type, payload) = this switch
        {
            Hello m => (1, Named(m.Version, m.DeviceName)),
            PairCommit m => (2, m.Hash),
            PairReveal m => (3, m.Nonce),
            PairConfirm => (4, []),
            Move m => (5, Pair(m.Dx, m.Dy)),
            Button m => (6, [(byte)m.Which, Flag(m.Down)]),
            Wheel m => (7, Pair(m.Dx, m.Dy)),
            Key m => (8, [(byte)m.Which, Flag(m.Down)]),
            Text m => (9, Encoding.UTF8.GetBytes(m.Value)),
            Ping m => (10, BitConverter.GetBytes(m.Stamp)),
            Watch m => (11, m.How > Viewing.Centered ? [.. Pair((short)m.Width, (short)m.Height), (byte)(m.How - Viewing.Centered)] : Pair((short)m.Width, (short)m.Height)),
            Seen => (12, []),
            Welcome m => (32, [Yes(m.Paired, m.Viewing), .. Named(m.Version, m.PcName)]),
            PairNonce m => (33, m.Nonce),
            PairResult m => (34, [Yes(m.Accepted, m.Viewing)]),
            Pong m => (35, BitConverter.GetBytes(m.Stamp)),
            View { Mouse: var (x, y) } m => (37, [.. Pair((short)m.Width, (short)m.Height), .. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y), .. m.Image]),
            View m => (36, [.. Pair((short)m.Width, (short)m.Height), .. m.Image]),
            Pointer m => (38, [.. BitConverter.GetBytes(m.X), .. BitConverter.GetBytes(m.Y)]),
            PointerShape m => (39, [.. Pair(m.HotX, m.HotY), .. m.Image]),
            _ => throw new InvalidOperationException($"No encoding for {GetType().Name}."),
        };
        if (payload.Length > (this is View or PointerShape ? MaxView : MaxPayload))
            throw new InvalidDataException("The message is too long.");
        var frame = new byte[3 + payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)(payload.Length + 1));
        frame[2] = (byte)type;
        payload.CopyTo(frame, 3);
        return frame;
    }

    /// <summary>Reads what follows the length: the type and payload. Throws <see cref="InvalidDataException"/> on nonsense.</summary>
    public static Message Decode(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
            throw new InvalidDataException("An empty message.");
        var p = body[1..];
        return body[0] switch
        {
            1 when p.Length >= 1 => new Hello(p[0], Name(p[1..])),
            2 when p.Length == PairingCode.HashLength => new PairCommit(p.ToArray()),
            3 when p.Length == PairingCode.NonceLength => new PairReveal(p.ToArray()),
            4 => new PairConfirm(),
            5 when p.Length == 4 => new Move(Short(p), Short(p[2..])),
            6 when p.Length == 2 && p[0] <= (byte)MouseButton.Middle => new Button((MouseButton)p[0], p[1] != 0),
            7 when p.Length == 4 => new Wheel(Short(p), Short(p[2..])),
            8 when p.Length == 2 && Enum.IsDefined((PcKey)p[0]) => new Key((PcKey)p[0], p[1] != 0),
            9 => new Text(Encoding.UTF8.GetString(p)),
            10 when p.Length == 8 => new Ping(BinaryPrimitives.ReadInt64LittleEndian(p)),
            11 when p.Length is 4 or 5 => new Watch((ushort)Short(p), (ushort)Short(p[2..]), p.Length == 4 || p[4] == 0 ? Viewing.Centered : p[4] == 1 ? Viewing.Placed : Viewing.Pointed),
            12 => new Seen(),
            32 when p.Length >= 2 => new Welcome(p[1], p[0] != 0, Name(p[2..]), ViewingIn(p[0])),
            33 when p.Length == PairingCode.NonceLength => new PairNonce(p.ToArray()),
            34 when p.Length == 1 => new PairResult(p[0] != 0, ViewingIn(p[0])),
            35 when p.Length == 8 => new Pong(BinaryPrimitives.ReadInt64LittleEndian(p)),
            36 when p.Length >= 4 => new View((ushort)Short(p), (ushort)Short(p[2..]), p[4..].ToArray()),
            37 when p.Length >= 12 => new View((ushort)Short(p), (ushort)Short(p[2..]), p[12..].ToArray(),
                (BinaryPrimitives.ReadInt32LittleEndian(p[4..]), BinaryPrimitives.ReadInt32LittleEndian(p[8..]))),
            38 when p.Length == 8 => new Pointer(BinaryPrimitives.ReadInt32LittleEndian(p), BinaryPrimitives.ReadInt32LittleEndian(p[4..])),
            39 when p.Length >= 4 => new PointerShape(Short(p), Short(p[2..]), p[4..].ToArray()),
            _ => throw new InvalidDataException($"Unknown or malformed message {body[0]}."),
        };
    }

    /// <summary>The next message; null once the other side has closed.</summary>
    /// <param name="withViews">Allows for the length of a <see cref="View"/>.</param>
    public static async Task<Message?> ReadAsync(Stream stream, CancellationToken cancel, bool withViews = false)
    {
        var head = new byte[2];
        if (await stream.ReadAtLeastAsync(head, 2, throwOnEndOfStream: false, cancel) < 2)
            return null;
        int length = BinaryPrimitives.ReadUInt16LittleEndian(head);
        if (length == 0 || length > (withViews ? MaxView : MaxPayload) + 1)
            throw new InvalidDataException("A message of an impossible length.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancel);
        return Decode(body);
    }

    // Earlier versions take anything but 0 for a yes.
    private static byte Yes(bool value, Viewing viewing) => (byte)(!value ? 0 : viewing switch { Viewing.None => 1, Viewing.Centered => 3, Viewing.Placed => 7, _ => 15 });
    private static Viewing ViewingIn(byte yes) => (yes & 8) != 0 ? Viewing.Pointed : (yes & 4) != 0 ? Viewing.Placed : (yes & 2) != 0 ? Viewing.Centered : Viewing.None;
    private static byte Flag(bool value) => value ? (byte)1 : (byte)0;
    private static short Short(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadInt16LittleEndian(p);

    private static byte[] Pair(short a, short b)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, a);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(2), b);
        return bytes;
    }

    private static byte[] Named(byte version, string name) => [version, .. Encoding.UTF8.GetBytes(Clean(name))];
    private static string Name(ReadOnlySpan<byte> p) => Clean(Encoding.UTF8.GetString(p));

    // Shown to the person deciding whether to pair, so kept short and on one line.
    private static string Clean(string name)
    {
        var plain = new string(name.Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
        return plain.Length == 0 ? "Unnamed" : plain;
    }
}
