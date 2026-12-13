using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace GlassLink.Core.Net;

public static class Identity
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassLink");

    private static readonly string CertPath = Path.Combine(Folder, "identity.pfx");
    private static readonly string PasswordPath = Path.Combine(Folder, "identity.key");

    public static X509Certificate2 LoadOrCreate()
    {
        Directory.CreateDirectory(Folder);
        var password = LoadOrCreatePassword();

        if (File.Exists(CertPath))
        {
            try
            {
                return new X509Certificate2(CertPath, password, X509KeyStorageFlags.Exportable);
            }
            catch
            {
                File.Delete(CertPath);
            }
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=GlassLink", ecdsa, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var pfx = certificate.Export(X509ContentType.Pfx, password);
        File.WriteAllBytes(CertPath, pfx);

        return new X509Certificate2(pfx, password, X509KeyStorageFlags.Exportable);
    }

    public static string Fingerprint(X509Certificate2 certificate)
        => Convert.ToHexString(SHA256.HashData(certificate.RawData));

    private static string LoadOrCreatePassword()
    {
        if (File.Exists(PasswordPath))
        {
            try
            {
                var protectedBytes = File.ReadAllBytes(PasswordPath);
                var raw = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(raw);
            }
            catch
            {
                File.Delete(PasswordPath);
            }
        }

        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var bytes = Encoding.UTF8.GetBytes(password);
        File.WriteAllBytes(PasswordPath, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        return password;
    }
}
