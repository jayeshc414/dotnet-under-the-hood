using System.Collections.Concurrent;

/// <summary>
/// 1,000 orders: placed, released, cancelled. Each message is delivered twice, and one of twenty fails at first and comes again after a while.
/// Everybody here recognises a message that they've already had. That's not enough: the old one that comes late isn't a duplicate.
/// </summary>
static class Parcel
{
    static readonly string[] path = ["placed", "released", "cancelled"];
    const string Compare = """
        SELECT o.id, o.state, last.state
        FROM orders o JOIN inbox last ON last.order_id = o.id
        WHERE last.version = (SELECT max(version) FROM inbox WHERE order_id = o.id)
          AND last.version <> o.version
        """;

    public static async Task Run()
    {
        foreach (var how in new[] { "each message once", "look at the number, then write", "one statement" })
        {
            using var db = new Db("CREATE TABLE inbox(id TEXT PRIMARY KEY, order_id INT, version INT, state TEXT); CREATE TABLE orders(id INT PRIMARY KEY, version INT, state TEXT)");
            for (var i = 0; i < 1000; i++) { db.Do("INSERT INTO orders VALUES($i, 0, 'new')", ("$i", i)); }
            var rnd = new Random(3); var fail = Enumerable.Range(0, 3000).Select(_ => rnd.NextDouble() < 0.05).ToArray(); var since = new ConcurrentDictionary<int, long>(); int twice = 0, late = 0;
            var (app, url) = await Host.Start(a => a.MapPost("/{id:int}/{version:int}/{state}", async (int id, int version, string state) =>
            {
                var key = id * 3 + version - 1; if (fail[key] && Environment.TickCount64 - since.GetOrAdd(key, _ => Environment.TickCount64) < 40) { return Results.StatusCode(503); }      // we're being restarted
                if (db.Do("INSERT INTO inbox VALUES($m, $o, $v, $s) ON CONFLICT DO NOTHING", ("$m", $"msg_{id}_{version}"), ("$o", id), ("$v", version), ("$s", state)) == 0) { Interlocked.Increment(ref twice); return Results.Ok("had it"); }
                if (how == "look at the number, then write")
                {
                    var have = db.One<int>("SELECT version FROM orders WHERE id = $o", ("$o", id)); if (have > version) { Interlocked.Increment(ref late); return Results.Ok("old news"); }
                    await Task.Delay(1);                                         // the way to a real database server and back
                }
                var newer = how == "one statement" ? " AND version < $v" : "";
                if (db.Do($"UPDATE orders SET state = $s, version = $v WHERE id = $o{newer}", ("$s", state), ("$v", version), ("$o", id)) == 0) { Interlocked.Increment(ref late); return Results.Ok("old news"); }
                return Results.Ok();
            }));
            await using var _ = app; using var http = new HttpClient(); var again = new ConcurrentBag<Task>();
            async Task Send(int id, int v) { using var r = await http.PostAsync(new Uri(url, $"{id}/{v}/{path[v - 1]}"), null); if (!r.IsSuccessStatusCode) { again.Add(Task.Run(async () => { await Task.Delay(60); await Send(id, v); })); } }
            await Parallel.ForAsync(0, 1000, new ParallelOptions { MaxDegreeOfParallelism = 20 }, async (id, _) =>
            {
                await Task.WhenAll(Send(id, 1), Send(id, 1)); await Task.Delay(25);
                await Task.WhenAll(Send(id, 2), Send(id, 2), id % 10 == 0 ? Send(id, 3) : Task.CompletedTask);      // one of ten cancels in the same moment
                await Task.Delay(25); await Task.WhenAll(Send(id, 3), Send(id, 3));
            });
            while (again.Any(t => !t.IsCompleted)) { await Task.WhenAll(again.ToArray()); }
            using var c = db.Open(); using var k = c.CreateCommand(); k.CommandText = Compare; using var rows = k.ExecuteReader(); var wrong = new List<string>(); while (rows.Read()) { wrong.Add($"order {rows[0]}: {rows[1]}, but the last message says {rows[2]}"); }
            Console.WriteLine($"{how,-31} {wrong.Count,3} of 1,000 cancelled orders would be packed; recognised as a second one: {twice:N0}, as old: {late}{(wrong.Count > 0 ? $"\n      {string.Join("\n      ", wrong.Take(2))}" : "")}");
        }
    }
}
