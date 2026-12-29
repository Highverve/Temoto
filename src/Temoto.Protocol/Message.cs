using System.Buffers.Binary;
using System.Text;

namespace Temoto.Protocol;

/// <summary>How a PC can show its screen, by its version: not at all, the mouse's surroundings with its pointer, those and where on the screen they are, or that with the pointer apart.</summary>
public enum Viewing : byte { None, Centered, Placed, Pointed }

/// <summary>Whether the clipboard's history can be shown: it's off in Temoto, or in Windows, or Windows won't give it right now.</summary>
public enum ClipsState : byte { Ready, TurnedOff, HistoryOff, Unavailable }

/// <summary>Whether the PC has a microphone, and if it's muted.</summary>
public enum Microphone : byte { None, On, Muted }

/// <summary>Whether there's more of a text to come. Refused is all there is if it's gone or too long.</summary>
public enum ClipPart : byte { More, Last, Refused }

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
    /// <summary>Asks for the open apps, and any change to them, until told otherwise.</summary>
    public sealed record WatchApps(bool On) : Message;
    /// <summary>Brings a window from the <see cref="Apps"/> to the front.</summary>
    public sealed record ShowWindow(uint Window) : Message;
    /// <summary>Asks for the clipboard's history, and any change to it, until told otherwise.</summary>
    /// <param name="WithEnds">Also for each <see cref="Clip.End"/>, which earlier phones can't read. An earlier PC takes no notice of it.</param>
    public sealed record WatchClips(bool On, bool WithEnds = false) : Message;
    /// <summary>Pastes one of the <see cref="Clips"/> where the PC's caret is.</summary>
    public sealed record PasteClip(ushort Id) : Message;
    /// <summary>Asks for all of a text among the <see cref="Clips"/>.</summary>
    public sealed record ReadClip(ushort Id) : Message;
    /// <summary>Asks for the volume, and any change to it, until told otherwise.</summary>
    public sealed record WatchSound(bool On) : Message;
    /// <summary>Of 100, as Windows shows it.</summary>
    public sealed record SetVolume(byte Percent) : Message;
    /// <summary>Mutes the speakers or the microphone, or no longer.</summary>
    public sealed record SetMuted(bool IsMicrophone, bool Muted) : Message;
    /// <summary>A picture arrived: there's room for another.</summary>
    public sealed record Seen : Message;

    // PC to phone
    /// <param name="Viewing">Whether it knows <see cref="Watch"/>; earlier versions hang up on it. Said once paired, here or in the <see cref="PairResult"/>.</param>
    public sealed record Welcome(byte Version, bool Paired, string PcName, Viewing Viewing = Viewing.None, bool HasApps = false, bool HasClips = false, bool HasSound = false) : Message;
    public sealed record PairNonce(byte[] Nonce) : Message;
    public sealed record PairResult(bool Accepted, Viewing Viewing = Viewing.None, bool HasApps = false, bool HasClips = false, bool HasSound = false) : Message;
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

    /// <summary>An open app and its windows. <paramref name="Latest"/> is the one of them that was used last.</summary>
    public sealed record App(ushort Id, string Name, uint Latest, IReadOnlyList<AppWindow> Windows)
    {
        public const int MostWindows = 20;
        public static string Clean(string text) => new string([.. text.Where(c => !char.IsControl(c)).Take(80)]).Trim();
        public bool Equals(App? other) => other is not null && (Id, Name, Latest) == (other.Id, other.Name, other.Latest) && Windows.SequenceEqual(other.Windows);
        public override int GetHashCode() => Id;
    }
    public sealed record AppWindow(uint Id, string Title);
    /// <summary>The apps open on the PC, and which window is in front: 0 for none of these.</summary>
    public sealed record Apps(uint Active, IReadOnlyList<App> Open, bool IsAllowed = true) : Message
    {
        /// <summary>So that even with the longest names they fit a message.</summary>
        public const int Most = 40, MostWindows = 120;
        /// <summary>The PC's owner doesn't want them shown.</summary>
        public static readonly Apps TurnedOff = new(0, [], false);
        public bool Equals(Apps? other) => other is not null && (Active, IsAllowed) == (other.Active, other.IsAllowed) && Open.SequenceEqual(other.Open);
        public override int GetHashCode() => (int)Active;
    }
    /// <summary>What an app in the <see cref="Apps"/> looks like, a PNG.</summary>
    public sealed record AppIcon(ushort Id, byte[] Image) : Message;

    /// <summary>Something copied on the PC: an image, or the start of a text on one line, which <paramref name="IsWhole"/> says is all of it.</summary>
    /// <param name="End">Without that, how it ends, exactly, with \n for each new line; null if that wasn't asked for.</param>
    /// <param name="IsEndAll">The end is the whole text, only on more than one line.</param>
    public sealed record Clip(ushort Id, bool IsImage, string Start, bool IsWhole, string? End = null, bool IsEndAll = false)
    {
        /// <summary>So that even the most of them, in the widest letters, fit a message.</summary>
        public const int LongestStart = 200, LongestEnd = 100;

        public static Clip Of(ushort id, string text)
        {
            var start = Line(text);
            if (start == text)
                return new(id, false, start, true);
            // Twice as many, as each new line may be two.
            var end = text[^Math.Min(text.Length, 2 * LongestEnd)..].ReplaceLineEndings("\n");
            var isAll = text.Length <= 2 * LongestEnd && end.Length <= LongestEnd;
            return new(id, false, start, false, Ending(end), isAll);
        }

        internal static string Ending(string text)
        {
            var end = text[^Math.Min(text.Length, LongestEnd)..];
            return end.Length > 0 && char.IsLowSurrogate(end[0]) ? end[1..] : end;
        }

        internal static string Line(string text)
        {
            var line = new System.Text.StringBuilder();
            foreach (var c in text.AsSpan().TrimStart())
            {
                if (line.Length == LongestStart)
                    break;
                var isSpace = char.IsWhiteSpace(c) || char.IsControl(c);
                if (!isSpace || (line.Length > 0 && line[^1] != ' '))
                    line.Append(isSpace ? ' ' : c);
            }
            if (line.Length > 0 && char.IsHighSurrogate(line[^1]))
                line.Length--;
            return line.ToString();
        }
    }
    /// <summary>The clipboard's history, the latest first.</summary>
    public sealed record Clips(ClipsState State, IReadOnlyList<Clip> Items) : Message
    {
        /// <summary>Windows keeps 25, and any pinned.</summary>
        public const int Most = 60;
        /// <summary>The PC's owner doesn't want it shown.</summary>
        public static readonly Clips TurnedOff = new(ClipsState.TurnedOff, []);
        public bool Equals(Clips? other) => other is not null && State == other.State && Items.SequenceEqual(other.Items);
        public override int GetHashCode() => Items.Count;
    }
    /// <summary>A small picture of an image among the <see cref="Clips"/>, a JPEG.</summary>
    public sealed record ClipPicture(ushort Id, byte[] Image) : Message;
    /// <summary>A text from the <see cref="Clips"/>, in parts.</summary>
    public sealed record ClipText(ushort Id, ClipPart Part, string Value) : Message
    {
        /// <summary>What Android's clipboard takes, and what a message holds, in characters.</summary>
        public const int Longest = 250_000, LongestPart = 15_000;
    }

    /// <summary>How loud the PC is; null if it has nothing to play on.</summary>
    public sealed record Sound(byte? Percent, bool Muted, Microphone Microphone) : Message;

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
            WatchApps m => (13, [Flag(m.On)]),
            ShowWindow m => (14, BitConverter.GetBytes(m.Window)),
            WatchClips m => (15, [(byte)(!m.On ? 0 : m.WithEnds ? 2 : 1)]),
            PasteClip m => (16, BitConverter.GetBytes(m.Id)),
            ReadClip m => (17, BitConverter.GetBytes(m.Id)),
            WatchSound m => (18, [Flag(m.On)]),
            SetVolume m => (19, [m.Percent]),
            SetMuted m => (20, [Flag(m.IsMicrophone), Flag(m.Muted)]),
            Welcome m => (32, [Yes(m.Paired, m.Viewing, m.HasApps, m.HasClips, m.HasSound), .. Named(m.Version, m.PcName)]),
            PairNonce m => (33, m.Nonce),
            PairResult m => (34, [Yes(m.Accepted, m.Viewing, m.HasApps, m.HasClips, m.HasSound)]),
            Pong m => (35, BitConverter.GetBytes(m.Stamp)),
            View { Mouse: var (x, y) } m => (37, [.. Pair((short)m.Width, (short)m.Height), .. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y), .. m.Image]),
            View m => (36, [.. Pair((short)m.Width, (short)m.Height), .. m.Image]),
            Pointer m => (38, [.. BitConverter.GetBytes(m.X), .. BitConverter.GetBytes(m.Y)]),
            PointerShape m => (39, [.. Pair(m.HotX, m.HotY), .. m.Image]),
            Apps m => (40, Listed(m)),
            AppIcon m => (41, [.. BitConverter.GetBytes(m.Id), .. m.Image]),
            Clips m => (42, Listed(m)),
            ClipPicture m => (43, [.. BitConverter.GetBytes(m.Id), .. m.Image]),
            ClipText m => (44, [.. BitConverter.GetBytes(m.Id), (byte)m.Part, .. Encoding.UTF8.GetBytes(m.Value)]),
            Sound m => (45, [m.Percent ?? 255, Flag(m.Muted), (byte)m.Microphone]),
            _ => throw new InvalidOperationException($"No encoding for {GetType().Name}."),
        };
        if (payload.Length > (this is View or PointerShape or Apps or AppIcon or Clips or ClipPicture or ClipText ? MaxView : MaxPayload))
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
            13 when p.Length == 1 => new WatchApps(p[0] != 0),
            14 when p.Length == 4 => new ShowWindow(BinaryPrimitives.ReadUInt32LittleEndian(p)),
            15 when p.Length == 1 => new WatchClips(p[0] != 0, p[0] == 2),
            16 when p.Length == 2 => new PasteClip((ushort)Short(p)),
            17 when p.Length == 2 => new ReadClip((ushort)Short(p)),
            18 when p.Length == 1 => new WatchSound(p[0] != 0),
            19 when p.Length == 1 && p[0] <= 100 => new SetVolume(p[0]),
            20 when p.Length == 2 => new SetMuted(p[0] != 0, p[1] != 0),
            32 when p.Length >= 2 => new Welcome(p[1], p[0] != 0, Name(p[2..]), ViewingIn(p[0]), (p[0] & 16) != 0, (p[0] & 32) != 0, (p[0] & 64) != 0),
            33 when p.Length == PairingCode.NonceLength => new PairNonce(p.ToArray()),
            34 when p.Length == 1 => new PairResult(p[0] != 0, ViewingIn(p[0]), (p[0] & 16) != 0, (p[0] & 32) != 0, (p[0] & 64) != 0),
            35 when p.Length == 8 => new Pong(BinaryPrimitives.ReadInt64LittleEndian(p)),
            36 when p.Length >= 4 => new View((ushort)Short(p), (ushort)Short(p[2..]), p[4..].ToArray()),
            37 when p.Length >= 12 => new View((ushort)Short(p), (ushort)Short(p[2..]), p[12..].ToArray(),
                (BinaryPrimitives.ReadInt32LittleEndian(p[4..]), BinaryPrimitives.ReadInt32LittleEndian(p[8..]))),
            38 when p.Length == 8 => new Pointer(BinaryPrimitives.ReadInt32LittleEndian(p), BinaryPrimitives.ReadInt32LittleEndian(p[4..])),
            39 when p.Length >= 4 => new PointerShape(Short(p), Short(p[2..]), p[4..].ToArray()),
            40 => Unlisted(p),
            41 when p.Length >= 2 => new AppIcon((ushort)Short(p), p[2..].ToArray()),
            42 => UnlistedClips(p),
            43 when p.Length >= 2 => new ClipPicture((ushort)Short(p), p[2..].ToArray()),
            44 when p.Length >= 3 && p[2] <= (byte)ClipPart.Refused => new ClipText((ushort)Short(p), (ClipPart)p[2], Encoding.UTF8.GetString(p[3..])),
            45 when p.Length >= 3 => new Sound(p[0] > 100 ? null : p[0], p[1] != 0, p[2] <= (byte)Microphone.Muted ? (Microphone)p[2] : Microphone.None),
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
    private static byte Yes(bool value, Viewing viewing, bool hasApps, bool hasClips, bool hasSound) => (byte)(!value ? 0 : (hasApps ? 16 : 0) + (hasClips ? 32 : 0) + (hasSound ? 64 : 0) + viewing switch { Viewing.None => 1, Viewing.Centered => 3, Viewing.Placed => 7, _ => 15 });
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

    private static byte[] Listed(Apps apps)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(apps.IsAllowed);
        writer.Write(apps.Active);
        writer.Write((byte)apps.Open.Count);
        foreach (var app in apps.Open)
        {
            writer.Write(app.Id);
            writer.Write(app.Name);
            writer.Write(app.Latest);
            writer.Write((byte)app.Windows.Count);
            foreach (var window in app.Windows)
            {
                writer.Write(window.Id);
                writer.Write(window.Title);
            }
        }
        return bytes.ToArray();
    }

    private static Apps Unlisted(ReadOnlySpan<byte> p)
    {
        using var reader = new BinaryReader(new MemoryStream(p.ToArray()));
        try
        {
            var (isAllowed, active) = (reader.ReadBoolean(), reader.ReadUInt32());
            var open = new App[reader.ReadByte()];
            for (var i = 0; i < open.Length; i++)
            {
                var (id, name, latest) = (reader.ReadUInt16(), App.Clean(reader.ReadString()), reader.ReadUInt32());
                var windows = new AppWindow[reader.ReadByte()];
                for (var w = 0; w < windows.Length; w++)
                    windows[w] = new AppWindow(reader.ReadUInt32(), App.Clean(reader.ReadString()));
                open[i] = new App(id, name, latest, windows);
            }
            return new Apps(active, open, isAllowed);
        }
        catch (Exception e) when (e is IOException or FormatException)
        {
            throw new InvalidDataException("A malformed list of apps.", e);
        }
    }

    private static byte[] Listed(Clips clips)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write((byte)clips.State);
        writer.Write((byte)clips.Items.Count);
        foreach (var clip in clips.Items)
        {
            writer.Write(clip.Id);
            writer.Write((byte)((clip.IsImage ? 1 : 0) + (clip.IsWhole ? 2 : 0) + (clip.End is null ? 0 : 4) + (clip.IsEndAll ? 8 : 0)));
            writer.Write(clip.Start);
            if (clip.End is { } end)
                writer.Write(end);
        }
        return bytes.ToArray();
    }

    private static Clips UnlistedClips(ReadOnlySpan<byte> p)
    {
        using var reader = new BinaryReader(new MemoryStream(p.ToArray()));
        try
        {
            var state = (ClipsState)reader.ReadByte();
            var items = new Clip[reader.ReadByte()];
            for (var i = 0; i < items.Length; i++)
            {
                var (id, kind) = (reader.ReadUInt16(), reader.ReadByte());
                items[i] = new Clip(id, (kind & 1) != 0, Clip.Line(reader.ReadString()), (kind & 2) != 0, (kind & 4) != 0 ? Clip.Ending(reader.ReadString()) : null, (kind & 8) != 0);
            }
            return new Clips(Enum.IsDefined(state) ? state : ClipsState.Unavailable, items);
        }
        catch (Exception e) when (e is IOException or FormatException)
        {
            throw new InvalidDataException("A malformed list of clips.", e);
        }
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
