using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Graph;

public static class Jobs
{
    public static bool StockIsDown, RuleOnTheCustomer;

    static async Task<(WebApplication App, HttpClient Client)> StartAsync(Action<HotChocolate.Execution.Configuration.IRequestExecutorBuilder>? more = null, int way = 0, bool stored = false, bool cached = false)
    {
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        b.Services.AddDbContext<Shop>(o => o.UseSqlServer(Shop.Connection).AddInterceptors(new Counter())); b.Services.AddScoped(_ => new Me(1)); b.Services.AddOutputCache(); b.Services.AddMemoryCache();
        var graph = b.Services.AddGraphQLServer().AddTypes(); more?.Invoke(graph);
        var app = b.Build(); app.UseOutputCache(); if (way > 0) app.Use(async (c, next) => { await Task.Delay(way); await next(); });       // the way there and back
        var door = app.MapGraphQL(); if (cached) door.CacheOutput(); if (stored) app.MapGraphQLPersistedOperations("/graphql/stored").CacheOutput();
        app.MapGet("/api/products", (Shop db, int take) => db.Products.AsNoTracking().OrderBy(p => p.Id).Take(take).ToListAsync());
        app.MapGet("/api/cached/products", (Shop db, int take) => db.Products.AsNoTracking().OrderBy(p => p.Id).Take(take).ToListAsync()).CacheOutput();
        app.MapGet("/api/sellers/{id:int}", (Shop db, int id) => db.Sellers.AsNoTracking().FirstAsync(s => s.Id == id));
        app.MapGet("/api/products/{id:int}/reviews", (Shop db, int id) => db.Reviews.AsNoTracking().Where(r => r.ProductId == id).ToListAsync());
        app.MapGet("/api/pages/products", (Shop db) => db.Products.AsNoTracking().OrderBy(p => p.Id).Take(20).Select(p => new { p.Name, p.Price, seller = db.Sellers.First(s => s.Id == p.SellerId).Name, stars = db.Reviews.Where(r => r.ProductId == p.Id).Select(r => r.Stars).ToList() }).ToListAsync());
        await app.StartAsync(); return (app, new HttpClient(new SocketsHttpHandler { UseProxy = false, MaxConnectionsPerServer = 6 }) { BaseAddress = new Uri(app.Urls.First()), Timeout = TimeSpan.FromMinutes(2) });
    }

