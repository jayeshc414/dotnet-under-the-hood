using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;

namespace Owasp;

/// <summary>A01, Broken Access Control: rows, doors and fields.</summary>
public static class Access
{
    record Invoice(int Id, string Owner, decimal Total);
    class Account { public string Name { get; set; } = ""; public string City { get; set; } = ""; public bool IsAdmin { get; set; } }
    record NewProfile(string City);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] record StrictProfile(string City);

    /// <summary>Nora is signed in and asks for the invoices 1000 to 1199. Eight of them are hers.</summary>
    public static async Task RowsAsync()
    {
        var invoices = Enumerable.Range(1000, 200).ToDictionary(i => i, i => new Invoice(i, i % 25 == 7 ? "nora" : $"customer{i % 25}", 20 + i % 90));
        var (app, client) = await Shop.StartAsync(_ => { }, app =>
        {
            app.MapGet("/signed-in/{id:int}", (int id) => invoices.TryGetValue(id, out var i) ? Results.Ok(i) : Results.NotFound()).RequireAuthorization();
            app.MapGet("/owner/{id:int}", (int id, ClaimsPrincipal me) => invoices.TryGetValue(id, out var i) && i.Owner == me.Identity!.Name ? Results.Ok(i) : Results.NotFound()).RequireAuthorization();
        });
        foreach (var path in new[] { "signed-in", "owner" })
        {
            var answers = new Dictionary<int, int>(); var strangers = new HashSet<string>();
            for (var id = 1000; id < 1200; id++)
            {
                using var r = await client.SendAsync(Shop.As("nora", HttpMethod.Get, $"/{path}/{id}"));
                answers[(int)r.StatusCode] = answers.GetValueOrDefault((int)r.StatusCode) + 1;
                if (r.IsSuccessStatusCode && (await r.Content.ReadFromJsonAsync<Invoice>())!.Owner is var o && o != "nora") strangers.Add(o);
            }
            using var nobody = await client.GetAsync($"/{path}/1007");
            Console.WriteLine($"  /{path}/{{id}}: {string.Join(", ", answers.Select(a => $"{a.Value} x {a.Key}"))}; other customers' names seen: {strangers.Count}; without signing in: {(int)nobody.StatusCode}");
        }
        await app.DisposeAsync();
    }

    /// <summary>Sixteen endpoints. Two of them were forgotten. Who gets in, and what does a fallback policy change?</summary>
    public static async Task DoorsAsync()
    {
        foreach (var fallback in new[] { false, true })
        {
            var (app, client) = await Shop.StartAsync(b => { if (fallback) b.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()); }, Map);
            var doors = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Select(e => (Method: e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0], Path: e.RoutePattern.RawText!, Decided: e.Metadata.GetMetadata<IAuthorizeData>() is not null || e.Metadata.GetMetadata<IAllowAnonymous>() is not null)).ToList();
            Console.WriteLine(fallback ? "  with a fallback policy (signed in, unless somebody says otherwise):" : "  without a fallback policy:");
            foreach (var who in new[] { null, "nora", "ada" })
            {
                var open = new List<string>();
                foreach (var d in doors) { using var r = await client.SendAsync(Shop.As(who, new HttpMethod(d.Method), d.Path.Replace("{id:int}", "7"))); if (r.IsSuccessStatusCode) open.Add(d.Path); }
                Console.WriteLine($"    {who ?? "a visitor"}: {open.Count} of {doors.Count} open{(open.Any(o => o.StartsWith("/internal")) ? ", among them " + string.Join(" and ", open.Where(o => o.StartsWith("/internal"))) : "")}");
            }
            Console.WriteLine($"    a test that asks every endpoint \"who may come in here?\" finds without an answer: {string.Join(", ", doors.Where(d => !d.Decided).Select(d => $"{d.Method} {d.Path}"))}");
            await app.DisposeAsync();
        }

        static void Map(WebApplication app)
        {
            static string Ok() => "ok";
            foreach (var p in new[] { "/", "/products", "/products/{id:int}", "/health" }) app.MapGet(p, Ok).AllowAnonymous();
            app.MapPost("/sign-in", Ok).AllowAnonymous();
            var mine = app.MapGroup("").RequireAuthorization();
            foreach (var p in new[] { "/orders", "/orders/{id:int}", "/profile" }) mine.MapGet(p, Ok);
            mine.MapPost("/orders", Ok); mine.MapPut("/profile", Ok);
            var admin = app.MapGroup("/admin").RequireAuthorization("admin");
            admin.MapGet("/users", Ok); admin.MapGet("/prices", Ok); admin.MapPut("/prices", Ok); admin.MapDelete("/users/{id:int}", Ok);
            app.MapGet("/internal/export", Ok);     // "only our own program knows this address"
            app.MapGet("/internal/config", Ok);     // from an afternoon of debugging
        }
    }

    /// <summary>Nora changes her city, and sends one more field along.</summary>
    public static async Task FieldsAsync()
    {
        var nora = new Account { Name = "nora", City = "Oslo" };
        var (app, client) = await Shop.StartAsync(_ => { }, app =>
        {
            app.MapPut("/whole", (Account a) => { nora.City = a.City; nora.IsAdmin = a.IsAdmin; return nora; }).RequireAuthorization();
            app.MapPut("/own-type", (NewProfile p) => { nora.City = p.City; return nora; }).RequireAuthorization();
            app.MapPut("/strict", (StrictProfile p) => { nora.City = p.City; return nora; }).RequireAuthorization();
        });
        foreach (var path in new[] { "whole", "own-type", "strict" })
        {
            nora.IsAdmin = false; nora.City = "Oslo";
            using var r = await client.SendAsync(Shop.As("nora", HttpMethod.Put, "/" + path, new StringContent("""{"city":"Bergen","isAdmin":true}""", Encoding.UTF8, "application/json")));
            Console.WriteLine($"  /{path}: {(int)r.StatusCode}, afterwards {JsonSerializer.Serialize(nora)}");
        }
        await app.DisposeAsync();
    }
}
