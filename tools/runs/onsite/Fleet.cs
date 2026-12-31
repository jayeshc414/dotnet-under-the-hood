using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

/// <summary>Forty customers, each with a database of their own, on four different versions. One update for all of them, and one customer with whom it can't work.</summary>
static class Fleet
{
    static readonly string Server = Environment.GetEnvironmentVariable("SQL") ?? ""; static string To(string db) => $"{Server};TrustServerCertificate=True;Database={db};Application Name=fleet";
    static async Task<T> One<T>(string db, string sql) { await using var c = new SqlConnection(To(db)); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = 600 }; var r = await q.ExecuteScalarAsync(); return r is null or DBNull ? default! : (T)Convert.ChangeType(r, typeof(T)); }
    static Task Do(string db, string sql) => One<string>(db, sql);

    /// <summary>Every change has a number, and none is ever changed again once a customer has it.</summary>
    static readonly (int Version, string What, string Sql)[] Steps =
    [
        (4, "a remark on each order", "ALTER TABLE Orders ADD Remark nvarchar(500) NULL;"),
        (5, "a country for each buyer", "ALTER TABLE Buyers ADD Country char(2) NOT NULL CONSTRAINT DF_Country DEFAULT 'DE';"),
        (6, "orders found by day", "CREATE INDEX IX_Orders_PlacedAt ON Orders (PlacedAt) INCLUDE (Total);"),
        (7, "an e-mail address belongs to one buyer", "CREATE UNIQUE INDEX UX_Buyers_Email ON Buyers (Email);"),
        (8, "a place for returns", "CREATE TABLE Returns (Id int IDENTITY PRIMARY KEY, OrderId int NOT NULL REFERENCES Orders (Id), Pieces int NOT NULL);"),
        (9, "the orders of a buyer, newest first", "CREATE INDEX IX_Orders_Buyer ON Orders (BuyerId, PlacedAt DESC) INCLUDE (Total);"),
    ];
    static string Name(int customer) => $"portal_c{customer:00}";
    static int VersionOf(int customer) => customer switch { 5 => 3, 11 or 24 or 38 => 6, _ => 8 };       // nobody has them all on the same one
    static int OrdersOf(int customer) => customer == 23 ? 3_000_000 : 20_000;

    public static async Task Run()
    {
        var w = Stopwatch.StartNew(); await Fresh(); Console.WriteLine($"40 databases in {w.Elapsed.TotalSeconds:0} s: {await Report()}");
        w.Restart(); await Update(at_once: 1); Console.WriteLine($"one after the other: {w.Elapsed.TotalSeconds:0.0} s: {await Report()}");
        await Fresh(); w.Restart(); var bad = await Update(at_once: 8); var took = w.Elapsed; Console.WriteLine($"\neight at a time: {took.TotalSeconds:0.0} s: {await Report()}"); foreach (var b in bad) { Console.WriteLine($"   {b}"); }
        Console.WriteLine($"the slowest: {string.Join(", ", times.OrderByDescending(t => t.Value).Take(3).Select(t => $"{t.Key} {t.Value.TotalSeconds:0.0} s"))}; all the others together {times.Where(t => t.Key != "customer 23").Sum(t => t.Value.TotalSeconds):0.0} s");
        w.Restart(); await Update(at_once: 8); Console.WriteLine($"\nonce more, nothing repaired: {w.Elapsed.TotalSeconds:0.0} s: {await Report()}");
        Console.WriteLine($"customer 17: {await One<string>(Name(17), "SELECT STRING_AGG(CONCAT(Email, ' x ', n), ', ') FROM (SELECT Email, COUNT(*) n FROM Buyers GROUP BY Email HAVING COUNT(*) > 1) t")}"); await Do(Name(17), "UPDATE Buyers SET Email = CONCAT('old-', Id, '-', Email) WHERE Id IN (SELECT MAX(Id) FROM Buyers GROUP BY Email HAVING COUNT(*) > 1)");
        w.Restart(); await Update(at_once: 8); Console.WriteLine($"repaired, once more: {w.Elapsed.TotalSeconds:0.0} s: {await Report()}");
        await Ask(); await Lock(pooled: true); await Lock(pooled: false); await Waiting(online: false); await Waiting(online: true);
    }

    /// <summary>The same question to all forty, a week before: who has data that the new step can't take? Changes nothing.</summary>
    static async Task Ask()
    {
        await Fresh(); var w = Stopwatch.StartNew(); var found = new ConcurrentBag<string>();
        await Parallel.ForEachAsync(Enumerable.Range(1, 40), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (n, _) => { var twice = await One<int>(Name(n), "SELECT COUNT(*) FROM (SELECT Email FROM Buyers GROUP BY Email HAVING COUNT(*) > 1) t"); if (twice > 0) { found.Add($"customer {n}: {twice} addresses that two buyers share"); } });
        Console.WriteLine($"\nasked a week before: all 40 in {w.Elapsed.TotalMilliseconds:0} ms: {string.Join("; ", found)}; still {await Report()}");
    }

    /// <summary>Two updates of the same database: the first one takes a lock for its session and is done after a second. When does the second one get it? It waits for five seconds at most.</summary>
    static async Task Lock(bool pooled)
    {
        async Task<string> Take(int hold) { var w = Stopwatch.StartNew(); await using var c = new SqlConnection($"{To(Name(1))};Pooling={pooled};Max Pool Size=5"); await c.OpenAsync(); await using var q = new SqlCommand("DECLARE @r int; EXEC @r = sp_getapplock 'schema', 'Exclusive', 'Session', 5000; SELECT @r", c); var r = (int)(await q.ExecuteScalarAsync())!; var waited = w.Elapsed; await Task.Delay(hold); return r >= 0 ? $"got it after {waited.TotalSeconds:0.0} s" : $"gave up after {waited.TotalSeconds:0.0} s"; }
        var first = Take(1000); await Task.Delay(200); var second = await Take(0); Console.WriteLine($"a lock for the session, connections {(pooled ? "from the pool" : "without a pool")}: the first one {await first} and has closed its connection after 1 s; the second one {second}"); SqlConnection.ClearAllPools();
    }

    /// <summary>Customer 23 has three million orders. How long does a new order wait while the index is being built?</summary>
    static async Task Waiting(bool online)
    {
        var db = Name(23); await Do(db, "DROP INDEX IF EXISTS IX_Orders_Buyer ON Orders"); using var over = new CancellationTokenSource(); var waits = new ConcurrentBag<double>();
        var shop = Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () => { while (!over.IsCancellationRequested) { var t = Stopwatch.StartNew(); await Do(db, "INSERT Orders (BuyerId, Total, PlacedAt) VALUES (5, 10, SYSUTCDATETIME())"); waits.Add(t.Elapsed.TotalMilliseconds); await Task.Delay(10); } })));
        await Task.Delay(500); var w = Stopwatch.StartNew(); await Do(db, $"CREATE INDEX IX_Orders_Buyer ON Orders (BuyerId, PlacedAt DESC) INCLUDE (Total) WITH (ONLINE = {(online ? "ON" : "OFF")})"); var took = w.Elapsed; await Task.Delay(300); over.Cancel(); await shop; var s = waits.Order().ToArray();
        Console.WriteLine($"index on 3,000,000 orders, ONLINE = {(online ? "ON" : "OFF")}: {took.TotalSeconds:0.0} s; {s.Length} new orders meanwhile, half of them within {s[s.Length / 2]:0} ms, the longest waits {s[^1]:0} ms, {s.Count(x => x > 100)} wait for more than 100 ms");
    }

    static readonly ConcurrentDictionary<string, TimeSpan> times = new();
    static async Task<List<string>> Update(int at_once)
    {
        var bad = new ConcurrentBag<string>(); times.Clear();
        await Parallel.ForEachAsync(Enumerable.Range(1, 40), new ParallelOptions { MaxDegreeOfParallelism = at_once }, async (n, _) =>
        {
            var w = Stopwatch.StartNew(); var has = await One<int>(Name(n), "SELECT MAX(Version) FROM SchemaVersion");
            foreach (var s in Steps.Where(s => s.Version > has))
            {
                try { await Do(Name(n), $"SET XACT_ABORT ON; BEGIN TRAN; {s.Sql} INSERT SchemaVersion (Version, At) VALUES ({s.Version}, SYSUTCDATETIME()); COMMIT;"); }   // the change and its number together, or neither
                catch (SqlException e) { bad.Add($"customer {n} stays on {await One<int>(Name(n), "SELECT MAX(Version) FROM SchemaVersion")}: step {s.Version} ({s.What}): {e.Message.ReplaceLineEndings(" ")}"); break; }
            }
            times[$"customer {n}"] = w.Elapsed;
        }); return [.. bad];
    }
    static async Task<string> Report() { var v = await Task.WhenAll(Enumerable.Range(1, 40).Select(n => One<int>(Name(n), "SELECT MAX(Version) FROM SchemaVersion"))); return string.Join(", ", v.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"version {g.Key}: {g.Count()}")); }

    static async Task Fresh()
    {
        await Parallel.ForEachAsync(Enumerable.Range(1, 40), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (n, _) =>
        {
            var db = Name(n); await Do("master", $"IF DB_ID('{db}') IS NOT NULL BEGIN ALTER DATABASE {db} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {db}; END; CREATE DATABASE {db}; ALTER DATABASE {db} SET RECOVERY SIMPLE;");
            await Do(db, $"""
                CREATE TABLE SchemaVersion (Version int PRIMARY KEY, At datetime2(0) NOT NULL); INSERT SchemaVersion VALUES (1, SYSUTCDATETIME()), (2, SYSUTCDATETIME()), (3, SYSUTCDATETIME());
                CREATE TABLE Buyers (Id int IDENTITY PRIMARY KEY, Name nvarchar(60) NOT NULL, Email varchar(120) NOT NULL);
                INSERT Buyers (Name, Email) SELECT CONCAT('Buyer ', n), CONCAT('buyer', {(n == 17 ? "CASE WHEN n IN (412, 913) THEN n - 100 ELSE n END" : "n")}, '@shop.example') FROM (SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) n FROM sys.all_columns) t;
                CREATE TABLE Orders (Id int IDENTITY PRIMARY KEY, BuyerId int NOT NULL, Total decimal(10,2) NOT NULL, PlacedAt datetime2(0) NOT NULL);
                INSERT Orders WITH (TABLOCK) (BuyerId, Total, PlacedAt) SELECT 1 + n % 1000, (n * CAST(7919 AS bigint) % 500000) / 100.0, DATEADD(second, n % 30000000, '2026-01-01') FROM (SELECT TOP ({OrdersOf(n)}) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) n FROM sys.all_columns a CROSS JOIN sys.all_columns b) t;
                """);
            foreach (var s in Steps.Where(s => s.Version <= (n == 17 ? 6 : VersionOf(n)))) { await Do(db, $"{s.Sql} INSERT SchemaVersion (Version, At) VALUES ({s.Version}, SYSUTCDATETIME());"); }
        });
    }
}
