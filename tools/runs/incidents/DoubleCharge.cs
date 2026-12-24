using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.Sqlite;

// A checkout calls a payment API with a 1-second timeout and retries. Now and then the answer gets lost after the charge went through.
static class DoubleCharge
{
    public static async Task Run()
    {
        using var db = new SqliteConnection("Data Source=pay;Mode=Memory;Cache=Shared"); db.Open();
        void Sql(string s) { lock (db) { using var c = db.CreateCommand(); c.CommandText = s; c.ExecuteNonQuery(); } }
        long One(string s) { lock (db) { using var c = db.CreateCommand(); c.CommandText = s; return Convert.ToInt64(c.ExecuteScalar()); } }

        var clock = Stopwatch.StartNew(); var log = new ConcurrentQueue<(string Order, string Line)>(); var seen = new ConcurrentDictionary<string, int>();
        void Log(string order, string line) => log.Enqueue((order, $"{clock.ElapsedMilliseconds,5} ms  {line}"));

        await using var api = await Web.Start(5402, app => app.MapPost("/charges", async (HttpRequest r, string order, int amount) =>
        {
            await Task.Delay(40);
            var key = r.Headers["Idempotency-Key"].FirstOrDefault();
            bool charged;
            lock (db)
            {
                using var c = db.CreateCommand();
                c.CommandText = "INSERT OR IGNORE INTO Charges (OrderId, Amount, IdemKey) VALUES ($o, $a, $k)";   // unique index on IdemKey; NULLs never clash
                c.Parameters.AddWithValue("$o", order); c.Parameters.AddWithValue("$a", amount); c.Parameters.AddWithValue("$k", (object?)key ?? DBNull.Value);
                charged = c.ExecuteNonQuery() == 1;
            }
            Log(order, charged ? $"payment API: charged {amount}" : "payment API: same key, returned the first result");
            // one order in ten loses its first answer to a network blip, after the money has moved
            if (seen.AddOrUpdate(order, 1, (_, n) => n + 1) == 1 && int.Parse(order[2..]) % 10 == 0) { await Task.Delay(2000); }
            return Results.Ok();
        }));
        using var http = Web.Client(5402, timeoutMs: 1000);

        async Task<int> Checkout(string order, bool withKey)
        {
            var key = withKey ? $"pay-{order}" : null;               // one key per payment, the same for every attempt
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var m = new HttpRequestMessage(HttpMethod.Post, $"/charges?order={order}&amount=80");
                    if (key is not null) { m.Headers.Add("Idempotency-Key", key); }
                    Log(order, $"checkout: attempt {attempt}");
                    (await http.SendAsync(m)).EnsureSuccessStatusCode();
                    Log(order, "checkout: 200, order paid");
                    return attempt;
                }
                catch (TaskCanceledException) when (attempt < 3) { Log(order, "checkout: no answer after 1,000 ms, retrying"); }
            }
        }

        foreach (var withKey in new[] { false, true })
        {
            Sql("DROP TABLE IF EXISTS Charges; CREATE TABLE Charges (Id INTEGER PRIMARY KEY, OrderId TEXT, Amount INTEGER, IdemKey TEXT UNIQUE)");
            await Checkout("X-1", withKey); Sql("DELETE FROM Charges");   // warm up
            seen.Clear(); log.Clear(); clock.Restart();
            var attempts = await Task.WhenAll(Enumerable.Range(1, 300).Select(async i => { await Task.Delay(i * 5); return await Checkout($"A-{i}", withKey); }));
            Console.WriteLine($"{(withKey ? "with an idempotency key" : "without a key")}: 300 orders, {attempts.Count(a => a > 1)} retried, {One("SELECT COUNT(*) FROM Charges")} charges, "
                + $"{One("SELECT COUNT(*) FROM (SELECT OrderId FROM Charges GROUP BY OrderId HAVING COUNT(*) > 1)")} orders charged twice, {One("SELECT SUM(Amount) - 300 * 80 FROM Charges")} EUR too much");
            foreach (var l in log.Where(l => l.Order == "A-10")) { Console.WriteLine("  " + l.Line); }
        }
        await api.StopAsync();
    }
}
