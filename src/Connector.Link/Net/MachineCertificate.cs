using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Connector.Platform.Net;

/// <summary>This machine's identity: a self-signed certificate, with its key protected for the current Windows user.</summary>
public static class MachineCertificate
{
    public static X509Certificate2 LoadOrCreate(string directory)
    {
        var path = Path.Combine(directory, "machine.pfx.protected");
        if (File.Exists(path))
        {
            try { return Load(Open(File.ReadAllBytes(path))); }
            catch (CryptographicException) { File.Move(path, path + ".bad", overwrite: true); }
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Deskmate", key, HashAlgorithmName.SHA256);
        using var fresh = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(50));
        var pfx = fresh.Export(X509ContentType.Pfx);
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(path + ".tmp", Seal(pfx));
        File.Move(path + ".tmp", path, overwrite: true);
        return Load(pfx);
    }

    // On Android the folder itself is closed to every other app.
    static byte[] Seal(byte[] pfx) => OperatingSystem.IsWindows() ? ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser) : pfx;
    static byte[] Open(byte[] file) => OperatingSystem.IsWindows() ? ProtectedData.Unprotect(file, null, DataProtectionScope.CurrentUser) : file;

    // SslStream on Windows cannot use an ephemeral key, so the default key set is needed here.
    static X509Certificate2 Load(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);

    public static string Sha256Hex(X509Certificate c) => c.GetCertHashString(HashAlgorithmName.SHA256);
}
