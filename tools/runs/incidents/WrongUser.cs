// "Orders" became a singleton in a performance clean-up. It still takes the scoped CurrentUser in its constructor.
static class WrongUser
{
    static readonly Dictionary<string, string> Db = new() { ["ana"] = "A-1001, A-1007", ["ben"] = "B-2040", ["chen"] = "C-3110, C-3112" };

    class CurrentUser(IHttpContextAccessor http)
    {
        public string Name { get; } = http.HttpContext!.Request.Headers["X-User"]!;   // read once, when the object is built
    }

    class Orders(CurrentUser user)
    {
        public string Mine() => $"{user.Name}'s orders: {Db[user.Name]}";
    }

    static Task<WebApplication> Start(int port, bool singleton, string environment) => Task.Run(async () =>
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        b.Logging.ClearProviders(); b.WebHost.UseUrls($"http://127.0.0.1:{port}");
        b.Services.AddHttpContextAccessor();
        b.Services.AddScoped<CurrentUser>();
        if (singleton) { b.Services.AddSingleton<Orders>(); } else { b.Services.AddScoped<Orders>(); }
        var app = b.Build();
        app.MapGet("/orders", (Orders o) => o.Mine());
        await app.StartAsync();
        return app;
    });

    static async Task Ask(int port, params string[] users)
    {
        using var http = Web.Client(port);
        foreach (var u in users)
        {
            using var m = new HttpRequestMessage(HttpMethod.Get, "/orders"); m.Headers.Add("X-User", u);
            var response = await http.SendAsync(m);
            Console.WriteLine($"  signed in as {u,-4} -> GET /orders -> {await response.Content.ReadAsStringAsync()}");
        }
    }

    public static async Task Run()
    {
        Console.WriteLine("version 2 (AddSingleton<Orders>), Production:");
        await using (var app = await Start(5403, singleton: true, "Production")) { await Ask(5403, "ana", "ben", "chen", "ben"); }
        Console.WriteLine("the same version after a restart:");
        await using (var app = await Start(5404, singleton: true, "Production")) { await Ask(5404, "ben", "ana", "chen"); }
        Console.WriteLine("version 2 again, 2,000 requests from the three users:");
        foreach (var parallel in new[] { 1, 50 })
        {
            await using var app = await Start(5407, singleton: true, "Production"); using var http = Web.Client(5407); var names = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            async ValueTask One(int i, CancellationToken ct)
            {
                using var m = new HttpRequestMessage(HttpMethod.Get, "/orders"); m.Headers.Add("X-User", Db.Keys.ElementAt(i % 3)); using var r = await http.SendAsync(m, ct);
                names.AddOrUpdate((await r.Content.ReadAsStringAsync(ct)).Split('\'')[0], 1, (_, n) => n + 1);
            }
            await One(parallel == 1 ? 0 : 1, default);                 // the first caller after the start: ana, then ben
            await Parallel.ForEachAsync(Enumerable.Range(0, 2000), new ParallelOptions { MaxDegreeOfParallelism = parallel }, One);
            Console.WriteLine($"  {parallel,2} at a time, first caller {(parallel == 1 ? "ana" : "ben")}: {string.Join(", ", names.Select(n => $"{n.Value:N0} answers with {n.Key}'s orders"))}");
        }
        Console.WriteLine("version 1 (AddScoped<Orders>), Production:");
        await using (var app = await Start(5405, singleton: false, "Production")) { await Ask(5405, "ana", "ben", "chen"); }
        foreach (var environment in new[] { "Local", "Development" })
        {
            Console.WriteLine($"version 2, ASPNETCORE_ENVIRONMENT={environment}:");
            try { await using var app = await Start(5406, singleton: true, environment); Console.WriteLine("  started without a complaint"); }
            catch (AggregateException e) { Console.WriteLine($"  Build() threw: {e.InnerException!.InnerException!.Message}"); }
        }
        await SharedState();
    }

    // The other version of this bug: per-request state kept in a field of a shared object. It only shows when requests overlap.
    class Shared { public string Name = ""; }

    static async Task SharedState()
    {
        await using var app = await Web.Start(5410, app => app.MapGet("/orders", async (HttpRequest r, Shared s) =>
        {
            s.Name = r.Headers["X-User"]!;
            await Task.Delay(5);                                     // any await lets another request overwrite the field
            return s.Name;
        }), b => b.Services.AddSingleton<Shared>());
        using var http = Web.Client(5410);
        Console.WriteLine("per-request state in a field of a singleton, 2,000 requests from 200 users:");
        foreach (var parallel in new[] { 1, 5, 50 })
        {
            var wrong = 0;
            await Parallel.ForEachAsync(Enumerable.Range(0, 2000), new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, ct) =>
            {
                using var m = new HttpRequestMessage(HttpMethod.Get, "/orders"); m.Headers.Add("X-User", $"user{i % 200}");
                using var response = await http.SendAsync(m, ct);
                if (await response.Content.ReadAsStringAsync(ct) != $"user{i % 200}") { Interlocked.Increment(ref wrong); }
            });
            Console.WriteLine($"  {parallel,2} at a time: {wrong} answers for the wrong user ({wrong / 20.0:F0}%)");
        }
    }
}
