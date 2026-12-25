using System.Text.RegularExpressions;

namespace Owasp;

/// <summary>A02, Security Misconfiguration: the same mistake, once with ASPNETCORE_ENVIRONMENT=Development and once with Production.</summary>
public static class Telling
{
    public static async Task RunAsync()
    {
        foreach (var environment in new[] { "Development", "Production" })
        {
            var (app, client) = await Shop.StartAsync(b => b.Services.AddProblemDetails(), app =>
            {
                if (!app.Environment.IsDevelopment()) app.UseExceptionHandler();
                app.MapGet("/orders/{id:int}", string (int id) => throw new InvalidOperationException($"Order {id}: sql-prod-3.shop.internal doesn't answer (user shop_app)"));
            }, environment);
            foreach (var accept in new[] { "text/html", "application/json" })
            {
                using var r = new HttpRequestMessage(HttpMethod.Get, "/orders/7");
                r.Headers.Add("Accept", accept); r.Headers.Add("Cookie", ".AspNetCore.Cookies=CfDJ8-nora-is-signed-in");
                using var a = await client.SendAsync(r); var text = await a.Content.ReadAsStringAsync();
                var told = new (string, bool)[] { ("the server's name", text.Contains("sql-prod-3")), ("the user of the database", text.Contains("shop_app")), ("folders and files", text.Contains("Telling.cs")), ("lines of the source code", text.Contains("doesn&#x27;t answer (user") && text.Contains("MapGet")), ("Nora's cookie", text.Contains("CfDJ8-nora")), ("calls in the stack", text.Contains("Microsoft.AspNetCore.Routing")) };
                var facts = told.Where(t => t.Item2).Select(t => t.Item1).ToList();
                Console.WriteLine($"  {environment}, {accept}: {(int)a.StatusCode}, {text.Length:N0} characters; it tells {facts.Count} things: {string.Join(", ", facts)}");
                if (environment == "Production") Console.WriteLine($"    {text[..Math.Min(text.Length, 260)]}");
                else if (accept == "application/json") Console.WriteLine("    " + string.Join("\n    ", Regex.Split(text, "\n").Take(3)));
            }
            await app.DisposeAsync();
        }
    }
}
