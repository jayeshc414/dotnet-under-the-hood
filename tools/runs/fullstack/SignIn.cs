// "Signing in from a single-page app": a small identity provider, a shop whose server keeps the tokens, and an API behind it.
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FullStack;

public static class SignIn
{
    private const string Provider = "http://127.0.0.1:8097", Shop = "http://localhost:8096";
    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "k1" };
    private static int _lifetime = 3600;

    // ---- the identity provider: everybody is already signed in there, so /authorize answers at once
    public static async Task StartProviderAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(); builder.Logging.ClearProviders(); builder.WebHost.UseUrls(Provider);
        var app = builder.Build();
        var codes = new ConcurrentDictionary<string, string>(); var refresh = new ConcurrentDictionary<string, bool>();
        int asked = 0, refused = 0;
        app.MapGet("/.well-known/openid-configuration", () => new { issuer = Provider, authorization_endpoint = Provider + "/authorize", token_endpoint = Provider + "/token", jwks_uri = Provider + "/jwks", end_session_endpoint = Provider + "/end" });
        app.MapGet("/jwks", () => { var p = Key.Rsa.ExportParameters(false); return new { keys = new[] { new { kty = "RSA", use = "sig", kid = Key.KeyId, alg = "RS256", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } }; });
        app.MapGet("/authorize", (string redirect_uri, string state, string? nonce) => { var code = Guid.NewGuid().ToString("N"); codes[code] = nonce ?? ""; return Results.Redirect($"{redirect_uri}?code={code}&state={Uri.EscapeDataString(state)}"); });
        app.MapPost("/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync(); string? nonce = null;
            if (form["grant_type"] == "refresh_token")
            {
                // Every refresh token works once, as most providers do it for browsers.
                Interlocked.Increment(ref asked); await Task.Delay(50);
                if (!refresh.TryRemove(form["refresh_token"].ToString(), out _)) { Interlocked.Increment(ref refused); return Results.Json(new { error = "invalid_grant" }, statusCode: 400); }
            }
            else if (!codes.TryRemove(form["code"].ToString(), out nonce)) { return Results.Json(new { error = "invalid_grant" }, statusCode: 400); }
            var next = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); refresh[next] = true;
            return Results.Json(new { access_token = Token("shop-api", null, _lifetime), id_token = Token("shop-web", nonce, 3600), refresh_token = next, token_type = "Bearer", expires_in = _lifetime });
        });
        app.MapGet("/refreshes", () => { var text = $"{asked} asked, {refused} refused"; asked = refused = 0; return text; });
        await app.StartAsync();
    }

    private static string Token(string audience, string? nonce, int seconds)
    {
        var claims = new Dictionary<string, object> { ["sub"] = "4711", ["name"] = "Ada", ["email"] = "ada@example.com", ["scope"] = "orders.read orders.write", ["roles"] = new[] { "customer", "beta" } };
        if (!string.IsNullOrEmpty(nonce)) { claims["nonce"] = nonce; }
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor { Issuer = Provider, Audience = audience, Claims = claims, Expires = DateTime.UtcNow.AddSeconds(seconds), SigningCredentials = new(Key, SecurityAlgorithms.RsaSha256) });
    }

    // ---- the shop
    public static void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                // The usual advice for a server-rendered site. For an API behind a page it means: 302 to another site.
                if (config["challenge"] == "oidc") { o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme; }
            })
            .AddCookie(o =>
            {
                o.Cookie.Name = "__Host-shop"; o.Cookie.SameSite = SameSiteMode.Strict; o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                if (config["store"] == "server") { o.SessionStore = new MemoryStore(); }
            })
            .AddOpenIdConnect(o =>
            {
                o.Authority = Provider; o.RequireHttpsMetadata = false; o.ClientId = "shop-web"; o.ResponseType = "code"; o.ResponseMode = "query"; o.SaveTokens = true;
                o.MapInboundClaims = false; o.TokenValidationParameters.NameClaimType = "name"; o.Scope.Add("offline_access");
            })
            .AddJwtBearer("api", o => { o.Authority = Provider; o.RequireHttpsMetadata = false; o.Audience = "shop-api"; o.MapInboundClaims = false; o.TokenValidationParameters.ClockSkew = TimeSpan.Zero; });
        services.AddAuthorization(); services.AddHttpClient("api"); services.AddHttpContextAccessor();
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<string?>>> Running = [];

    public static void Map(WebApplication app, bool once)
    {
        // The real API: it only knows tokens.
        app.MapGet("/remote/orders", (ClaimsPrincipal user) => new[] { new { id = 7, customer = user.FindFirstValue("name") } }).RequireAuthorization(p => p.AddAuthenticationSchemes("api").RequireAuthenticatedUser());
        app.MapGet("/spa/token", (int? seconds) => Token("shop-api", null, seconds ?? 3600));      // what a page gets that keeps its token itself

        app.MapGet("/bff/login", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [OpenIdConnectDefaults.AuthenticationScheme]));
        app.MapGet("/bff/user", (ClaimsPrincipal user) => new { name = user.Identity?.Name }).RequireAuthorization();
        app.MapGet("/bff/plain", () => Results.Text("no JSON")).RequireAuthorization();
        app.MapPost("/bff/lifetime", (int seconds) => { _lifetime = seconds; });

        // The page calls its own server. The server adds the token.
        async Task<IResult> Forward(HttpContext context, IHttpClientFactory clients)
        {
            var token = await FreshTokenAsync(context, clients.CreateClient("api"), once);
            if (token is null) { return Results.Unauthorized(); }
            using var request = new HttpRequestMessage(HttpMethod.Get, Shop + "/remote/orders") { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } };
            using var response = await clients.CreateClient("api").SendAsync(request);
            return Results.Content(await response.Content.ReadAsStringAsync(), "application/json", statusCode: (int)response.StatusCode);
        }
        // An endpoint that returns JSON objects answers 401 by itself in .NET 10. One that returns an IResult has to say so.
        app.MapGet("/api/orders", Forward).RequireAuthorization().DisableCookieRedirect();
        app.MapGet("/api/orders-default", Forward).RequireAuthorization();

        // Two ways to change something: one trusts the cookie, the other also wants a header that a form can't send.
        var changes = new ConcurrentQueue<string>();
        app.MapPost("/api/email", (HttpRequest r) => { changes.Enqueue("email"); return Results.Ok(); }).RequireAuthorization().DisableAntiforgery();
        app.MapPost("/api/email-guarded", (HttpRequest r) => r.Headers.ContainsKey("X-CSRF") ? Results.Ok(Count(changes)) : Results.StatusCode(403)).RequireAuthorization().DisableAntiforgery();
        app.MapGet("/api/changes", () => { var n = changes.Count; changes.Clear(); return n; });
    }
    private static int Count(ConcurrentQueue<string> changes) { changes.Enqueue("guarded"); return changes.Count; }

    /// <summary>The access token of this session. If it is over, exchanges the refresh token, once per session or once per request.</summary>
    private static async Task<string?> FreshTokenAsync(HttpContext context, HttpClient http, bool once)
    {
        var expires = DateTimeOffset.Parse(await context.GetTokenAsync("expires_at") ?? "2000-01-01", System.Globalization.CultureInfo.InvariantCulture);
        var token = await context.GetTokenAsync("access_token");
        if (expires > DateTimeOffset.UtcNow) { return token; }
        var refresh = await context.GetTokenAsync("refresh_token") ?? "";
        async Task<string?> Refresh()
        {
            using var response = await http.PostAsync(Provider + "/token", new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = "shop-web" }));
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["access_token"].ToString() : null;
        }
        return once ? await Running.GetOrAdd(refresh, _ => new(Refresh)).Value : await Refresh();
    }

    private sealed class MemoryStore : ITicketStore
    {
        private readonly ConcurrentDictionary<string, AuthenticationTicket> _tickets = [];
        public Task<string> StoreAsync(AuthenticationTicket ticket) { var key = Guid.NewGuid().ToString("N"); _tickets[key] = ticket; return Task.FromResult(key); }
        public Task RenewAsync(string key, AuthenticationTicket ticket) { _tickets[key] = ticket; return Task.CompletedTask; }
        public Task<AuthenticationTicket?> RetrieveAsync(string key) => Task.FromResult(_tickets.GetValueOrDefault(key));
        public Task RemoveAsync(string key) { _tickets.TryRemove(key, out _); return Task.CompletedTask; }
    }
}
