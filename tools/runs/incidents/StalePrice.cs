using System.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

// Three instances, each with its own in-memory cache (10 s here, 10 minutes in the story). A price changes from 49 to 39 at 5.3 s.
static class StalePrice
{
    public static async Task Run()
    {
        await using var mux = await ConnectionMultiplexer.ConnectAsync(Environment.GetEnvironmentVariable("UTH_REDIS") ?? "localhost:6390");
        var modes = new[] { "clear the cache on the instance that made the change", "one shared cache in Redis, key deleted after the update", "own caches, and a message tells every instance to drop the key", "own caches that keep a price for 1 s",
            "HybridCache (own caches plus Redis), RemoveAsync on the instance that made the change" };
        var reports = await Task.WhenAll(modes.Select((m, i) => One(m, 5420 + i * 3, mux, i)));
        foreach (var r in reports) { Console.Write(r); }
    }

    static async Task<string> One(string mode, int port, ConnectionMultiplexer mux, int index)
    {
        var price = 49; var redis = mux.GetDatabase(); var key = $"price:{Guid.NewGuid():N}"; var channel = RedisChannel.Literal("changed:" + key);
        var ttl = TimeSpan.FromSeconds(index == 3 ? 1 : 10); var caches = new List<MemoryCache>(); var apps = new List<WebApplication>();
        async Task<int> FromDatabase() { await Task.Delay(5); return Volatile.Read(ref price); }
        for (var n = 0; n < 3; n++)
        {
            var cache = new MemoryCache(new MemoryCacheOptions()); caches.Add(cache);
            if (index == 2) { await mux.GetSubscriber().SubscribeAsync(channel, (_, k) => cache.Remove((string)k!)); }
            HybridCache? hybrid = null;
            if (index == 4)
            {
                var services = new ServiceCollection(); services.AddStackExchangeRedisCache(o => o.Configuration = Environment.GetEnvironmentVariable("UTH_REDIS") ?? "localhost:6390");
                services.AddHybridCache(o => o.DefaultEntryOptions = new() { Expiration = ttl, LocalCacheExpiration = ttl }); hybrid = services.BuildServiceProvider().GetRequiredService<HybridCache>();
            }
            async Task<int> Price()
            {
                if (hybrid is not null) { return await hybrid.GetOrCreateAsync(key, async _ => await FromDatabase()); }
                if (index == 1)
                {
                    var hit = await redis.StringGetAsync(key); if (hit.HasValue) { return (int)hit; }
                    var fresh = await FromDatabase(); await redis.StringSetAsync(key, fresh, ttl); return fresh;
                }
                return await cache.GetOrCreateAsync(key, e => { e.AbsoluteExpirationRelativeToNow = ttl; return FromDatabase(); });
            }
            apps.Add(await Web.Start(port + n, app =>
            {
                app.MapGet("/price", Price);
                app.MapPost("/checkout", async (bool fromDatabase) => fromDatabase ? await FromDatabase() : await Price());
                app.MapPost("/price", async (int value) =>
                {
                    Volatile.Write(ref price, value);
                    if (index == 1) { await redis.KeyDeleteAsync(key); } else if (index == 2) { await mux.GetSubscriber().PublishAsync(channel, key); } else if (hybrid is not null) { await hybrid.RemoveAsync(key); } else { cache.Remove(key); }
                });
            }));
        }
        var clients = Enumerable.Range(0, 3).Select(n => Web.Client(port + n)).ToArray(); var next = -1;
        HttpClient Balanced() => clients[(uint)Interlocked.Increment(ref next) % 3];                 // round robin, like the load balancer
        await Task.WhenAll(clients.Select(c => c.GetStringAsync("/price"))); await Task.WhenAll(clients.Select(c => c.GetStringAsync("/price")));

        var clock = Stopwatch.StartNew(); var results = new List<(double At, int Price)>(); int cached = 0, database = 0, orders = 0; var seen = new List<string>(); double changedAt = 0;
        var change = Task.Run(async () => { await Task.Delay(5300); changedAt = clock.Elapsed.TotalSeconds; await clients[0].PostAsync("/price?value=39", null); });
        var customer = Task.Run(async () => { await Task.Delay(5700); for (var i = 0; i < 9; i++) { seen.Add(await Balanced().GetStringAsync("/price")); await Task.Delay(211); } });
        await Task.WhenAll(Enumerable.Range(0, 16 * 200).Select(async i =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(i * 5)); var at = clock.Elapsed.TotalSeconds; var shown = int.Parse(await Balanced().GetStringAsync("/price"));
            lock (results) { results.Add((at, shown)); }
            if (i % 20 != 0 || at < 5.4) { return; }                                                 // one visitor in twenty buys
            var a = await (await Balanced().PostAsync("/checkout?fromDatabase=false", null)).Content.ReadAsStringAsync(); var b = await (await Balanced().PostAsync("/checkout?fromDatabase=true", null)).Content.ReadAsStringAsync();
            Interlocked.Increment(ref orders); if (a == "49") { Interlocked.Increment(ref cached); } if (b == "49") { Interlocked.Increment(ref database); }
        }));
        await Task.WhenAll(change, customer);
        var after = results.Where(r => r.At > changedAt).ToList(); var stale = after.Where(r => r.Price == 49).ToList();
        var text = $"{mode}: {stale.Count:N0} of {after.Count:N0} page views showed the old price, the last one {(stale.Count == 0 ? 0 : (stale.Max(r => r.At) - changedAt) * 1000):N0} ms after the change; one customer refreshing saw {string.Join(" ", seen)}\n";
        if (index == 0)
        {
            text += $"  orders after the change: {orders}; charged the old price when checkout uses the cached price: {cached}; when it reads the database: {database}\nsecond old new\n"
                + string.Concat(results.GroupBy(r => (int)r.At).OrderBy(g => g.Key).Select(g => $"{g.Key,2} {g.Count(r => r.Price == 49)} {g.Count(r => r.Price == 39)}\n"));
        }
        foreach (var a in apps) { await a.StopAsync(); }
        return text;
    }
}
