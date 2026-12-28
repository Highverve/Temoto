using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Temoto.Protocol;

/// <summary>A device's own key and self-signed certificate. Devices know each other by the certificate's fingerprint.</summary>
public static class Identity
{
    public static byte[] CreatePfx(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1"), new Oid("1.3.6.1.5.5.7.3.2")], false));
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(50));
        return certificate.Export(X509ContentType.Pfx);
    }

    public static X509Certificate2 Load(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null);

    /// <summary>The identity kept in <paramref name="path"/>, made on first use.</summary>
    public static X509Certificate2 LoadOrCreate(string path, string name)
    {
        if (File.Exists(path))
        {
            try
            {
                return Load(File.ReadAllBytes(path));
            }
            catch (CryptographicException)
            {
                // Unreadable: a new one, and the devices pair again.
            }
        }
        var pfx = CreatePfx(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, pfx);
        return Load(pfx);
    }

    public static string Fingerprint(X509Certificate certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);
}
