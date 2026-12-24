using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

// A shop API. Checkout holds a database transaction open while it calls the payment provider. At 10 s the provider stops answering; at 32 s it recovers.
static class PoolExhaustion
{
    public static async Task Run()
    {
        var cs = await Db.Create("IncidentPool");
        await using (var con = new SqlConnection(cs)) { await con.OpenAsync(); await Db.Exec(con, "CREATE TABLE dbo.Products (Id int PRIMARY KEY, Name varchar(40)); INSERT dbo.Products SELECT TOP (500) ROW_NUMBER() OVER (ORDER BY (SELECT 1)), 'product' FROM sys.all_columns; CREATE TABLE dbo.Orders (Id int IDENTITY PRIMARY KEY, State varchar(10))"); }
        foreach (var text in await Task.WhenAll(One(cs, fixedVersion: false, 5440), One(cs, fixedVersion: true, 5442))) { Console.Write(text); }
    }

    static async Task<string> One(string cs, bool fixedVersion, int port)
    {
        cs += $";Application Name=shop-{port}";                                                    // its own pool, with the defaults: 100 connections, 15 s to get one
        var clock = new Stopwatch(); var inUse = 0;
        await using var payments = await Web.Start(port, app => app.MapPost("/pay", async (CancellationToken gone) =>
        {
            var hung = clock.Elapsed.TotalSeconds is > 10 and < 32;
            try { await Task.Delay(hung ? (int)(32_000 - clock.Elapsed.TotalMilliseconds) + 80 : 80, gone); } catch (OperationCanceledException) { }
        }));
        using var provider = Web.Client(port);
        var guarded = new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions { FailureRatio = 0.5, MinimumThroughput = 10, SamplingDuration = TimeSpan.FromSeconds(5), BreakDuration = TimeSpan.FromSeconds(5) })
            .AddTimeout(TimeSpan.FromSeconds(2)).Build();

        async Task<SqlConnection> Open() { var c = new SqlConnection(cs); await c.OpenAsync(); Interlocked.Increment(ref inUse); return c; }
        async Task Use(Func<SqlConnection, Task> work) { var c = await Open(); try { await work(c); } finally { Interlocked.Decrement(ref inUse); await c.DisposeAsync(); } }

        await using var api = await Web.Start(port + 1, app =>
        {
            app.MapGet("/products", async () => { await Use(c => Db.One<int>(c, "SELECT COUNT(*) FROM dbo.Products WHERE Id < 50")); return "ok"; });
            app.MapPost("/checkout", async () =>
            {
                if (!fixedVersion)
                {
                    await Use(async c =>
                    {
                        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
                        await using (var cmd = new SqlCommand("INSERT dbo.Orders (State) VALUES ('new')", c, tx)) { await cmd.ExecuteNonQueryAsync(); }
                        await provider.PostAsync("/pay", null);                                      // no timeout, and the connection is held the whole time
                        await tx.CommitAsync();
                    });
                    return Results.Ok();
                }
                var id = 0; await Use(async c => id = await Db.One<int>(c, "INSERT dbo.Orders (State) OUTPUT inserted.Id VALUES ('pending')"));
                try { await guarded.ExecuteAsync(async ct => await provider.PostAsync("/pay", null, ct)); }
                catch (Exception e) when (e is TimeoutRejectedException or BrokenCircuitException) { return Results.StatusCode(503); }   // the order stays pending; a job settles it later
                await Use(c => Db.Exec(c, $"UPDATE dbo.Orders SET State = 'paid' WHERE Id = {id}"));
                return Results.Ok();
            });
        });
        using var http = Web.Client(port + 1); await http.GetStringAsync("/products"); await http.PostAsync("/checkout", null);

        const int Seconds = 45; var results = new List<(int Second, bool Products, double Ms, int Status)>(); var used = new int[Seconds]; clock.Start();
        async Task Send(double due, bool products)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, due - clock.Elapsed.TotalMilliseconds))); var sw = Stopwatch.StartNew();
            var r = products ? await http.GetAsync("/products") : await http.PostAsync("/checkout", null);
            lock (results) { results.Add(((int)(due / 1000), products, sw.Elapsed.TotalMilliseconds, (int)r.StatusCode)); }
        }
        var sample = Task.Run(async () => { for (var s = 0; s < Seconds; s++) { await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, s * 1000 + 900 - clock.Elapsed.TotalMilliseconds))); used[s] = Volatile.Read(ref inUse); } });
        await Task.WhenAll(Enumerable.Range(0, Seconds * 50).Select(i => Send(i * 20, true)).Concat(Enumerable.Range(0, Seconds * 15).Select(i => Send(i * 1000.0 / 15, false))).Append(sample));

        var error = ""; if (!fixedVersion) { try { await using var c = new SqlConnection(cs + ";Max Pool Size=1;Connect Timeout=1"); await using var c2 = new SqlConnection(cs + ";Max Pool Size=1;Connect Timeout=1"); await c.OpenAsync(); await c2.OpenAsync(); } catch (InvalidOperationException e) { error = e.Message; } }
        var text = (fixedVersion ? "after: 2 s timeout, circuit breaker, no connection held during the call" : "before: the connection is held while calling the provider, no timeout") + "\n"
            + $"products failed {results.Count(r => r.Products && r.Status != 200)} of {results.Count(r => r.Products)}, slowest {results.Where(r => r.Products).Max(r => r.Ms):N0} ms; checkouts failed {results.Count(r => !r.Products && r.Status != 200)} of {results.Count(r => !r.Products)}, slowest {results.Where(r => !r.Products).Max(r => r.Ms):N0} ms\n"
            + (error == "" ? "" : $"the error: {error}\n") + "second connections-in-use products-p99-ms products-failed checkout-p99-ms checkout-failed\n"
            + string.Concat(results.GroupBy(r => r.Second).OrderBy(g => g.Key).Select(g =>
                $"{g.Key,2} {used[g.Key]} {Web.Percentile([.. g.Where(r => r.Products).Select(r => r.Ms)], 99):F0} {g.Count(r => r.Products && r.Status != 200)} {Web.Percentile([.. g.Where(r => !r.Products).Select(r => r.Ms)], 99):F0} {g.Count(r => !r.Products && r.Status != 200)}\n"));
        return text;
    }
}
