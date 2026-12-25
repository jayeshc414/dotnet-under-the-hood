using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Azure.Cosmos;

namespace NoSqlLab;

/// <summary>Documents in the Azure Cosmos DB emulator (vNext, Linux). It knows the API but no request units: it answers "1" to everything, so no cost comes from here.</summary>
static class Documents
{
    // The address and the key are the same for every emulator in the world; they're in its documentation.
    static readonly CosmosClient Client = new("http://localhost:8081", "C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==",
        new CosmosClientOptions { ConnectionMode = ConnectionMode.Gateway, LimitToEndpoint = true, UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull } });

    static async Task<Container> NewAsync(string name, params string[] key)
    {
        Database db = await Client.CreateDatabaseIfNotExistsAsync("lab");
        try { await db.GetContainer(name).DeleteContainerAsync(); } catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
        return (await db.CreateContainerAsync(new ContainerProperties(name, [.. key]))).Container;
    }

    record Review(string By, int Stars, string Text);
    record Product(string Id, string Name, List<Review> Reviews);
    static Review Write(int i) => new($"customer-{i}", 1 + i % 5, $"Review no. {i}: " + new string('x', 180));

    /// <summary>All reviews inside of the product. Each new one sends everything again.</summary>
    public static async Task ArrayAsync()
    {
        var products = await NewAsync("products", "/id"); var p = new Product("lamp-7", "Desk lamp", []); await products.CreateItemAsync(p, new PartitionKey(p.Id)); long sent = 0; var size = 0;
        int[] show = [1, 10, 100, 1_000, 2_000, 4_000, 6_000, 8_000, 9_000];      // the real service stops at 2 MB with 413; the emulator lets a bit more pass
        for (var i = 1; i <= 9_000; i++)
        {
            p.Reviews.Add(Write(i)); size = JsonSerializer.SerializeToUtf8Bytes(p, JsonSerializerOptions.Web).Length; sent += size;
            if (!show.Contains(i)) { continue; }                            // only send the interesting ones; the sum counts all of them
            var t = Stopwatch.GetTimestamp();
            try { await products.ReplaceItemAsync(p, p.Id, new PartitionKey(p.Id)); Console.WriteLine($"review {i,6:N0}: the document has {size / 1024.0,8:N1} KB, sent again as a whole in {Stopwatch.GetElapsedTime(t).TotalMilliseconds:0} ms, {sent / 1e6:N1} MB so far"); }
            catch (CosmosException e) { Console.WriteLine($"review {i,6:N0}: {size / 1024.0:N1} KB, {(int)e.StatusCode} {e.StatusCode}; so far {sent / 1e6:N0} MB sent for {i * 250 / 1e6:N1} MB of reviews"); return; }
        }
    }

    record Ref(string Id, string? Name = null, string? Customer = null, string[]? Products = null, int? Price = null);
    record Line(string Product, string Name, int Price); record Buyer(string Id, string Name); record Whole(string Id, Buyer Customer, Line[] Lines);
    /// <summary>The page of an order: one document that only knows numbers, or one that has everything in it.</summary>
    public static async Task PageAsync()
    {
        var c = await NewAsync("pages", "/id"); PartitionKey Pk(string id) => new(id); async Task Put(object o, string id) => await c.UpsertItemAsync(o, Pk(id)); async Task<Ref> Get(string id) => (await c.ReadItemAsync<Ref>(id, Pk(id))).Resource;
        await Put(new Ref("ada", "Ada"), "ada"); foreach (var p in new[] { "lamp", "desk", "chair" }) { await Put(new Ref(p, p, Price: 10), p); } await Put(new Ref("o1", Customer: "ada", Products: ["lamp", "desk", "chair"]), "o1"); await Put(new { id = "o2", customer = new { id = "ada", name = "Ada" }, lines = new[] { new { product = "lamp", name = "lamp", price = 10 }, new { product = "desk", name = "desk", price = 10 }, new { product = "chair", name = "chair", price = 10 } } }, "o2");
        async Task Time(string name, int reads, Func<Task> page) { for (var i = 0; i < 50; i++) { await page(); } var ms = new List<double>(); for (var i = 0; i < 200; i++) { var t = Stopwatch.GetTimestamp(); await page(); ms.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } ms.Sort(); Console.WriteLine($"{name,-44} {reads} reads, median {ms[100]:0.0} ms, p99 {ms[198]:0.0} ms"); }
        await Time("numbers only, one after the other", 5, async () => { var o = await Get("o1"); await Get(o.Customer!); foreach (var p in o.Products!) { await Get(p); } });
        await Time("numbers only, the order first, then the rest", 5, async () => { var o = await Get("o1"); await Task.WhenAll(o.Products!.Append(o.Customer!).Select(Get)); });
        await Time("everything in one document", 1, () => c.ReadItemAsync<Whole>("o2", Pk("o2")));
    }

    record Stock(string Id, int Left);
    /// <summary>Fifty people take one lamp each. Read, subtract, write.</summary>
    public static async Task EtagAsync()
    {
        var shop = await NewAsync("stock", "/id"); var pk = new PartitionKey("lamp-7");
        foreach (var how in new[] { "read, subtract, write", "the same with If-Match", "patch: increment by -1" })
        {
            await shop.UpsertItemAsync(new Stock("lamp-7", 100), pk); var again = 0; var worst = 0; var w = Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(0, 50).Select(async _ =>
            {
                if (how.StartsWith("patch")) { await shop.PatchItemAsync<Stock>("lamp-7", pk, [PatchOperation.Increment("/left", -1)]); return; }
                for (var tries = 1; ; tries++)
                {
                    var read = await shop.ReadItemAsync<Stock>("lamp-7", pk);
                    try { await shop.ReplaceItemAsync(read.Resource with { Left = read.Resource.Left - 1 }, "lamp-7", pk, how.Contains("If-Match") ? new ItemRequestOptions { IfMatchEtag = read.ETag } : null); lock (shop) { worst = Math.Max(worst, tries); } return; }
                    catch (CosmosException e) when (e.StatusCode == HttpStatusCode.PreconditionFailed) { Interlocked.Increment(ref again); await Task.Delay(Random.Shared.Next(20)); }
                }
            }));
            Console.WriteLine($"{how,-26} 50 sold, stock says {(await shop.ReadItemAsync<Stock>("lamp-7", pk)).Resource.Left} instead of 50; {again} times 412, worst {worst} tries, {w.ElapsedMilliseconds} ms");
        }
    }

    record Item(string Id, string Customer, string Type, decimal? Total = null, int? Left = null);
    public static async Task BatchAsync()
    {
        var shop = await NewAsync("shop", "/customer"); var ada = new PartitionKey("ada");
        await shop.CreateItemAsync(new Item("ada", "ada", "customer"), ada); for (var i = 1; i <= 20; i++) { await shop.CreateItemAsync(new Item($"order-{i}", "ada", "order", i * 10), ada); }
        var it = shop.GetItemQueryIterator<Item>(new QueryDefinition("SELECT * FROM c"), requestOptions: new() { PartitionKey = ada }); var page = await it.ReadNextAsync();
        Console.WriteLine($"one question, one partition: {string.Join(", ", page.GroupBy(x => x.Type).Select(g => $"{g.Count()} {g.Key}"))}");
        var good = await shop.CreateTransactionalBatch(ada).CreateItem(new Item("order-21", "ada", "order", 99)).PatchItem("ada", [PatchOperation.Set("/total", 99)]).ExecuteAsync();
        Console.WriteLine($"batch of two in one partition: {(int)good.StatusCode} {good.StatusCode}, " + string.Join(", ", good.Select(r => (int)r.StatusCode)));
        var bad = await shop.CreateTransactionalBatch(ada).CreateItem(new Item("order-22", "ada", "order", 1)).CreateItem(new Item("order-1", "ada", "order", 1)).ExecuteAsync();
        Console.WriteLine($"the second one exists already: {(int)bad.StatusCode} {bad.StatusCode}, " + string.Join(", ", bad.Select(r => (int)r.StatusCode)) + $"; order-22 saved: {(await shop.ReadItemStreamAsync("order-22", ada)).IsSuccessStatusCode}");
        var foreign = await shop.CreateTransactionalBatch(ada).CreateItem(new Item("order-23", "ada", "order", 1)).CreateItem(new Item("order-24", "ben", "order", 1)).ExecuteAsync();
        Console.WriteLine($"one of them belongs to Ben: {(int)foreign.StatusCode} {foreign.StatusCode}: {foreign.ErrorMessage?.Split('\n')[0]}");
        try { var many = shop.CreateTransactionalBatch(ada); for (var i = 0; i < 101; i++) { many.CreateItem(new Item($"m{i}", "ada", "x")); } var r = await many.ExecuteAsync(); Console.WriteLine($"101 in one batch: {(int)r.StatusCode} {r.StatusCode} {r.ErrorMessage?.Split('\n')[0]}"); } catch (Exception e) { Console.WriteLine($"101 in one batch: {e.GetType().Name} {e.Message.Split('\n')[0]}"); }
    }

    record OrderV2(string Id, string Customer, decimal Total, string Currency, int? Version = null);
    /// <summary>A document from before the shop knew currencies.</summary>
    public static async Task OldAsync()
    {
        var orders = await NewAsync("old", "/customer"); var ada = new PartitionKey("ada");
        for (var i = 1; i <= 100; i++) { await orders.CreateItemAsync<object>(i <= 90 ? new { id = $"o{i}", customer = "ada", total = 10m } : new { id = $"o{i}", customer = "ada", total = 10m, currency = "EUR", version = 2 }, ada); }
        var old = (await orders.ReadItemAsync<OrderV2>("o1", ada)).Resource; Console.WriteLine($"read an old one: currency is {(old.Currency is null ? "null, although the type says string" : old.Currency)}");
        try { Console.WriteLine(old.Currency!.ToUpperInvariant()); } catch (NullReferenceException e) { Console.WriteLine("  and then: " + e.GetType().Name); }
        async Task<int> Count(string where) { var it = orders.GetItemQueryIterator<int>("SELECT VALUE COUNT(1) FROM c WHERE " + where); return (await it.ReadNextAsync()).First(); }
        Console.WriteLine($"currency = 'EUR': {await Count("c.currency = 'EUR'")} of 100; currency != 'EUR': {await Count("c.currency != 'EUR'")}; NOT IS_DEFINED(currency): {await Count("NOT IS_DEFINED(c.currency)")}");
        static OrderV2 Now(OrderV2 o) => o.Version is null ? o with { Currency = "EUR", Version = 2 } : o; var fixedOne = Now(old); await orders.ReplaceItemAsync(fixedOne, "o1", ada);
        Console.WriteLine($"brought up to date while reading and saved with the next change: {await Count("c.version = 2")} of 100 have version 2");
    }

    record Gone(string Id, string Customer, string Status, bool? Deleted = null, int? Ttl = null);
    /// <summary>Three orders in the search. One is deleted the hard way, one gets a mark and a time to live.</summary>
    public static async Task GoneAsync()
    {
        Database db = await Client.CreateDatabaseIfNotExistsAsync("lab"); foreach (var n in new[] { "gone", "goneleases" }) { try { await db.GetContainer(n).DeleteContainerAsync(); } catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound) { } }
        var orders = (await db.CreateContainerAsync(new ContainerProperties("gone", "/customer") { DefaultTimeToLive = -1 })).Container; var leases = (await db.CreateContainerAsync(new ContainerProperties("goneleases", "/id"))).Container; var ada = new PartitionKey("ada");
        var search = new ConcurrentDictionary<string, string>(); var got = new ConcurrentQueue<string>();
        var feed = orders.GetChangeFeedProcessorBuilder<Gone>("search", (ChangeFeedProcessorContext _, IReadOnlyCollection<Gone> docs, CancellationToken _) => { foreach (var d in docs) { got.Enqueue($"{d.Id} {(d.Deleted is true ? "deleted" : d.Status)}"); if (d.Deleted is true) { search.TryRemove(d.Id, out var _); } else { search[d.Id] = d.Status; } } return Task.CompletedTask; }).WithInstanceName("a").WithLeaseContainer(leases).WithPollInterval(TimeSpan.FromMilliseconds(300)).WithStartTime(DateTime.MinValue.ToUniversalTime()).Build();
        for (var i = 1; i <= 3; i++) { await orders.CreateItemAsync(new Gone("o" + i, "ada", "open"), ada); }
        await feed.StartAsync(); await Task.Delay(3_000); Console.WriteLine($"in the search: {string.Join(", ", search.Keys.Order())}"); got.Clear();
        await orders.DeleteItemAsync<Gone>("o2", ada); await orders.ReplaceItemAsync(new Gone("o3", "ada", "open", Deleted: true, Ttl: 5), "o3", ada);
        await Task.Delay(3_000); Console.WriteLine($"o2 deleted, o3 marked: the feed shows [{string.Join(", ", got)}], in the search: {string.Join(", ", search.Keys.Order())}");
        async Task<bool> There(string id) => (await orders.ReadItemStreamAsync(id, ada)).IsSuccessStatusCode; Console.WriteLine($"after 3 s o3 is in the database: {await There("o3")}"); await Task.Delay(6_000); Console.WriteLine($"after 9 s: {await There("o3")}; the feed showed nothing more: {got.Count == 1}");
        await feed.StopAsync();
    }

    /// <summary>One feed range for each physical partition: that's how a program finds out how many there are.</summary>
    public static async Task RangesAsync() { var c = await NewAsync("ranges", "/customer"); Console.WriteLine($"feed ranges: {(await c.GetFeedRangesAsync()).Count}"); }

    record Doc(string Id, string Customer, string Status, int No);
    /// <summary>Order o1 changes five times, o2 is deleted, and the program that listens dies in the middle of a batch.</summary>
    public static async Task FeedAsync()
    {
        var orders = await NewAsync("feed", "/customer"); var leases = await NewAsync("leases", "/id"); var ada = new PartitionKey("ada");
        var got = new ConcurrentQueue<Doc>(); ChangeFeedProcessor Listen(string name, Func<IReadOnlyCollection<Doc>, Task> work) => orders.GetChangeFeedProcessorBuilder<Doc>("search", (ChangeFeedProcessorContext _, IReadOnlyCollection<Doc> docs, CancellationToken _) => work(docs)).WithInstanceName(name).WithLeaseContainer(leases).WithPollInterval(TimeSpan.FromMilliseconds(300)).WithStartTime(DateTime.MinValue.ToUniversalTime()).Build();
        for (var i = 1; i <= 5; i++) { await orders.UpsertItemAsync(new Doc("o1", "ada", i == 5 ? "sent" : "step " + i, i), ada); }
        await orders.CreateItemAsync(new Doc("o2", "ada", "open", 1), ada); await orders.DeleteItemAsync<Doc>("o2", ada);
        var first = Listen("a", docs => { foreach (var d in docs) { got.Enqueue(d); } return Task.CompletedTask; }); await first.StartAsync(); await Task.Delay(4_000); await first.StopAsync();
        Console.WriteLine($"o1 changed five times, o2 was created and deleted. The feed shows: {string.Join(", ", got.Select(d => $"{d.Id} {d.Status} (no. {d.No})"))}"); got.Clear();
        for (var i = 10; i < 20; i++) { await orders.CreateItemAsync(new Doc("o" + i, "ada", "open", 1), ada); }
        var crashed = false; var seen = new ConcurrentDictionary<string, int>();
        var second = Listen("a", docs => { foreach (var d in docs) { seen.AddOrUpdate(d.Id, 1, (_, n) => n + 1); if (d.Id == "o15" && !crashed) { crashed = true; throw new InvalidOperationException("the search doesn't answer"); } } return Task.CompletedTask; }); await second.StartAsync();
        var w = Stopwatch.StartNew(); while (w.Elapsed.TotalSeconds < 45 && !(seen.Count >= 10 && crashed && seen.GetValueOrDefault("o19") > 0)) { await Task.Delay(200); }
        await second.StopAsync(); Console.WriteLine($"ten new orders, an error at o15: after {w.Elapsed.TotalSeconds:0.0} s " + string.Join(", ", seen.OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Value}x")));
    }
}
