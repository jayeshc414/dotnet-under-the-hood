using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Browser;

public interface IMails { Task SendAsync(string to, string text); }
public interface IPayments { Task<string> ChargeAsync(decimal amount); }
public sealed class RealMails : IMails { public Task SendAsync(string to, string text) => throw new InvalidOperationException("no mail server here"); }
public sealed class RealPayments : IPayments { public Task<string> ChargeAsync(decimal amount) => throw new InvalidOperationException("that would cost real money"); }

public sealed class FakeMails : IMails { public ConcurrentQueue<string> Sent { get; } = new(); public Task SendAsync(string to, string text) { Sent.Enqueue($"{to}: {text}"); return Task.CompletedTask; } }
public sealed class FakePayments : IPayments { public string? Refuse { get; set; } public Task<string> ChargeAsync(decimal amount) => Refuse is null ? Task.FromResult("paid") : Task.FromResult(Refuse); }

/// <summary>The shop, in the same process as the tests, but on a real port. Since .NET 10 the factory can do that.</summary>
public sealed class ShopFactory : WebApplicationFactory<Program>
{
    public FakeMails Mails { get; } = new(); public FakePayments Payments { get; } = new(); public Microsoft.Extensions.Time.Testing.FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);
    protected override void ConfigureWebHost(IWebHostBuilder b) => b.UseContentRoot(AppContext.BaseDirectory).ConfigureServices(s => { s.AddSingleton<IMails>(Mails); s.AddSingleton<IPayments>(Payments); s.AddSingleton<TimeProvider>(Time); });
    public string Start() { UseKestrel(0); StartServer(); return ClientOptions.BaseAddress.ToString().TrimEnd('/'); }
}

public static class Shop
{
    /// <summary>How long the script of the page takes, on average, in ms. Mostly less, sometimes much more, as in real life.</summary>
    static readonly int Late = int.Parse(Environment.GetEnvironmentVariable("LATE") ?? "60");

    public static WebApplication Build(string[] args)
    {
        var b = WebApplication.CreateBuilder(args); b.Logging.ClearProviders(); b.Services.AddSingleton<IMails, RealMails>(); b.Services.AddSingleton<IPayments, RealPayments>(); b.Services.AddSingleton(TimeProvider.System);
        var app = b.Build(); var orders = 1000; IResult Page(string body, string css = "") => Results.Content(Pages.Frame(body, css), "text/html; charset=utf-8");
        app.MapGet("/click/{how}", (string how) => Page(Pages.Click(how)));
        app.MapGet("/product/{version}", (string version) => Page(version == "before" ? Pages.ProductBefore : Pages.ProductAfter));
        app.MapGet("/api/products/7", () => new { id = 7, name = "Lamp", price = 49.90m });
        app.MapPost("/api/orders", async (IPayments pay, IMails mails) => { var paid = await pay.ChargeAsync(49.90m); if (paid != "paid") return Results.Problem(paid, statusCode: 402); var id = Interlocked.Increment(ref orders); await mails.SendAsync("ada@shop.example", $"Thank you for order {id}"); return Results.Created($"/orders/{id}", new { id }); });
        app.MapGet("/session", (HttpContext c, TimeProvider time) => { c.Response.Cookies.Append("since", time.GetUtcNow().ToUnixTimeSeconds().ToString()); return Page(Pages.Session); });
        app.MapGet("/api/me", (HttpContext c, TimeProvider time) => time.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(long.Parse(c.Request.Cookies["since"]!)) < TimeSpan.FromMinutes(30) ? Results.Ok("Ada") : Results.Unauthorized());
        app.MapGet("/invoice", () => Page("""<h1>Invoice</h1><p id=date></p><p id=sum></p><script>date.textContent = new Date('2026-12-31T23:30:00Z').toLocaleDateString(); sum.textContent = (1249.9).toLocaleString(undefined, { style: 'currency', currency: 'EUR' });</script>"""));
        app.MapGet("/look", (string? fault, string? alive, string? font) => Page(Pages.Look(fault, alive is not null), Pages.LookCss(fault, font)));
        app.MapGet("/form", () => Page(string.Concat(Enumerable.Range(1, 10).Select(i => $"<p><label>Field {i} <input></label> <label><input type=checkbox> Tick {i}</label> <button>Save {i}</button></p>")) + "<p role=status></p><script>document.querySelectorAll('button').forEach(b => b.onclick = () => document.querySelector('[role=status]').textContent = b.textContent + ' done')</script>"));
        app.MapGet("/late/{version}", (string version) => Page(Pages.Late(version == "after")));
        app.MapGet("/late.js", async () => { await Task.Delay((int)(-Math.Log(1 - Random.Shared.NextDouble()) * Late)); return Results.Content("b.onclick = () => { s.textContent = 'ordered'; }; b.disabled = false;", "text/javascript"); });
        return app;
    }
}
