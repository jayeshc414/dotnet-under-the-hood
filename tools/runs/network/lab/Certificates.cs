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

    /// <summary>One that says where the certificate above it can be fetched, like those of the public authorities.</summary>
    public static X509Certificate2 WithAddress() => Load("address") ?? Save("address", Make("CN=api.lab", Between(), ca: false, days: 90, names: ["api.lab"], fetch: "http://api.lab:5000/issuer.crt"));
    /// <summary>What a company's proxy shows when it looks into HTTPS: the right name, signed by the company itself.</summary>
    public static X509Certificate2 Company(string name) => Load("company-" + name) ?? Save("company-" + name, Make($"CN={name}", Load("company") ?? Save("company", Make("CN=Company Inspection CA", null, ca: true, days: 3650)), ca: false, days: 90, names: [name]));
    /// <summary>A certificate that ends soon, for watching what happens then.</summary>
    public static X509Certificate2 Short(TimeSpan left) => left == TimeSpan.Zero ? Load("short")! : Save("short", Make("CN=api.lab", Between(), ca: false, days: 0, names: ["api.lab"], left: left));
    /// <summary>A new certificate as two text files, as Let's Encrypt and Kubernetes hand them out.</summary>
    public static void WriteLive()
    {
        using var c = Make("CN=api.lab", Between(), ca: false, days: 90, names: ["api.lab"]);
        File.WriteAllText(Path.Combine(Folder, "live.key.new"), c.GetECDsaPrivateKey()!.ExportPkcs8PrivateKeyPem()); File.Move(Path.Combine(Folder, "live.key.new"), Path.Combine(Folder, "live.key"), true);
        File.WriteAllText(Path.Combine(Folder, "live.crt.new"), c.ExportCertificatePem() + "\n" + Between().ExportCertificatePem()); File.Move(Path.Combine(Folder, "live.crt.new"), Path.Combine(Folder, "live.crt"), true);
        File.WriteAllBytes(Path.Combine(Folder, "api.lab.pfx"), c.Export(X509ContentType.Pfx));
        // As in a pod: tls.crt points to ..data/tls.crt, and ..data to a folder with a date. Only the pointer changes.
        var pod = Path.Combine(Folder, "pod"); var version = $"..{DateTime.UtcNow:yyyy_MM_dd_HH_mm_ss_fff}"; Directory.CreateDirectory(Path.Combine(pod, version));
        foreach (var (from, to) in new[] { ("live.crt", "tls.crt"), ("live.key", "tls.key") }) { File.Copy(Path.Combine(Folder, from), Path.Combine(pod, version, to)); if (!File.Exists(Path.Combine(pod, to))) { File.CreateSymbolicLink(Path.Combine(pod, to), Path.Combine("..data", to)); } }
        var next = Path.Combine(pod, "..data_tmp"); Directory.CreateSymbolicLink(next, version); System.Diagnostics.Process.Start("mv", ["-T", next, Path.Combine(pod, "..data")]).WaitForExit();
    }

    static X509Certificate2 Make(string subject, X509Certificate2? issuer, bool ca, int days, int from = -1, string[]? names = null, bool client = false, TimeSpan? left = null, string? fetch = null)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(ca ? X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign : X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        if (issuer is not null) { request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, true, false)); }
        if (!ca) { request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(client ? "1.3.6.1.5.5.7.3.2" : "1.3.6.1.5.5.7.3.1")], false)); }
        if (names is { Length: > 0 }) { var san = new SubjectAlternativeNameBuilder(); foreach (var n in names) { if (IPAddress.TryParse(n, out var ip)) { san.AddIpAddress(ip); } else { san.AddDnsName(n); } } request.CertificateExtensions.Add(san.Build()); }
        if (fetch is not null) { request.CertificateExtensions.Add(new X509AuthorityInformationAccessExtension(null, [fetch])); }
        DateTimeOffset start = DateTimeOffset.UtcNow.AddDays(from), end = left is { } soon ? DateTimeOffset.UtcNow + soon : DateTimeOffset.UtcNow.AddDays(days);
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
