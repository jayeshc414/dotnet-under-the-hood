/// <summary>1,000 messages, and each one comes twice at the same moment: two connections of the sender, or a retry that overtakes.</summary>
static class Twice
{
    public static async Task Run()
    {
        foreach (var how in new[] { "ask, work, write down", "write down first" })
        {
            using var db = new Db("CREATE TABLE seen(id TEXT PRIMARY KEY); CREATE TABLE label(id TEXT)"); var twice = 0; var errors = 0;
            var (app, url) = await Host.Start(a => a.MapPost("/", async (HttpRequest r) =>
            {
                var id = r.Headers["webhook-id"].ToString();
                if (how == "write down first")
                {
                    // The primary key decides who was first. The label is in the same transaction: both, or none.
                    using var c = db.Open(); using var t = c.BeginTransaction(deferred: false);
                    if (Db.Do(c, "INSERT INTO seen VALUES($i) ON CONFLICT DO NOTHING", ("$i", id)) == 0) { Interlocked.Increment(ref twice); return Results.Ok("had it"); }
                    Db.Do(c, "INSERT INTO label VALUES($i)", ("$i", id)); t.Commit(); return Results.Ok();
                }
                if (db.One<int>("SELECT count(*) FROM seen WHERE id = $i", ("$i", id)) > 0) { Interlocked.Increment(ref twice); return Results.Ok("had it"); }
                await Task.Delay(5);                                         // looks up the address, for example
                db.Do("INSERT INTO label VALUES($i)", ("$i", id));
                try { db.Do("INSERT INTO seen VALUES($i)", ("$i", id)); } catch (Microsoft.Data.Sqlite.SqliteException) { Interlocked.Increment(ref errors); return Results.StatusCode(500); }
                return Results.Ok();
            }));
            await using var _ = app; using var http = new HttpClient();
            async Task Send(int i) { using var m = new HttpRequestMessage(HttpMethod.Post, url); m.Headers.Add("webhook-id", $"msg_{i}"); using var r = await http.SendAsync(m); }
            await Parallel.ForAsync(0, 1000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, _) => await Task.WhenAll(Send(i), Send(i)));
            Console.WriteLine($"{how,-24} 1,000 messages, each twice: {db.One<int>("SELECT count(*) FROM label"),5:N0} labels   (recognised as a second one: {twice}, errors when writing down: {errors})");
        }
    }
}
