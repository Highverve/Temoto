using System.Text;

namespace Temoto.Protocol;

/// <summary>
/// Finding PCs: the phone broadcasts <see cref="Question"/>, and each PC answers it alone. Nothing here is
/// trusted, it only says where to connect: who's there is settled by the certificates.
/// </summary>
public static class Discovery
{
    public const byte ProtocolVersion = 1;
    public const int TcpPort = 47821;
    public const int UdpPort = 47820;

    public static readonly byte[] Question = "TEMOTO?1"u8.ToArray();
    private const string AnswerPrefix = "TEMOTO!1";

    public static byte[] Answer(int port, string fingerprint, string name) =>
        Encoding.UTF8.GetBytes($"{AnswerPrefix}\n{port}\n{fingerprint}\n{name}");

    public static (int Port, string Fingerprint, string Name)? ReadAnswer(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 512)
            return null;
        var parts = Encoding.UTF8.GetString(bytes).Split('\n');
        return parts.Length == 4 && parts[0] == AnswerPrefix
            && int.TryParse(parts[1], out var port) && port is > 0 and <= 65535
            && parts[2].Length == 64 && parts[2].All(char.IsAsciiHexDigit)
            && parts[3].Length is > 0 and <= 64
            ? (port, parts[2].ToUpperInvariant(), parts[3])
            : null;
    }
}