    static HttpRequestMessage Ask(string query, string? accept = null, string? cost = null, string? raw = null)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, "/graphql") { Content = new StringContent(raw ?? JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json") };
        if (accept is not null) r.Headers.TryAddWithoutValidation("Accept", accept); if (cost is not null) r.Headers.Add("GraphQL-Cost", cost); return r;
    }

    const string PageQuery = "{ products(first: 20) { name price seller { name } reviews { stars } } }";

    public static async Task PageAsync()
    {
        var (app, c) = await StartAsync(way: 50); int calls = 0; long bytes = 0;
        async Task<string> Get(string url) { var s = await c.GetStringAsync(url); Interlocked.Increment(ref calls); Interlocked.Add(ref bytes, s.Length); return s; }
        async Task Rest()
        {
            var products = JsonDocument.Parse(await Get("/api/products?take=20")).RootElement.EnumerateArray().ToList();
            await Task.WhenAll(products.Select(p => p.GetProperty("sellerId").GetInt32()).Distinct().Select(id => Get($"/api/sellers/{id}")).Concat(products.Select(p => Get($"/api/products/{p.GetProperty("id").GetInt32()}/reviews"))));
        }
        async Task Graph() { using var r = await c.SendAsync(Ask(PageQuery)); var s = await r.Content.ReadAsStringAsync(); calls++; bytes += s.Length; if (s.Contains("\"errors\"")) Console.WriteLine(s[..300]); }
        foreach (var (what, run) in new (string, Func<Task>)[] { ("REST, one resource at a time", Rest), ("an endpoint made for this page", () => Get("/api/pages/products")), ("GraphQL", Graph) })
        {
            for (var i = 0; i < 5; i++) await run(); (calls, bytes, Counter.Commands) = (0, 0, 0); var t = Stopwatch.StartNew(); await run();
            Console.WriteLine($"  {what}: {calls} calls, {bytes / 1000.0:0.0} kB, {Counter.Commands} SQL commands, {t.ElapsedMilliseconds} ms (50 ms of it the way, per call; 6 connections)");
        }
        await app.DisposeAsync();
    }

    public static async Task LoadersAsync()
    {
        var (app, c) = await StartAsync(o => o.ModifyCostOptions(x => x.EnforceCostLimits = false));
        foreach (var (what, query) in new[]
        {
            ("one by one", "{ products(first: 20) { name sellerOneByOne { name } reviewsOneByOne { stars } } }"), ("one by one, 50 products", "{ products(first: 50) { name sellerOneByOne { name } reviewsOneByOne { stars } } }"),
            ("DataLoader", PageQuery), ("DataLoader, 50 products", PageQuery.Replace("20", "50")), ("DataLoader, only names", "{ products(first: 20) { name } }"), ("DataLoader, one level more", "{ products(first: 20) { name reviews { stars customer { name } } } }"),
        })
        {
            for (var i = 0; i < 20; i++) (await c.SendAsync(Ask(query))).Dispose(); Counter.Commands = 0; var t = Stopwatch.StartNew(); string s = "";
            for (var i = 0; i < 20; i++) { using var r = await c.SendAsync(Ask(query)); s = await r.Content.ReadAsStringAsync(); } var ms = t.Elapsed.TotalMilliseconds / 20;
            Console.WriteLine($"  {what}: {Counter.Commands / 20} SQL commands, {ms:0.0} ms, {s.Length / 1000.0:0.0} kB{(s.Contains("\"errors\"") ? " ERRORS " + s[..200] : "")}");
        }
        await app.DisposeAsync();
    }

    public static async Task StatusAsync()
    {
        var (app, c) = await StartAsync();
        foreach (var accept in new[] { null, "application/json", "application/graphql-response+json" })
        {
            var line = new List<string>();
            foreach (var (what, query, raw, down) in new[] { ("fine", "{ products(first: 20) { name stock } }", (string?)null, false), ("stock is down, Int!", "{ products(first: 20) { name stock } }", null, true), ("stock is down, Int", "{ products(first: 20) { name stockIfKnown } }", null, true), ("a field that doesn't exist", "{ products(first: 1) { titel } }", null, false), ("not even JSON", "", "{ hello", false) })
            {
                StockIsDown = down; using var r = await c.SendAsync(Ask(query, accept, raw: raw)); var s = await r.Content.ReadAsStringAsync(); line.Add($"{what}: {(int)r.StatusCode}");
                if (accept is null) Console.WriteLine($"    {what}: {(int)r.StatusCode}, {s.Split("\"name\"").Length - 1} names, {s.Split("\"message\"").Length - 1} errors: {s[..Math.Min(s.Length, 200)]}");
            }
            StockIsDown = false; Console.WriteLine($"  Accept: {accept ?? "(nothing)"}: {string.Join(" | ", line)}");
        }
        await app.DisposeAsync();
    }

    public static async Task CostAsync()
    {
        string Nest(int depth, string more = "") => $"{{ products{more}(first: 20) {{ name " + string.Concat(Enumerable.Repeat($"reviews{more} {{ product {{ ", depth)) + (depth > 0 ? "name" : "") + string.Concat(Enumerable.Repeat(" } }", depth)) + " } }";
        var (guarded, g) = await StartAsync(); var (free, f) = await StartAsync(x => x.RemoveMaxAllowedFieldCycleDepthRule()); var (open, o) = await StartAsync(x => x.RemoveMaxAllowedFieldCycleDepthRule().ModifyCostOptions(y => y.EnforceCostLimits = false));
        async Task<string> TryAsync(HttpClient c, string q)
        {
            using var r = await c.SendAsync(Ask(q, cost: "report")); var root = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
            string Cost(JsonElement e) => $"field cost {e.GetProperty("fieldCost")}, type cost {e.GetProperty("typeCost")}";
            return root.TryGetProperty("errors", out var x) ? $"refused, {x[0].GetProperty("message")} {x[0].GetProperty("extensions")}" : $"allowed, {Cost(root.GetProperty("extensions").GetProperty("operationCost"))}";
        }
        for (var i = 0; i < 5; i++) (await o.SendAsync(Ask(Nest(2)))).Dispose();
        for (var depth = 0; depth <= 5; depth++)
        {
            var t = Stopwatch.StartNew(); using var r = await o.SendAsync(Ask(Nest(depth)), HttpCompletionOption.ResponseHeadersRead); await using var body = await r.Content.ReadAsStreamAsync(); var buffer = new byte[81920]; long n = 0; int read; while ((read = await body.ReadAsync(buffer)) > 0) n += read;
            Console.WriteLine($"  {depth} rounds, {Nest(depth).Length} characters: without any limit {t.ElapsedMilliseconds:N0} ms, {n / 1e6:0.000} MB");
            Console.WriteLine($"    lists without a size: {await TryAsync(f, Nest(depth, "Unsized"))}"); Console.WriteLine($"    lists with a size: {await TryAsync(f, Nest(depth))}"); if (depth > 2) Console.WriteLine($"    as it comes, with the rule about cycles: {await TryAsync(g, Nest(depth))}");
        }
        Console.WriteLine($"  the page of the shop: {await TryAsync(g, PageQuery)}");
        await guarded.DisposeAsync(); await free.DisposeAsync(); await open.DisposeAsync();
    }

    public static async Task DoorAsync()
    {
        foreach (var rule in new[] { false, true })
        {
            RuleOnTheCustomer = rule; var (app, c) = await StartAsync(x => x.ModifyCostOptions(y => y.EnforceCostLimits = false));
            int mine = 0, others = 0; for (var id = 1; id <= 300; id += 10) { using var r = await c.SendAsync(Ask($"{{ order(id: {id}) {{ id customerId address }} }}")); var s = await r.Content.ReadAsStringAsync(); if (s.Contains("\"customerId\":1,")) mine++; else if (s.Contains("customerId")) others++; }
            using var back = await c.SendAsync(Ask("{ products(first: 50) { reviews { customer { id orders { id address } } } } }")); var root = JsonDocument.Parse(await back.Content.ReadAsStringAsync()).RootElement;
            var orders = root.GetProperty("data").GetProperty("products").EnumerateArray().SelectMany(p => p.GetProperty("reviews").EnumerateArray()).Select(r => r.GetProperty("customer")).SelectMany(k => k.GetProperty("orders").EnumerateArray().Select(x => (Customer: k.GetProperty("id").GetInt32(), Order: x.GetProperty("id").GetInt32()))).Distinct().ToList();
            Console.WriteLine($"  {(rule ? "the rule sits on the customer" : "the rule sits on the query")}: order(id) for 30 numbers: {mine} mine, {others} of others; one query through the reviews: {orders.Count(x => x.Customer == 1)} mine, {orders.Count(x => x.Customer != 1)} orders of {orders.Where(x => x.Customer != 1).Select(x => x.Customer).Distinct().Count()} other customers");
            await app.DisposeAsync();
        }
        RuleOnTheCustomer = false;
    }

    public static async Task CacheAsync()
    {
        const string Names = "{ products(first: 20) { name } }";
        var (app, c) = await StartAsync(g => g.UsePersistedOperationPipeline().AddInMemoryOperationDocumentStorage(), stored: true);
        async Task Measure(string what, Func<Task<HttpResponseMessage>> ask) { Counter.Commands = 0; var ok = 0; for (var i = 0; i < 100; i++) { using var r = await ask(); if (r.IsSuccessStatusCode && !(await r.Content.ReadAsStringAsync()).Contains("\"errors\"")) ok++; } Console.WriteLine($"  {what}, 100 times: {ok} fine, {Counter.Commands} SQL commands"); }
        await Measure("GET /api/products", () => c.GetAsync("/api/cached/products?take=20"));
        await Measure("POST /graphql, the same query", () => c.SendAsync(Ask(Names)));
        await Measure("GET /graphql?query=", () => c.GetAsync("/graphql?query=" + Uri.EscapeDataString(Names)));
        var (warm, w) = await StartAsync(cached: true); const string Long = "/graphql?query="; async Task Warm(string what, Func<Task<HttpResponseMessage>> ask) { Counter.Commands = 0; for (var i = 0; i < 100; i++) (await ask()).Dispose(); Console.WriteLine($"  with CacheOutput() on /graphql: {what}, 100 times: {Counter.Commands} SQL commands"); }
        await Warm("POST", () => w.SendAsync(Ask(Names))); await Warm("GET ?query=", () => w.GetAsync(Long + Uri.EscapeDataString(Names))); await Warm("GET ?query=, a blank more", () => w.GetAsync(Long + Uri.EscapeDataString(Names + " "))); await warm.DisposeAsync();
        Console.WriteLine($"  the address: {(Long + Uri.EscapeDataString(Names)).Length} characters for the names, {(Long + Uri.EscapeDataString(PageQuery)).Length} for the page, {"/graphql/stored/names".Length} for a stored one");
        var store = await StoreAsync(app, "names", Names); Console.WriteLine($"  stored as \"names\" ({store})");
        await Measure("GET /graphql/stored/names", () => c.GetAsync("/graphql/stored/names"));
        await app.DisposeAsync();

        // only what our own pages have been built with
        var (closed, k) = await StartAsync(g => g.UsePersistedOperationPipeline().AddInMemoryOperationDocumentStorage().ModifyRequestOptions(o => o.PersistedOperations.OnlyAllowPersistedDocuments = true), stored: true); await StoreAsync(closed, "names", Names);
        foreach (var (what, r) in new[] { ("a stored query", await k.GetAsync("/graphql/stored/names")), ("the same as free text", await k.SendAsync(Ask(Names))), ("somebody else's query", await k.SendAsync(Ask("{ products(first: 50) { reviews { customer { orders { address } } } } }"))) })
        { var s = await r.Content.ReadAsStringAsync(); Console.WriteLine($"  only stored queries, {what}: {(int)r.StatusCode} {s[..Math.Min(s.Length, 170)]}"); r.Dispose(); }
        await closed.DisposeAsync();
    }

    public static async Task SchemaAsync()
    {
        var (app, c) = await StartAsync(o => o.ModifyCostOptions(x => x.EnforceCostLimits = false));
        var executor = await app.Services.GetRequiredService<HotChocolate.Execution.IRequestExecutorProvider>().GetExecutorAsync();
        var sdl = executor.Schema.ToString()!.Split("\n\n"); foreach (var type in new[] { "type Query", "type Product", "type Mutation" }) Console.WriteLine(string.Join("\n", sdl.Where(x => x.Contains(type + " ")).Select(x => "  " + x.Replace("\n", "\n  "))));
        async Task<(int Status, string Text)> TextAsync(HttpClient k, string q) { using var r = await k.SendAsync(Ask(q)); return ((int)r.StatusCode, await r.Content.ReadAsStringAsync()); }
        Shop.Made = Counter.Commands = 0; await TextAsync(c, "{ products(first: 20) { name sellerOneByOne { name } reviewsOneByOne { stars } } }"); Console.WriteLine($"  one query, one by one: {Counter.Commands} SQL commands, {Shop.Made} DbContexts");
        Shop.Made = Counter.Commands = 0; await TextAsync(c, PageQuery); Console.WriteLine($"  one query, DataLoader: {Counter.Commands} SQL commands, {Shop.Made} DbContexts");
        foreach (var kind in new[] { "query", "mutation" }) { await TextAsync(c, kind + " { a: slow }"); var t = Stopwatch.StartNew(); var x = await TextAsync(c, kind + " { a: slow b: slow c: slow }"); Console.WriteLine($"  {kind}, three fields of 100 ms: {t.ElapsedMilliseconds} ms {x.Text}"); }
        foreach (var q in new[] { "{ __schema { types { name } } }", "{ __typename }", "{ products(first: 1) { cost } }", "{ products(first: 1) { colour } }" }) { var x = await TextAsync(c, q); Console.WriteLine($"  {app.Environment.EnvironmentName}: {q}: {x.Status} {x.Text[..Math.Min(x.Text.Length, 210)]}"); }
        foreach (var url in new[] { "/graphql?sdl", "/graphql/schema.graphql", "/graphql" }) { using var r = await c.SendAsync(new HttpRequestMessage(HttpMethod.Get, url) { Headers = { { "Accept", "text/html" } } }); var s = await r.Content.ReadAsStringAsync(); Console.WriteLine($"  GET {url}: {(int)r.StatusCode} {r.Content.Headers.ContentType} {s.Length:N0} characters: {s[..Math.Min(s.Length, 80)].ReplaceLineEndings(" ")}"); }
        await app.DisposeAsync();
        var (shut, k) = await StartAsync(o => o.ModifyServerOptions(x => x.EnableSchemaRequests = false)); using var no = await k.GetAsync("/graphql?sdl"); var body = await no.Content.ReadAsStringAsync(); Console.WriteLine($"  EnableSchemaRequests = false, GET /graphql?sdl: {(int)no.StatusCode} {body[..Math.Min(body.Length, 160)]}");
        using var file = await k.GetAsync("/graphql/schema.graphql"); Console.WriteLine($"  EnableSchemaRequests = false, GET /graphql/schema.graphql: {(int)file.StatusCode}"); await shut.DisposeAsync();
    }

    static async Task<string> StoreAsync(WebApplication app, string name, string query)
    {
        var executor = await app.Services.GetRequiredService<HotChocolate.Execution.IRequestExecutorProvider>().GetExecutorAsync(); var store = executor.Schema.Services.GetRequiredService<HotChocolate.PersistedOperations.IOperationDocumentStorage>();
        await store.SaveAsync(new HotChocolate.Language.OperationDocumentId(name), new HotChocolate.Execution.OperationDocumentSourceText(query)); return store.GetType().Name;
    }
}
