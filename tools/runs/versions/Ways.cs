using System.Net;
using Asp.Versioning;

namespace Versions;

/// <summary>Where does a client say which version it wants?</summary>
public static class Ways
{
    static async Task<(WebApplication, HttpClient)> StartAsync(IApiVersionReader reader, bool path = false, Action<ApiVersioningOptions>? more = null)
    {
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        b.Services.AddProblemDetails();
        b.Services.AddApiVersioning(o =>
        {
            o.ApiVersionReader = reader; o.ReportApiVersions = true; more?.Invoke(o);
            o.Policies.Deprecate(1.0).Effective(new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero)).Link("https://shop.example/docs/v1-ends").Title("Version 1 ends").Type("text/html");
            o.Policies.Sunset(1.0).Effective(new DateTimeOffset(2027, 6, 30, 0, 0, 0, TimeSpan.Zero)).Link("https://shop.example/docs/v1-ends").Title("Version 1 ends").Type("text/html");
        });
        var app = b.Build();
        var products = app.NewVersionedApi().MapGroup(path ? "/v{version:apiVersion}/products" : "/products").HasDeprecatedApiVersion(1.0).HasApiVersion(2.0);
        products.MapGet("/7", () => new { id = 7, name = "Lamp" }).MapToApiVersion(1.0);
        products.MapGet("/7", () => new { id = 7, title = "Lamp", currency = "EUR" }).MapToApiVersion(2.0);
        await app.StartAsync();
        return (app, new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.First()) });
    }

    static HttpRequestMessage Get(string url, string? header = null, string? accept = null)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, url);
        if (header is not null) r.Headers.Add("X-Api-Version", header);
        if (accept is not null) r.Headers.TryAddWithoutValidation("Accept", accept);
        return r;
    }

    public static async Task RunAsync()
    {
        (string What, IApiVersionReader Reader, bool Path, Func<string?, HttpRequestMessage> Ask)[] ways =
        [
            ("path", new UrlSegmentApiVersionReader(), true, v => Get(v is null ? "/products/7" : $"/v{v}/products/7")),
            ("query", new QueryStringApiVersionReader("api-version"), false, v => Get("/products/7" + (v is null ? "" : $"?api-version={v}"))),
            ("header", new HeaderApiVersionReader("X-Api-Version"), false, v => Get("/products/7", header: v)),
            ("media type", new MediaTypeApiVersionReader("v"), false, v => Get("/products/7", accept: v is null ? "application/json" : $"application/json;v={v}")),
        ];
        foreach (var (what, reader, path, ask) in ways)
        {
            var (app, client) = await StartAsync(reader, path); var line = new List<string>();
            foreach (var v in new[] { "1.0", "2.0", "9.0", null })
            {
                using var r = await client.SendAsync(ask(v)); var text = await r.Content.ReadAsStringAsync();
                line.Add($"{v ?? "nothing"}: {(int)r.StatusCode}{(r.IsSuccessStatusCode ? " " + text : text.Contains("\"title\"") ? " " + System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("title").GetString() : "")}");
                if (what == "path" && v == "1.0") { Console.WriteLine("  what version 1 says about itself:"); foreach (var h in r.Headers.Where(h => h.Key is not ("Date" or "Server" or "Transfer-Encoding"))) Console.WriteLine($"    {h.Key}: {string.Join(", ", h.Value)}"); }
            }
            Console.WriteLine($"  {what}: {string.Join(" | ", line)}"); await app.DisposeAsync();
        }
        // a client that has never heard of versions
        var (old, c) = await StartAsync(new QueryStringApiVersionReader("api-version"), more: o => { o.AssumeDefaultVersionWhenUnspecified = true; o.DefaultApiVersion = new(1.0); });
        using (var r = await c.GetAsync("/products/7")) Console.WriteLine($"  query, and \"whoever says nothing gets version 1\": {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        await old.DisposeAsync();
    }

    /// <summary>One address, two versions, and a cache in front that only looks at the address.</summary>
    public static async Task CacheAsync()
    {
        foreach (var knows in new[] { false, true })
        {
            var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
            b.Services.AddOutputCache(); var app = b.Build(); app.UseOutputCache();
            app.MapGet("/products/7", (HttpContext h) => { if (knows) h.Response.Headers.Vary = "X-Api-Version"; return h.Request.Headers["X-Api-Version"] == "2" ? Results.Json(new { id = 7, title = "Lamp" }) : Results.Json(new { id = 7, name = "Lamp" }); })
               .CacheOutput(p => { p.Expire(TimeSpan.FromMinutes(1)); if (knows) p.SetVaryByHeader("X-Api-Version"); });
            await app.StartAsync(); using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.First()) };
            var wrong = 0; for (var i = 0; i < 100; i++) { var v = i % 2 == 0 ? "1" : "2"; using var r = await client.SendAsync(Get("/products/7", header: v)); if ((await r.Content.ReadAsStringAsync()).Contains(v == "1" ? "title" : "name")) wrong++; }
            Console.WriteLine($"  the cache {(knows ? "knows about the header (Vary)" : "only looks at the address")}: {wrong} of 100 answers in the wrong version");
            await app.DisposeAsync();
        }
    }
}
