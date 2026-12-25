using System.Text;

namespace Owasp;

/// <summary>A06, Insecure Design: four requests that are all valid. Nobody has said what isn't allowed.</summary>
public static class Rules
{
    record Line(int Id, int Quantity, decimal? Price = null);
    record Order(Line[] Lines, string[]? Coupons = null);

    public static async Task RunAsync()
    {
        var price = new Dictionary<int, decimal> { [1] = 90m, [2] = 30m };
        var seats = 500; var held = new Dictionary<string, int>();
        var (app, client) = await Shop.StartAsync(_ => { }, app =>
        {
            app.MapPost("/careless/orders", (Order o) =>
            {
                var sum = o.Lines.Sum(l => l.Quantity * (l.Price ?? price[l.Id]));
                foreach (var c in o.Coupons ?? []) if (c == "WELCOME10") sum -= o.Lines.Sum(l => l.Quantity * price[l.Id]) * 0.10m;
                return Results.Ok(new { toPay = sum });
            });
            app.MapPost("/careful/orders", (Order o) =>
            {
                if (o.Lines.Length is 0 or > 50 || o.Lines.Any(l => l.Quantity is < 1 or > 20 || !price.ContainsKey(l.Id))) return Results.BadRequest("1 to 20 of each");
                if (o.Coupons is { Length: > 1 }) return Results.BadRequest("one coupon for each order");
                var sum = o.Lines.Sum(l => l.Quantity * price[l.Id]);                                          // our price, whatever the request says
                if (o.Coupons is ["WELCOME10"]) sum *= 0.90m;
                return Results.Ok(new { toPay = sum });
            });
            app.MapPost("/careless/seats/{count:int}", (int count, HttpContext c) => { if (seats < count) return Results.Conflict("sold out"); seats -= count; return Results.Ok(new { held = count, left = seats }); });
            app.MapPost("/careful/seats/{count:int}", (int count, HttpContext c) =>
            {
                var who = c.Request.Headers["X-User"].ToString(); if (held.GetValueOrDefault(who) + count > 6) return Results.BadRequest("six for each person");
                if (seats < count) return Results.Conflict("sold out"); held[who] = held.GetValueOrDefault(who) + count; seats -= count; return Results.Ok(new { held = count, left = seats });
            });
        });
        (string What, string Path, string Body)[] tries =
        [
            ("an ordinary order: one lamp, one chair", "orders", """{"lines":[{"id":1,"quantity":1},{"id":2,"quantity":1}]}"""),
            ("one lamp and minus four chairs", "orders", """{"lines":[{"id":1,"quantity":1},{"id":2,"quantity":-4}]}"""),
            ("a lamp with its own idea of the price", "orders", """{"lines":[{"id":1,"quantity":1,"price":0.01}]}"""),
            ("a lamp with the same coupon ten times", "orders", $$"""{"lines":[{"id":1,"quantity":1}],"coupons":[{{string.Join(",", Enumerable.Repeat("\"WELCOME10\"", 10))}}]}"""),
            ("500 seats on hold, without paying", "seats/500", "{}"),
        ];
        foreach (var kind in new[] { "careless", "careful" })
        {
            seats = 500; Console.WriteLine($"  {kind}:");
            foreach (var (what, path, body) in tries)
            {
                using var r = await client.SendAsync(Shop.As("nora", HttpMethod.Post, $"/{kind}/{path}", new StringContent(body, Encoding.UTF8, "application/json")));
                Console.WriteLine($"    {what}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
            }
        }
        await app.DisposeAsync();
    }
}
