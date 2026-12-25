// Signing in to a cloud from a pipeline without a password. Two stand-ins: the issuer of GitHub Actions, which signs
// a token for a job, and Entra ID, which compares it with what it trusts. The subjects follow the rules in GitHub's docs.
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

const string GitHub = "http://localhost:5601", Entra = "http://localhost:5602", Audience = "api://AzureADTokenExchange";

// ---- GitHub: a key pair, the public half for everybody, and a token for each job that may ask for one
var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" };
var github = App(GitHub);
github.MapGet("/.well-known/openid-configuration", () => new { issuer = GitHub, jwks_uri = $"{GitHub}/.well-known/jwks" });
github.MapGet("/.well-known/jwks", () =>
{
    var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(key.Rsa.ExportParameters(false)) { KeyId = key.KeyId });
    return new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = jwk.Kid, n = jwk.N, e = jwk.E } } };
});
await github.StartAsync();

string Token(Job j, string? issuer = null, SecurityKey? signedBy = null, DateTime? at = null) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
{
    Issuer = issuer ?? GitHub, Audience = Audience,
    NotBefore = at ?? DateTime.UtcNow, IssuedAt = at ?? DateTime.UtcNow, Expires = (at ?? DateTime.UtcNow).AddMinutes(5),
    Claims = new Dictionary<string, object> { ["sub"] = j.Subject, ["repository"] = $"{j.Owner}/{j.Repo}", ["repository_id"] = j.RepoId, ["event_name"] = j.Event, ["ref"] = j.Ref },
    SigningCredentials = new(signedBy ?? key, SecurityAlgorithms.RsaSha256),
});

// ---- Entra: which issuer, which subject. The comparison is exact, letter by letter.
Trust[] trusts = [];
var entra = App(Entra);
var configuration = new ConfigurationManager<OpenIdConnectConfiguration>($"{GitHub}/.well-known/openid-configuration",
    new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = false });
entra.MapPost("/token", async (HttpRequest request) =>
{
    var assertion = (await request.ReadFormAsync())["client_assertion"].ToString();
    var keys = (await configuration.GetConfigurationAsync()).SigningKeys;
    var checkedToken = await new JsonWebTokenHandler().ValidateTokenAsync(assertion, new TokenValidationParameters
    { ValidIssuer = GitHub, ValidAudience = Audience, IssuerSigningKeys = keys, ClockSkew = TimeSpan.Zero });
    if (!checkedToken.IsValid) return Results.Json(new { error = checkedToken.Exception.GetType().Name }, statusCode: 401);
    var subject = (string)checkedToken.Claims["sub"];
    return trusts.Any(t => t.Issuer == GitHub && t.Subject == subject)
        ? Results.Json(new { access_token = "…", expires_in = 3600 })
        : Results.Json(new { error = $"no matching record for the subject '{subject}'" }, statusCode: 401);
});
await entra.StartAsync();

using var http = new HttpClient();
async Task<(bool In, string Text)> SignIn(string token)
{
    using var r = await http.PostAsync($"{Entra}/token", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_assertion"] = token }));
    return (r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
}

// ---- who gets in?
var old = false; // repositories from before 15 July 2026
var ids = true;  // repositories since then: the subject carries the numbers of owner and repository
Job[] jobs =
[
    new("push to main", "shop-inc", 4711, "shop", 815, "push", "refs/heads/main"),
    new("job in the environment “production”", "shop-inc", 4711, "shop", 815, "push", "refs/heads/main", Environment: "production"),
    new("push to a feature branch", "shop-inc", 4711, "shop", 815, "push", "refs/heads/new-cart"),
    new("a pull request", "shop-inc", 4711, "shop", 815, "pull_request", "refs/pull/7/merge"),
    new("a stranger’s repository", "somebody", 9999, "shop", 5555, "push", "refs/heads/main"),
    new("a stranger with the old name", "shop-inc", 9999, "shop", 5555, "push", "refs/heads/main"),
    new("the same, in an environment of theirs", "shop-inc", 9999, "shop", 5555, "push", "refs/heads/main", Environment: "production"),
];
(string Name, bool Ids, string Subject)[] rules =
[
    ("branch main", old, "repo:shop-inc/shop:ref:refs/heads/main"),
    ("environment", old, "repo:shop-inc/shop:environment:production"),
    ("branch main, with numbers", ids, "repo:shop-inc@4711/shop@815:ref:refs/heads/main"),
    ("environment, with numbers", ids, "repo:shop-inc@4711/shop@815:environment:production"),
];
foreach (var (name, withIds, subject) in rules)
{
    trusts = [new(GitHub, subject)];
    Console.WriteLine($"\ntrusted: {subject}   ({name})");
    foreach (var j in jobs)
    {
        var job = j with { Ids = withIds };
        var (ok, text) = await SignIn(Token(job));
        Console.WriteLine($"  {(ok ? "IN " : "out")}  {job.Title,-38} {job.Subject}");
    }
}

Console.WriteLine("\nother tries, with the right subject");
trusts = [new(GitHub, rules[0].Subject)];
var good = jobs[0];
Console.WriteLine("  signed by somebody else:      " + (await SignIn(Token(good, signedBy: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" }))).Text);
Console.WriteLine("  another issuer in the token:  " + (await SignIn(Token(good, issuer: "https://token.example"))).Text);
Console.WriteLine("  the same token an hour later: " + (await SignIn(Token(good, at: DateTime.UtcNow.AddHours(-1)))).Text);
Console.WriteLine("  the new format, the old rule: " + (await SignIn(Token(good with { Ids = true }))).Text);

var clock = new List<double>();
for (var i = 0; i < 200; i++) { var t = Stopwatch.GetTimestamp(); await SignIn(Token(good)); clock.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
clock.Sort();
Console.WriteLine($"\nsign, send, check: median {clock[100]:F1} ms; the token has {Token(good).Length} characters and is valid for 5 minutes");

static WebApplication App(string url)
{
    var b = WebApplication.CreateSlimBuilder();
    b.Logging.ClearProviders(); b.WebHost.UseUrls(url);
    return b.Build();
}

record Trust(string Issuer, string Subject);
record Job(string Title, string Owner, long OwnerId, string Repo, long RepoId, string Event, string Ref, string? Environment = null, bool Ids = false)
{
    // an environment wins over everything, then the pull request, then the branch
    public string Subject => (Ids ? $"repo:{Owner}@{OwnerId}/{Repo}@{RepoId}" : $"repo:{Owner}/{Repo}") +
        (Environment is { } e ? $":environment:{e}" : Event == "pull_request" ? ":pull_request" : $":ref:{Ref}");
}
