using System.Collections.Specialized;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.ServiceModel.Security;
using System.Text;
using System.Xml;
using ITfoxtec.Identity.Saml2;

/// <summary>SAML: a signed letter in XML. Written and signed here, and read by a library that's in use everywhere (ITfoxtec), and by code that's a bit too simple.</summary>
static class Saml
{
    const string P = "urn:oasis:names:tc:SAML:2.0:protocol", A = "urn:oasis:names:tc:SAML:2.0:assertion", Us = "https://portal.example/saml";
    static X509Certificate2 Certificate(string name) { using var k = RSA.Create(2048); return new CertificateRequest($"CN={name}", k, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-3).AddDays(1), DateTimeOffset.UtcNow.AddDays(1)); }

    static string Assertion(string id, string who, string audience, DateTime now) => $"""
        <saml:Assertion xmlns:saml="{A}" ID="{id}" Version="2.0" IssueInstant="{now:yyyy-MM-ddTHH:mm:ssZ}"><saml:Issuer>https://login.wholesaler.example/saml</saml:Issuer><saml:Subject><saml:NameID Format="urn:oasis:names:tc:SAML:2.0:nameid-format:persistent">{who}</saml:NameID><saml:SubjectConfirmation Method="urn:oasis:names:tc:SAML:2.0:cm:bearer"><saml:SubjectConfirmationData InResponseTo="_question-1" NotOnOrAfter="{now.AddMinutes(5):yyyy-MM-ddTHH:mm:ssZ}" Recipient="{Us}/acs"/></saml:SubjectConfirmation></saml:Subject><saml:Conditions NotBefore="{now.AddMinutes(-1):yyyy-MM-ddTHH:mm:ssZ}" NotOnOrAfter="{now.AddMinutes(5):yyyy-MM-ddTHH:mm:ssZ}"><saml:AudienceRestriction><saml:Audience>{audience}</saml:Audience></saml:AudienceRestriction></saml:Conditions><saml:AuthnStatement AuthnInstant="{now:yyyy-MM-ddTHH:mm:ssZ}" SessionIndex="{id}"><saml:AuthnContext><saml:AuthnContextClassRef>urn:oasis:names:tc:SAML:2.0:ac:classes:PasswordProtectedTransport</saml:AuthnContextClassRef></saml:AuthnContext></saml:AuthnStatement></saml:Assertion>
        """.Trim();

    static XmlDocument Letter(X509Certificate2 c, string who = "a-17", string audience = Us, DateTime? at = null)
    {
        var now = at ?? DateTime.UtcNow; var d = new XmlDocument { PreserveWhitespace = true };
        d.LoadXml($"""<samlp:Response xmlns:samlp="{P}" ID="_answer-1" Version="2.0" IssueInstant="{now:yyyy-MM-ddTHH:mm:ssZ}" Destination="{Us}/acs" InResponseTo="_question-1"><saml:Issuer xmlns:saml="{A}">https://login.wholesaler.example/saml</saml:Issuer><samlp:Status><samlp:StatusCode Value="urn:oasis:names:tc:SAML:2.0:status:Success"/></samlp:Status>{Assertion("_letter-1", who, audience, now)}</samlp:Response>""");
        // Sign the assertion, the way most identity providers do it.
        var a = (XmlElement)d.GetElementsByTagName("Assertion", A)[0]!; var s = new SignedXml(a) { SigningKey = c.GetRSAPrivateKey() }; s.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl; s.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        var r = new Reference("#_letter-1") { DigestMethod = SignedXml.XmlDsigSHA256Url }; r.AddTransform(new XmlDsigEnvelopedSignatureTransform()); r.AddTransform(new XmlDsigExcC14NTransform()); s.AddReference(r); s.KeyInfo = new KeyInfo(); s.KeyInfo.AddClause(new KeyInfoX509Data(c)); s.ComputeSignature();
        a.InsertAfter(d.ImportNode(s.GetXml(), true), a.FirstChild); return d;
    }

    static string Library(XmlDocument d, params X509Certificate2[] known)
    {
        var config = new Saml2Configuration { Issuer = Us, CertificateValidationMode = X509CertificateValidationMode.None, RevocationMode = X509RevocationMode.NoCheck }; config.AllowedAudienceUris.Add(Us); config.SignatureValidationCertificates.AddRange(known);
        try { var a = new Saml2AuthnResponse(config); new Saml2PostBinding().Unbind(new ITfoxtec.Identity.Saml2.Http.HttpRequest { Method = "POST", Form = new NameValueCollection { ["SAMLResponse"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(d.OuterXml)) } }, a); return $"in, as {a.NameId.Value}"; }
        catch (Exception e) { return $"refused: {e.GetType().Name}: {e.Message.Split('\n')[0]}"[..Math.Min(150, $"refused: {e.GetType().Name}: {e.Message.Split('\n')[0]}".Length)]; }
    }

    /// <summary>What one writes in an afternoon: is the signature right? Then take the name.</summary>
    static string Simple(XmlDocument d, X509Certificate2 known)
    {
        var s = new SignedXml(d); s.LoadXml((XmlElement)d.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        return s.CheckSignature(known, verifySignatureOnly: true) ? $"in, as {d.GetElementsByTagName("NameID", A)[0]!.InnerText}" : "refused: the signature doesn't fit";
    }

    public static void Run()
    {
        var cert = Certificate("login.wholesaler.example"); var next = Certificate("login.wholesaler.example 2026"); var good = Letter(cert);
        Console.WriteLine($"the letter: {good.OuterXml.Length:N0} characters; the certificate runs out on {cert.NotAfter:yyyy-MM-dd}");
        var changed = Letter(cert); changed.GetElementsByTagName("NameID", A)[0]!.InnerText = "a-1";
        // A second, unsigned letter in front of the right one.
        var two = Letter(cert); var evil = new XmlDocument { PreserveWhitespace = true }; evil.LoadXml(Assertion("_letter-0", "a-1", Us, DateTime.UtcNow)); var right = two.GetElementsByTagName("Assertion", A)[0]!; right.ParentNode!.InsertBefore(two.ImportNode(evil.DocumentElement!, true), right);
        foreach (var (what, d) in new[] { ("as it should be", good), ("the same one once more", good), ("another name written in", changed), ("meant for another app", Letter(cert, audience: "https://other-app.example")), ("from yesterday", Letter(cert, at: DateTime.UtcNow.AddDays(-1))), ("signed with their new certificate", Letter(next)), ("a second letter put in front", two) })
        {
            Console.WriteLine($"{what,-36} simple code: {Simple(d, cert),-38} library: {Library(d, cert)}");
        }
        Console.WriteLine($"both certificates in the settings: the old one {Library(good, cert, next)}, the new one {Library(Letter(next), cert, next)}");
    }
}
