using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Temoto.Protocol;

/// <summary>
/// The six digits both screens show. They cover both certificates, so someone in between (who must show
/// each side a different one) gets different digits on each. The phone commits to its nonce before seeing
/// the PC's, so nobody can search for a nonce that makes the digits agree: one try, one in a million.
/// </summary>
public static class PairingCode
{
    public const int NonceLength = 32;
    public const int HashLength = 32;

    public static byte[] NewNonce() => RandomNumberGenerator.GetBytes(NonceLength);

    public static byte[] Commit(byte[] phoneNonce, string phoneFingerprint, string pcFingerprint) =>
        SHA256.HashData([.. "Temoto commit"u8, .. phoneNonce, .. Convert.FromHexString(phoneFingerprint), .. Convert.FromHexString(pcFingerprint)]);

    public static string Digits(byte[] phoneNonce, byte[] pcNonce, string phoneFingerprint, string pcFingerprint)
    {
        var hash = SHA256.HashData([.. "Temoto code"u8, .. phoneNonce, .. pcNonce, .. Convert.FromHexString(phoneFingerprint), .. Convert.FromHexString(pcFingerprint)]);
        var digits = (BinaryPrimitives.ReadUInt64LittleEndian(hash) % 1_000_000).ToString("D6");
        return $"{digits[..3]} {digits[3..]}";
    }
}
