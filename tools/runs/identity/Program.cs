// Runs behind the security animations: pkce (a small authorization server with a stolen code), jwt (which check fails first)
// and csrf (a real browser posts a form from another site; needs Chromium at UTH_CHROMIUM or /opt/pw-browsers/chromium).
using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

switch (args[0])
{
    case "pkce": await Pkce(); break;
    case "jwt": await Jwt(); break;
    case "csrf": await Csrf(); break;
}

static async Task Pkce()
{
    var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:5295");
    await using var app = b.Build();
    var codes = new Dictionary<string, (string? Challenge, bool Used)>();
    // The user is already signed in here, so /authorize answers straight away with a code.
    app.MapGet("/authorize", (HttpRequest r) =>
    {
        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        codes[code] = (r.Query["code_challenge"].FirstOrDefault(), false);
        return Results.Redirect($"{r.Query["redirect_uri"]}?code={code}&state={r.Query["state"]}");
    });
    app.MapPost("/token", async (HttpRequest r) =>
    {
        var f = await r.ReadFormAsync();
        IResult Bad(string why) => Results.Json(new { error = "invalid_grant", error_description = why }, statusCode: 400);
        if (!codes.TryGetValue(f["code"].ToString(), out var c)) { return Bad("unknown code"); }
        if (c.Used) { return Bad("code already used"); }
        if (c.Challenge is not null && Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"].ToString()))) != c.Challenge) { return Bad("PKCE verification failed"); }
        codes[f["code"].ToString()] = c with { Used = true };
        return Results.Json(new { access_token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)), token_type = "Bearer" });
    });
    await app.StartAsync();
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri("http://127.0.0.1:5295") };

    async Task<string> Authorize(string? challenge)
    {
        var url = "/authorize?response_type=code&client_id=shop-web&redirect_uri=https://shop.local/signin-oidc&state=s1" + (challenge is null ? "" : $"&code_challenge={challenge}&code_challenge_method=S256");
        var r = await http.GetAsync(url);
        return System.Web.HttpUtility.ParseQueryString(r.Headers.Location!.Query)["code"]!;
    }
    async Task Redeem(string who, string code, string? verifier)
    {
        var form = new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = "shop-web" };
        if (verifier is not null) { form["code_verifier"] = verifier; }
        var r = await http.PostAsync("/token", new FormUrlEncodedContent(form));
        var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Console.WriteLine($"{who}: {(int)r.StatusCode} {(r.IsSuccessStatusCode ? "access token issued" : j.GetProperty("error").GetString() + ", " + j.GetProperty("error_description").GetString())}");
    }

    Console.WriteLine("without PKCE:");
    var stolen = await Authorize(null);
    await Redeem("  attacker with the stolen code", stolen, null);

    Console.WriteLine("with PKCE:");
    var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
    var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    Console.WriteLine($"  verifier {verifier.Length} characters ({verifier[..6]}...), challenge {challenge.Length} characters ({challenge[..6]}...)");
    var code = await Authorize(challenge);
    Console.WriteLine($"  code {code.Length} characters ({code[..6]}...)");
    await Redeem("  attacker with the stolen code and a guessed verifier", code, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)));
    await Redeem("  attacker who saw the challenge and sends it back", code, challenge);
    await Redeem("  app with its own verifier", code, verifier);
    await Redeem("  anyone, with the same code again", code, verifier);
    await app.StopAsync();
}

