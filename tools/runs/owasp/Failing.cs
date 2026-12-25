using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Owasp;

/// <summary>A10, Mishandling of Exceptional Conditions: the service that knows who may do what isn't there. What now?</summary>
public static class Failing
{
    /// <summary>Nora may read the reports, Omar may not.</summary>
    class Permissions { public bool Down; public int Asked; public Task<bool> MayAsync(string who) { Asked++; return Down ? throw new HttpRequestException("no answer") : Task.FromResult(who == "nora"); } }
    class May : IAuthorizationRequirement;
    class Throws(Permissions p) : AuthorizationHandler<May> { protected override async Task HandleRequirementAsync(AuthorizationHandlerContext c, May r) { if (await p.MayAsync(c.User.Identity!.Name!)) c.Succeed(r); } }

    public static async Task RunAsync()
    {
        var p = new Permissions(); var known = new ConcurrentDictionary<string, (bool May, DateTimeOffset At)>();
        var (app, client) = await Shop.StartAsync(b => { b.Services.AddSingleton(p); b.Services.AddSingleton<IAuthorizationHandler, Throws>(); b.Services.AddAuthorizationBuilder().AddPolicy("may", x => x.RequireAuthenticatedUser().AddRequirements(new May())); }, app =>
        {
            app.MapGet("/catch-and-go-on", async (ClaimsPrincipal me) =>
            {
                var may = true;
                try { may = await p.MayAsync(me.Identity!.Name!); } catch (HttpRequestException) { /* mustn't stop anybody from working */ }
                return may ? Results.Ok("the report") : Results.StatusCode(403);
            }).RequireAuthorization();
            app.MapGet("/policy", () => "the report").RequireAuthorization("may");
            app.MapGet("/no-means-no", async (ClaimsPrincipal me) =>
            {
                try { return await p.MayAsync(me.Identity!.Name!) ? Results.Ok("the report") : Results.StatusCode(403); }
                catch (HttpRequestException) { return Results.StatusCode(503); }                                                        // we don't know, so: not now
            }).RequireAuthorization();
            app.MapGet("/last-known", async (ClaimsPrincipal me) =>
            {
                var who = me.Identity!.Name!;
                try { known[who] = (await p.MayAsync(who), DateTimeOffset.UtcNow); }
                catch (HttpRequestException) { if (!known.TryGetValue(who, out var k) || k.At < DateTimeOffset.UtcNow.AddMinutes(-5)) return Results.StatusCode(503); }
                return known[who].May ? Results.Ok("the report") : Results.StatusCode(403);
            }).RequireAuthorization();
        });
        foreach (var path in new[] { "catch-and-go-on", "policy", "no-means-no", "last-known" })
            foreach (var down in new[] { false, true })
            {
                p.Down = down; var line = new List<string>();
                foreach (var who in new[] { "nora", "omar" })
                {
                    var codes = new Dictionary<int, int>();
                    for (var i = 0; i < 100; i++) { using var r = await client.SendAsync(Shop.As(who, HttpMethod.Get, "/" + path)); codes[(int)r.StatusCode] = codes.GetValueOrDefault((int)r.StatusCode) + 1; }
                    line.Add($"{who} {string.Join(", ", codes.Select(c => $"{c.Value} x {c.Key}"))}");
                }
                Console.WriteLine($"  /{path}, {(down ? "service down" : "service up")}: {string.Join("; ", line)}");
            }
        await app.DisposeAsync();
    }
}
