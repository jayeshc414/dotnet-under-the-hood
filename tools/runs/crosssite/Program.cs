// A web page and an API under two host names, as after a deployment. run.js starts it and maps every host name to this computer.
// dotnet run -- --cookie lax|none [--partitioned] --cors none|any|listed|everyone|proxy
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Server.Kestrel.Https;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
var cookie = builder.Configuration["cookie"] ?? "lax"; var cors = builder.Configuration["cors"] ?? "listed";
string[] pages = ["http://localhost:5173", "https://portal.example:8443", "https://portal-web.azurewebsites.net:8443"];

builder.WebHost.ConfigureKestrel(o =>
{
    o.ListenLocalhost(5173); o.ListenLocalhost(5080);                                  // development: page and API on localhost
    o.ListenLocalhost(8443, l => l.UseHttps(new HttpsConnectionAdapterOptions { ServerCertificate = Certificate() }));
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "session"; o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = cookie == "none" ? SameSiteMode.None : SameSiteMode.Lax;       // Lax is the default
    o.Cookie.SecurePolicy = cookie == "none" ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    if (builder.Configuration["partitioned"] == "yes") { o.Cookie.Extensions.Add("Partitioned"); }
});
builder.Services.AddAuthorization();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    p.AllowAnyHeader().AllowAnyMethod();
    if (cors == "any") { p.AllowAnyOrigin(); }
    if (cors == "both") { p.AllowAnyOrigin().AllowCredentials(); }
    if (cors == "listed") { p.WithOrigins(pages).AllowCredentials(); }
    if (cors == "everyone") { p.SetIsOriginAllowed(_ => true).AllowCredentials(); }
}));

var app = builder.Build();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
var api = app.MapGroup("/api");
api.MapPost("/login", async (HttpContext http, Login login) =>
{
    var who = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, login.Name)], CookieAuthenticationDefaults.AuthenticationScheme));
    await http.SignInAsync(who); return Results.Ok(new { login.Name });
});
api.MapGet("/me", (ClaimsPrincipal user) => new { user.Identity!.Name }).RequireAuthorization();
api.MapGet("/orders", (ClaimsPrincipal user) => new[] { $"order 1001 of {user.Identity!.Name}, 84.00" }).RequireAuthorization();
api.MapPost("/address", (ClaimsPrincipal user, HttpRequest request) => { Seen.Address = $"changed for {user.Identity!.Name} by a request from {request.Headers.Origin}"; return Results.Ok(); }).RequireAuthorization();
api.MapGet("/address", () => Seen.Address);
app.MapGet("/", () => Results.Content("<!doctype html><title>page</title><link rel=\"icon\" href=\"data:,\"><div id=\"app\"></div>", "text/html"));
app.Run();

static X509Certificate2 Certificate()
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=under-the-hood-run", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
    return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
}

record Login(string Name);
static class Seen { public static string Address = "unchanged"; }