static async Task Jwt()
{
    using var rsa = RSA.Create(2048); using var other = RSA.Create(2048);
    var key = new RsaSecurityKey(rsa) { KeyId = "key-1" };
    var handler = new JsonWebTokenHandler();
    var rules = new TokenValidationParameters { ValidIssuer = "https://login.local", ValidAudience = "orders-api", IssuerSigningKey = key };
    string Token(string iss = "https://login.local", string aud = "orders-api", int minutes = 10, SecurityKey? k = null) => handler.CreateToken(new SecurityTokenDescriptor
    {
        Issuer = iss, Audience = aud, Claims = new Dictionary<string, object> { ["sub"] = "u-42" },
        NotBefore = DateTime.UtcNow.AddHours(-1), IssuedAt = DateTime.UtcNow.AddHours(-1), Expires = DateTime.UtcNow.AddMinutes(minutes),
        SigningCredentials = new SigningCredentials(k ?? key, SecurityAlgorithms.RsaSha256),
    });
    async Task Check(string name, string token)
    {
        var r = await handler.ValidateTokenAsync(token, rules);
        var m = r.Exception?.Message ?? "";
        Console.WriteLine($"{name}: {(r.IsValid ? "valid" : $"{m[..8]} {r.Exception!.GetType().Name}")}");
    }
    var good = Token();
    await Check("good token", good);
    var parts = good.Split('.');
    var payload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("u-42", "u-1");
    await Check("sub edited after signing", $"{parts[0]}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload))}.{parts[2]}");
    await Check("signed by another key", Token(k: new RsaSecurityKey(other) { KeyId = "key-1" }));
    await Check("expired 2 minutes ago (default 5-minute skew)", Token(minutes: -2));
    await Check("expired 6 minutes ago", Token(minutes: -6));
    await Check("for billing-api", Token(aud: "billing-api"));
    await Check("from https://evil.local", Token(iss: "https://evil.local"));
    Console.WriteLine("which check runs first? a token with everything wrong, fixed one step at a time:");
    await Check("  bad key, expired, wrong audience, wrong issuer", Token("https://evil.local", "billing-api", -6, new RsaSecurityKey(other) { KeyId = "key-1" }));
    await Check("  right key, expired, wrong audience, wrong issuer", Token("https://evil.local", "billing-api", -6));
    await Check("  right key, in date, wrong audience, wrong issuer", Token("https://evil.local", "billing-api"));
    await Check("  right key, in date, right audience, wrong issuer", Token("https://evil.local"));
}

// The bank is http://localhost:5301 and the attacker's page is http://127.0.0.1:5302: different sites to a browser.
static async Task Csrf()
{
    var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://localhost:5301", "http://127.0.0.1:5302");
    b.Services.AddAntiforgery();
    await using var app = b.Build();
    var transfers = 0; var seen = "";
    // Signing in sets the session cookie, then sends the browser on to the attacker's page.
    app.MapGet("/login", (HttpContext c, string mode, string path) =>
    {
        c.Response.Headers.Append("Set-Cookie", "session=ana; Path=/; HttpOnly" + mode switch { "none" => "; Secure; SameSite=None", "lax" => "; SameSite=Lax", "strict" => "; SameSite=Strict", _ => "" });
        return Results.Redirect("http://127.0.0.1:5302/evil?path=" + path);
    });
    app.MapGet("/evil", (string path) => Results.Content($"<form method='post' action='http://localhost:5301{path}'><input name='to' value='mallory'><input name='amount' value='500'></form><script>document.forms[0].submit()</script>", "text/html"));
    IResult Transfer(HttpContext c)
    {
        seen = c.Request.Cookies.TryGetValue("session", out var s) ? $"cookie session={s}" : "no cookie";
        if (s is null) { return Results.StatusCode(401); }
        transfers++; return Results.Text("sent");
    }
    app.MapPost("/transfer", Transfer);
    app.MapPost("/transfer-protected", async (HttpContext c, IAntiforgery af) =>
    {
        seen = c.Request.Cookies.ContainsKey("session") ? "cookie session=ana" : "no cookie";
        try { await af.ValidateRequestAsync(c); } catch (AntiforgeryValidationException e) { seen += $", {e.Message}"; return Results.StatusCode(400); }
        return Transfer(c);
    });
    var status = 0;
    app.Use(async (c, next) => { await next(); if (c.Request.Method == "POST") { status = c.Response.StatusCode; } });
    await app.StartAsync();

    foreach (var (name, mode, path) in new[]
    {
        ("SameSite=None", "none", "/transfer"), ("no SameSite attribute, cookie seconds old", "unset", "/transfer"), ("SameSite=Lax", "lax", "/transfer"),
        ("SameSite=Strict", "strict", "/transfer"), ("SameSite=None, endpoint checks an antiforgery token", "none", "/transfer-protected"),
    })
    {
        (seen, status) = ("the form never arrived", 0); var before = transfers;
        var profile = Directory.CreateTempSubdirectory("uth-csrf").FullName;
        var chromium = Environment.GetEnvironmentVariable("UTH_CHROMIUM") ?? "/opt/pw-browsers/chromium";
        using var p = Process.Start(new ProcessStartInfo(chromium, ["--headless", "--no-sandbox", "--disable-gpu", "--disable-component-update", "--disable-background-networking", $"--user-data-dir={profile}", "--virtual-time-budget=2000", "--dump-dom", $"http://localhost:5301/login?mode={mode}&path={path}"]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        _ = p.StandardOutput.ReadToEndAsync(); _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(15000)) { p.Kill(true); }
        Directory.Delete(profile, true);
        Console.WriteLine($"{name}: {seen}, {status}, transfers {before} -> {transfers}");
    }
    await app.StopAsync();
}
