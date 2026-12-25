using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NetworkLab;

/// <summary>A small certificate authority of our own: a root, one in between, and certificates for servers. Kept in a folder, so both ends know them.</summary>
static class Certificates
{
    public static string Folder { get; } = Environment.GetEnvironmentVariable("LAB_CERTS") ?? Path.Combine(Path.GetTempPath(), "uth-certs");

    public static X509Certificate2 Root() => Load("root") ?? Save("root", Make("CN=Lab Root", null, ca: true, days: 3650));
    public static X509Certificate2 Between() => Load("between") ?? Save("between", Make("CN=Lab Issuing CA", Root(), ca: true, days: 1825));
    public static X509Certificate2 For(string name, int fromDay = -1, int toDay = 90, string? file = null, bool client = false)
        => Load(file ?? name) ?? Save(file ?? name, Make($"CN={name}", Between(), ca: false, days: toDay, from: fromDay, names: client ? [] : [name], client: client));

    static X509Certificate2 Make(string subject, X509Certificate2? issuer, bool ca, int days, int from = -1, string[]? names = null, bool client = false)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(ca ? X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign : X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        if (issuer is not null) { request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, true, false)); }
        if (!ca) { request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(client ? "1.3.6.1.5.5.7.3.2" : "1.3.6.1.5.5.7.3.1")], false)); }
        if (names is { Length: > 0 }) { var san = new SubjectAlternativeNameBuilder(); foreach (var n in names) { if (IPAddress.TryParse(n, out var ip)) { san.AddIpAddress(ip); } else { san.AddDnsName(n); } } request.CertificateExtensions.Add(san.Build()); }
        DateTimeOffset start = DateTimeOffset.UtcNow.AddDays(from), end = DateTimeOffset.UtcNow.AddDays(days);
        if (issuer is null) { return request.CreateSelfSigned(start, end); }
        if (end > issuer.NotAfter) { end = issuer.NotAfter.AddDays(-1); } if (start < issuer.NotBefore) { start = from < -1 ? start : issuer.NotBefore; }
        var signed = request.Create(issuer.SubjectName, X509SignatureGenerator.CreateForECDsa(issuer.GetECDsaPrivateKey()!), start, end, RandomNumberGenerator.GetBytes(16));
        return signed.CopyWithPrivateKey(key);
    }

    static X509Certificate2? Load(string name) { var file = Path.Combine(Folder, name + ".pfx"); return File.Exists(file) ? X509CertificateLoader.LoadPkcs12FromFile(file, null, X509KeyStorageFlags.Exportable) : null; }
    static X509Certificate2 Save(string name, X509Certificate2 made)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, name + ".pfx"), made.Export(X509ContentType.Pfx)); File.WriteAllText(Path.Combine(Folder, name + ".crt"), made.ExportCertificatePem());
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }
}
