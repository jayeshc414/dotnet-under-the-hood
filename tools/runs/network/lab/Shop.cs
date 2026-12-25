using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NetworkLab;

/// <summary>Behind the lesson "CORS and the question before the question": a page (shop.lab), an API (api.lab) and the page of somebody else (evil.lab), all on port 443. See ../cors.</summary>
static class Shop
{
    static int _questions, _orders;

    /// <summary>--order cors-first|cors-last|automatic · --handler yes|no (UseExceptionHandler) · --maxage seconds · --cors listed|none</summary>
    public static async Task RunAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args); builder.Logging.SetMinimumLevel(LogLevel.Critical); var o = builder.Configuration; var order = o["order"] ?? "cors-first"; var chain = new X509Certificate2Collection(Certificates.Between());
        builder.WebHost.ConfigureKestrel(k => k.ListenAnyIP(443, l => l.UseHttps(h => { h.ServerCertificateSelector = (_, name) => Certificates.For(name is "shop.lab" or "evil.lab" ? name : "api.lab"); h.ServerCertificateChain = chain; })));
        builder.Services.AddAuthentication("demo").AddScheme<AuthenticationSchemeOptions, Demo>("demo", null); builder.Services.AddAuthorization(); builder.Services.AddProblemDetails();
        builder.Services.AddCors(c => c.AddDefaultPolicy(p => { if (o["cors"] == "none") { return; } p.WithOrigins("https://shop.lab").AllowAnyHeader().AllowAnyMethod(); if (o["maxage"] is { } s) { p.SetPreflightMaxAge(TimeSpan.FromSeconds(int.Parse(s))); } }));
        var app = builder.Build();
        app.Use((http, next) => { if (http.Request.Method == "OPTIONS") { Interlocked.Increment(ref _questions); } return next(); });
        if (o["handler"] == "yes") { app.UseExceptionHandler(); }
        if (order == "cors-first") { app.UseCors(); app.UseAuthentication(); app.UseAuthorization(); } else if (order == "cors-last") { app.UseAuthentication(); app.UseAuthorization(); app.UseCors(); } else { app.UseCors(); }

        app.MapGet("/", () => Results.Content("<!doctype html><title>page</title><link rel=\"icon\" href=\"data:,\"><p>page</p>", "text/html"));
        app.MapGet("/orders/{id:int}", (int id) => new { id, total = 84.00 });
        app.MapPut("/orders/{id:int}", (int id) => Results.NoContent()); app.MapDelete("/orders/{id:int}", (int id) => Results.NoContent());
        app.MapPost("/orders", (HttpRequest r) => { Interlocked.Increment(ref _orders); return Results.Ok(new { orders = _orders }); });
        app.MapGet("/private", () => "secret").RequireAuthorization();
        app.MapGet("/boom", string () => throw new InvalidOperationException("The database is down"));
        // A page that measures by itself and reports to its own server, so no developer tools are needed.
        app.MapGet("/measure", () => Results.Content(Page, "text/html"));
        app.MapPost("/report", async (HttpRequest r) => Console.WriteLine(await new StreamReader(r.Body).ReadToEndAsync()));
        app.MapGet("/seen", () => new { questions = Interlocked.Exchange(ref _questions, 0), orders = _orders });
        await app.StartAsync(); if (o["dns"] != "off") { _ = NameServer.RunAsync(System.Net.IPAddress.Any); }
        Console.WriteLine("ready"); await app.WaitForShutdownAsync();
    }

    const string Page = """
        <!doctype html><title>measure</title><link rel="icon" href="data:,"><script type="module">
        const api = 'https://api.lab', token = { headers: { authorization: 'Bearer ada' } }, pause = ms => new Promise(f => setTimeout(f, ms));
        const seen = async () => (await (await fetch(api + '/seen')).json()).questions;
        const times = async (name, address, options, n, gap = 0) => {
          await seen(); const t = [];
          for (let i = 0; i < n; i++) { const from = performance.now(); await (await fetch(address(i), options)).text(); t.push(Math.round(performance.now() - from)); if (gap) await pause(gap); }
          await fetch('/report', { method: 'POST', body: `${name}: ${t.join(', ')} ms; ${await seen()} questions before` });
        };
        await fetch(api + '/orders/1'); await (await fetch(api + '/orders/2', token)).text();
        await times('the same address, plain       ', () => api + '/orders/7', {}, 6);
        await times('the same address, with a token', () => api + '/orders/7', token, 6);
        await times('the same, every 6 seconds     ', () => api + '/orders/7', token, 3, 6000);
        await times('six addresses, with a token   ', i => api + '/orders/' + (20 + i), token, 6);
        await times('six addresses, same origin    ', i => '/orders/' + (20 + i), token, 6);
        await fetch('/report', { method: 'POST', body: 'done' });
        </script>
        """;

    sealed class Demo(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e) : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(Request.Headers.Authorization == "Bearer ada"
            ? AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "Ada")], "demo")), "demo")) : AuthenticateResult.NoResult());
    }
}
