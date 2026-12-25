using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Shop;
using Shop.Client;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Critical).AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
Fault.Now = builder.Configuration["fault"] ?? "";
builder.Services.AddAuthentication("cookie").AddCookie("cookie", o => { o.LoginPath = "/signin"; });
builder.Services.AddAuthorization();
if (!Fault.Is("service")) { builder.Services.AddSingleton<OrderStore>(); }
var app = builder.Build();

if (Fault.Is("policy")) // a stricter Content-Security-Policy, copied from a site without WebAssembly
{
    app.Use((context, next) => { context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' 'unsafe-inline'"; return next(context); });
}

app.MapStaticAssets();
app.MapGet("/fault", () => Fault.Now);

var orders = app.MapPost(Routes.Orders, (NewOrder order, [FromServices] OrderStore store, ClaimsPrincipal user) =>
    Results.Ok(store.Add(user.Identity?.Name ?? "", order.Amount - Discount.For(order.Amount))));
if (!Fault.Is("stranger")) { orders.RequireAuthorization(); }

// The list of a customer's orders, and a way to empty it, for the tests with shared data.
app.MapGet("/api/orders/{customer}", (string customer, [FromServices] OrderStore store) => store.Of(customer));
app.MapPost("/api/orders/{customer}", (string customer, [FromServices] OrderStore store) => store.Add(customer, 10));
app.MapDelete("/api/orders/{customer}", (string customer, [FromServices] OrderStore store) => store.Clear(customer));

// Signing in as most apps do it: a form, a slow hash on purpose, a cookie.
var hasher = new PasswordHasher<string>();
var hash = hasher.HashPassword("ada", "secret");
app.MapGet("/signin", () => Results.Content("""
    <!doctype html><html lang="en"><title>Sign in</title><link rel="icon" href="data:,"><form method="post">
    <label>Name <input name="name"></label> <label>Password <input name="password" type="password"></label> <button>Sign in</button></form></html>
    """, "text/html"));
app.MapPost("/signin", async (HttpContext context, [FromForm] string name, [FromForm] string password) =>
{
    if (hasher.VerifyHashedPassword(name, hash, password) == PasswordVerificationResult.Failed) { return Results.Redirect("/signin"); }
    await context.SignInAsync("cookie", new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "cookie")));
    return Results.Redirect("/");
}).DisableAntiforgery();

// A page whose answer takes as long as you say.
app.MapGet("/slow", (int ms) => Results.Content($$"""
    <!doctype html><html lang="en"><title>Slow</title><link rel="icon" href="data:,"><button onclick="fetch('/slow/answer?ms={{ms}}').then(() => document.querySelector('p').textContent = 'Saved')">Save</button><p role="status"></p></html>
    """, "text/html"));
app.MapGet("/slow/answer", async (int ms) => { await Task.Delay(ms); return "ok"; });

app.MapFallbackToFile("index.html");
app.Run();

namespace Shop
{
    public record NewOrder(decimal Amount);

    /// <summary>10 % from 100 € on.</summary>
    public static class Discount
    {
        public static decimal For(decimal amount) => (Fault.Is("limit") ? amount > 100 : amount >= 100) ? amount / 10 : 0;
    }

    /// <summary>The addresses of the API. Its tests use them too, so a new address doesn’t surprise them.</summary>
    public static class Routes
    {
        public static string Orders => Fault.Is("address") ? "/api/v2/orders" : "/api/orders";
    }

    public sealed class OrderStore
    {
        private readonly ConcurrentDictionary<string, ConcurrentQueue<OrderResult>> _orders = new();
        private int _number;
        public OrderResult Add(string customer, decimal total) { var order = new OrderResult(Interlocked.Increment(ref _number), total); _orders.GetOrAdd(customer, _ => new()).Enqueue(order); return order; }
        public OrderResult[] Of(string customer) => _orders.TryGetValue(customer, out var list) ? [.. list] : [];
        public void Clear(string customer) => _orders.TryRemove(customer, out _);
    }
}

