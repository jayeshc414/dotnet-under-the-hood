using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

// Version 2 moved UseAuthorization above UseAuthentication while tidying Program.cs.
static class Everyone401
{
    static readonly SymmetricSecurityKey Key = new(new byte[32].Select((_, i) => (byte)(i * 7 + 1)).ToArray());

    static Task<WebApplication> Start(int port, string version) => Web.Start(port, app =>
    {
        if (version == "version 1") { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); }
        if (version == "version 2") { app.UseRouting(); app.UseAuthorization(); app.UseAuthentication(); }
        app.MapGet("/health", () => "ok");
        app.MapGet("/orders", (ClaimsPrincipal u) => $"orders for {u.FindFirstValue("sub")}").RequireAuthorization();
    }, b =>
    {
        b.Services.AddAuthorization();
        b.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new() { ValidIssuer = "https://login.local", ValidAudience = "orders-api", IssuerSigningKey = Key };
        });
    });

    static string Token(string audience = "orders-api", int minutes = 30) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        "https://login.local", audience, [new Claim("sub", "ana")], DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddMinutes(minutes), new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)));

    static async Task Call(int port, string name, string path, string? token)
    {
        using var http = Web.Client(port); using var m = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null) { m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token); }
        var r = await http.SendAsync(m);
        Console.WriteLine($"  {name}: {(int)r.StatusCode}" + (r.Headers.WwwAuthenticate.Count > 0 ? $"  WWW-Authenticate: {r.Headers.WwwAuthenticate}" : $"  {await r.Content.ReadAsStringAsync()}"));
    }

    public static async Task Run()
    {
        var port = 5406;
        foreach (var version in new[] { "version 1", "version 2", "no calls to either: WebApplication adds both itself" })
        {
            await using var app = await Start(++port, version);
            Console.WriteLine(version + ":");
            await Call(port, "GET /health, no token", "/health", null);
            await Call(port, "GET /orders, valid token", "/orders", Token());
            await Call(port, "GET /orders, no token", "/orders", null);
            await Call(port, "GET /orders, expired token", "/orders", Token(minutes: -30));
            await Call(port, "GET /orders, token for billing-api", "/orders", Token("billing-api"));
        }
    }
}
