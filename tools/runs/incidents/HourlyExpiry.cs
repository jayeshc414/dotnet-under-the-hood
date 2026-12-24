using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using StackExchange.Redis;

// 1,000 product prices in Redis. Every price is stored until the top of the hour, so they all expire together. One "hour" is 10 seconds here.
static class HourlyExpiry
{
    const int Products = 1000, PerSecond = 1000, Hour = 10, Seconds = 32;

    public static async Task Run()
    {
        var cs = await Db.Create("IncidentExpiry", "Max Pool Size=20;Connect Timeout=15");     // the database takes 20 queries at a time from this app
        await using (var con = new SqlConnection(cs))
        {
            await con.OpenAsync();
            await Db.Exec(con, "CREATE TABLE dbo.Products (Id int PRIMARY KEY, Price decimal(9,2) NOT NULL); INSERT dbo.Products SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)), 9.99 FROM sys.all_columns");
        }
        await using var mux = await ConnectionMultiplexer.ConnectAsync(Environment.GetEnvironmentVariable("UTH_REDIS") ?? "localhost:6390");
        await One("as it is", cs, mux, print: true);
        await Task.WhenAll(One("one load per key at a time", cs, mux), One("random TTL, 5 to 15 s", cs, mux), One("a job refreshes all prices before they expire", cs, mux));
    }

    static async Task One(string mode, string cs, ConnectionMultiplexer mux, bool print = false)
    {
        var redis = mux.GetDatabase(); var prefix = $"price:{Guid.NewGuid():N}:"; cs += $";Application Name={mode.Split(',')[0]}"; // its own connection pool
        var clock = Stopwatch.StartNew(); var queries = new int[Seconds + 30]; var results = new List<(int Second, double Ms)>(); var loading = new ConcurrentDictionary<int, Lazy<Task<string>>>();

        TimeSpan Ttl() => mode.StartsWith("random") ? TimeSpan.FromSeconds(5 + Random.Shared.NextDouble() * 10)
            : mode.StartsWith("a job") ? TimeSpan.FromSeconds(3 * Hour)
            : TimeSpan.FromSeconds(Hour - clock.Elapsed.TotalSeconds % Hour);                    // until the top of the hour

        async Task<string> Load(int id)
        {
            Interlocked.Increment(ref queries[(int)clock.Elapsed.TotalSeconds]);
            await using var c = new SqlConnection(cs); await c.OpenAsync();
            await using var cmd = new SqlCommand($"WAITFOR DELAY '00:00:00.060'; SELECT CAST(Price AS varchar(12)) FROM dbo.Products WHERE Id = {id}", c);
            var price = (string)(await cmd.ExecuteScalarAsync())!;
            await redis.StringSetAsync(prefix + id, price, Ttl());
            return price;
        }

        async Task Get(int id)
        {
            if ((await redis.StringGetAsync(prefix + id)).HasValue) { return; }
            if (!mode.StartsWith("one load")) { await Load(id); return; }
            var load = loading.GetOrAdd(id, _ => new Lazy<Task<string>>(() => Load(id)));
            try { await load.Value; } finally { loading.TryRemove(id, out _); }
        }

        async Task RefreshAll()
        {
            Interlocked.Increment(ref queries[(int)clock.Elapsed.TotalSeconds]);
            await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand("SELECT Id, CAST(Price AS varchar(12)) FROM dbo.Products", c);
            await using var r = await cmd.ExecuteReaderAsync(); var batch = redis.CreateBatch(); var writes = new List<Task>();
            while (await r.ReadAsync()) { writes.Add(batch.StringSetAsync(prefix + r.GetInt32(0), r.GetString(1), Ttl())); }
            batch.Execute(); await Task.WhenAll(writes);
        }

        await RefreshAll();                                                                      // the cache starts full
        if (print) { Console.WriteLine("TTL of six keys at 1 s: " + string.Join(", ", await Task.WhenAll(new[] { 7, 128, 333, 512, 790, 941 }.Select(async i => $"{i}: {(await redis.KeyTimeToLiveAsync(prefix + i))!.Value.TotalSeconds:F1} s")))); }
        Array.Clear(queries); clock.Restart(); var rng = new Random(9); using var stop = new CancellationTokenSource();
        var job = mode.StartsWith("a job") ? Task.Run(async () => { try { while (true) { await Task.Delay(8000, stop.Token); await RefreshAll(); } } catch (OperationCanceledException) { } }) : Task.CompletedTask;
        await Task.WhenAll(Enumerable.Range(0, Seconds * PerSecond).Select(i => (i, id: rng.NextDouble() < 0.3 ? rng.Next(1, 31) : rng.Next(1, Products + 1))).ToArray().Select(async x =>
        {
            var due = x.i * 1000.0 / PerSecond; await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, due - clock.Elapsed.TotalMilliseconds)));
            var sw = Stopwatch.StartNew(); await Get(x.id);
            lock (results) { results.Add(((int)(due / 1000), sw.Elapsed.TotalMilliseconds)); }
        }));
        stop.Cancel(); await job;
        lock (mux)
        {
            var ms = results.Select(r => r.Ms).ToList();
            Console.WriteLine($"{mode}: {queries.Sum():N0} queries, most in one second {queries.Max():N0}, p99 {Web.Percentile(ms, 99):N0} ms, slowest {ms.Max():N0} ms");
            if (print)
            {
                Console.WriteLine("second queries p99-ms");
                foreach (var g in results.GroupBy(r => r.Second).OrderBy(g => g.Key)) { Console.WriteLine($"{g.Key,2} {queries[g.Key]} {Web.Percentile([.. g.Select(r => r.Ms)], 99):F0}"); }
            }
        }
    }
}
