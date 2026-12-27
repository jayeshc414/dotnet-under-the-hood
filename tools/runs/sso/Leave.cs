using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;

/// <summary>Kim leaves the company on 3 June at 17:00. The account over there is closed at once. How long does Kim get into our portal? One visit each morning at 9, with the same browser.</summary>
static class Leave
{
    sealed class Clock : TimeProvider { public DateTimeOffset Now; public override DateTimeOffset GetUtcNow() => Now; }

    public static async Task Run()
    {
        var start = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero); var leaves = new DateTimeOffset(2026, 6, 3, 17, 0, 0, TimeSpan.Zero);
        foreach (var how in new[] { "the cookie as it is: 14 days, and longer with each visit", "a cookie for 8 hours, then back to their house", "they tell us (SCIM), and we look at each request" })
        {
            var clock = new Clock { Now = start }; await using var a = await House.Start(new("a-17", "kim@wholesaler.example", "Kim")); var closed = new HashSet<string>(); // our table of people, "active" = false
            var (app, url) = await Portal.Start(new() { ["wholesaler.example"] = a }, cookie: o =>
            {
                o.TimeProvider = clock; if (how.Contains("8 hours")) { o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false; }
                if (how.Contains("SCIM")) { o.Events.OnValidatePrincipal = async c => { if (closed.Contains(c.Principal!.FindFirst("sub")!.Value)) { c.RejectPrincipal(); await c.HttpContext.SignOutAsync("cookie"); } }; }
            }, more: x => x.MapMethods("/scim/v2/Users/{id}", ["PATCH"], (string id, JsonElement body) => { foreach (var op in body.GetProperty("Operations").EnumerateArray()) { if (op.GetProperty("path").GetString() == "active" && !op.GetProperty("value").GetBoolean()) { closed.Add(id); } } return Results.NoContent(); }));
            await using var stop = app; var browser = new Browser(); int visits = 0, trips = 0; string? last = null, first = null;
            async Task<bool> Visit() { visits++; var body = (await browser.Go(new(url, "orders"))).Body; if (!body.StartsWith("Hello")) { trips++; body = (await browser.Go(new(url, "login?email=kim@wholesaler.example"))).Body; } return body.StartsWith("Hello"); }
            for (var day = 0; day < 365; day++)
            {
                clock.Now = start.AddDays(day); if (clock.Now > leaves) { a.Disabled.Add("a-17"); }
                if (clock.Now > leaves && how.Contains("SCIM") && closed.Count == 0)
                {
                    clock.Now = leaves.AddMinutes(10); Console.Write($"   {how}: 10 minutes after leaving: {(await Visit() ? "still in" : "out")}; ");
                    using var http = new HttpClient(); using var r = await http.PatchAsync(new Uri(url, "scim/v2/Users/a-17"), JsonContent.Create(new { schemas = new[] { "urn:ietf:params:scim:api:messages:2.0:PatchOp" }, Operations = new[] { new { op = "replace", path = "active", value = false } } }, options: new JsonSerializerOptions()));
                    clock.Now = leaves.AddMinutes(40); Console.WriteLine($"after their message ({(int)r.StatusCode}), at the latest after 40 minutes: {(await Visit() ? "still in" : "out")}"); clock.Now = start.AddDays(day);
                }
                if (await Visit()) { last = $"{clock.Now:d MMMM yyyy, HH:mm}"; } else { first ??= $"{clock.Now:d MMMM yyyy, HH:mm}"; }
            }
            Console.WriteLine($"{how,-58} last time in: {last}, out for the first time: {first ?? "never, in a whole year"}   ({trips} times to their house)");
        }
    }
}
