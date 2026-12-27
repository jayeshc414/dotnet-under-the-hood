using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

record Person(string Sub, string Email, string Name, params string[] Groups);

/// <summary>A customer's identity provider, as small as possible: OpenID Connect with a code and PKCE. Nobody has to type a password: whoever sits "at the desk" is signed in.</summary>
sealed class House : IAsyncDisposable
{
    WebApplication app = null!; readonly Dictionary<string, (string Challenge, string Nonce, Person Who)> codes = [];
    public Uri Url { get; private set; } = null!;
    public Person? AtTheDesk; public readonly HashSet<string> Disabled = []; public readonly List<string> Redirects = [];
    public List<RsaSecurityKey> Published = [NewKey()]; public RsaSecurityKey Signing; public int Looks;
    House() => Signing = Published[0];
    public static RsaSecurityKey NewKey() => new(RSA.Create(2048)) { KeyId = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)) };

    public static async Task<House> Start(Person who)
    {
        var h = new House { AtTheDesk = who }; var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0"); var a = h.app = b.Build();
        a.MapGet("/.well-known/openid-configuration", () => { h.Looks++; return new Dictionary<string, object> { ["issuer"] = h.Url.ToString(), ["authorization_endpoint"] = new Uri(h.Url, "authorize"), ["token_endpoint"] = new Uri(h.Url, "token"), ["jwks_uri"] = new Uri(h.Url, "keys"), ["response_types_supported"] = new[] { "code" }, ["subject_types_supported"] = new[] { "public" }, ["id_token_signing_alg_values_supported"] = new[] { "RS256" } }; });
        a.MapGet("/keys", () => new { keys = h.Published.Select(k => { var p = k.Rsa.ExportParameters(false); return new { kty = "RSA", use = "sig", kid = k.KeyId, n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) }; }) });
        a.MapGet("/authorize", (HttpRequest q) =>
        {
            string V(string n) => q.Query[n].ToString();
            if (!h.Redirects.Contains(V("redirect_uri"))) { return Results.Text($"error: the redirect address {V("redirect_uri")} isn't registered for this app", statusCode: 400); }
            if (h.AtTheDesk is not { } who || h.Disabled.Contains(who.Sub)) { return Results.Text("error: this account is disabled", statusCode: 403); }
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)); h.codes[code] = (V("code_challenge"), V("nonce"), who);
            return Results.Content($"<form method=\"post\" action=\"{V("redirect_uri")}\"><input name=\"code\" value=\"{code}\"><input name=\"state\" value=\"{WebUtility.HtmlEncode(V("state"))}\"></form>", "text/html");
        });
        a.MapPost("/token", async (HttpRequest q) =>
        {
            var f = await q.ReadFormAsync(); if (!h.codes.Remove(f["code"].ToString(), out var c) || f["client_secret"] != "s3cret-from-their-it" || WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"].ToString()))) != c.Challenge) { return Results.Json(new { error = "invalid_grant" }, statusCode: 400); }
            var claims = new Dictionary<string, object> { ["sub"] = c.Who.Sub, ["email"] = c.Who.Email, ["name"] = c.Who.Name, ["nonce"] = c.Nonce }; if (c.Who.Groups.Length > 0) { claims["groups"] = c.Who.Groups; }
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor { Issuer = h.Url.ToString(), Audience = "portal", Claims = claims, Expires = DateTime.UtcNow.AddMinutes(5), SigningCredentials = new(h.Signing, SecurityAlgorithms.RsaSha256) });
            return Results.Json(new { id_token = token, access_token = "opaque", token_type = "Bearer", expires_in = 300 });
        });
        await a.StartAsync(); h.Url = new Uri(a.Urls.First() + "/"); return h;
    }
    public ValueTask DisposeAsync() => app.DisposeAsync();
}
