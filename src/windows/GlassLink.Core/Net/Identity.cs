using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace GlassLink.Core.Net;

public static class Identity
{
    public static readonly string Folder = ResolveFolder();

    private static string ResolveFolder()
    {
        var custom = Environment.GetEnvironmentVariable("GLASSLINK_HOME");
        return !string.IsNullOrWhiteSpace(custom)
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassLink");
    }

    private static readonly string CertPath = Path.Combine(Folder, "identity.pfx");
    private static readonly string PasswordPath = Path.Combine(Folder, "identity.key");
    private static readonly string DeviceIdPath = Path.Combine(Folder, "device-id");
    private const string DeviceIdAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private static readonly object DeviceIdGate = new();
    private static string? _deviceId;

    public static string DeviceId
    {
        get
        {
            lock (DeviceIdGate)
            {
                if (_deviceId != null)
                {
                    return _deviceId;
                }

                var overrideId = Environment.GetEnvironmentVariable("GLASSLINK_DEVICE_ID");
                if (!string.IsNullOrWhiteSpace(overrideId))
                {
                    _deviceId = overrideId.Trim();
                    return _deviceId;
                }

                try
                {
                    if (File.Exists(DeviceIdPath))
                    {
                        var saved = File.ReadAllText(DeviceIdPath).Trim();
                        if (saved.Length >= 6)
                        {
                            _deviceId = saved;
                            return _deviceId;
                        }
                    }
                }
                catch
                {
                }

                _deviceId = GenerateDeviceId();
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(DeviceIdPath, _deviceId);
                }
                catch
                {
                }

                return _deviceId;
            }
        }
    }

    public static string DeviceType
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable("GLASSLINK_DEVICE_TYPE");
            return DeviceTypes.Normalize(raw);
        }
    }

    private static string GenerateDeviceId()
    {
        Span<char> chars = stackalloc char[8];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = DeviceIdAlphabet[RandomNumberGenerator.GetInt32(DeviceIdAlphabet.Length)];
        }

        return $"GL-{new string(chars[..4])}-{new string(chars[4..])}";
    }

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
