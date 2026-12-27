using System.Diagnostics;
using Microsoft.Data.SqlClient;

/// <summary>The loader is a process of its own, and it's killed (kill -9) while it works. What's in the table afterwards, and what happens at the next start?</summary>
static class Crash
{
    const string Lines = "SELECT ONO, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT FROM ORDP ORDER BY ONO, POS";
    static Process Start(string job) => Process.Start(new ProcessStartInfo("dotnet", [typeof(Crash).Assembly.Location, job]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
    static Task<long> CountAsync(string table = "OrderLines") => Db.OneAsync<long>(Db.New, $"SELECT count_big(*) FROM {table} WITH (NOLOCK)");
    static async Task KillAtAsync(string job, long rows) { using var p = Start(job); while (!p.HasExited && await CountAsync() < rows) { await Task.Delay(20); } p.Kill(); await p.WaitForExitAsync(); }

    // One big copy: a single statement, a single transaction. Or the same with BatchSize, where each portion is final at once.
    public static async Task CopyAsync(int size, string table = "OrderLines")
    {
        await using var from = new SqlConnection(Db.Old); await from.OpenAsync(); await using var cmd = new SqlCommand(Lines, from) { CommandTimeout = 900 }; await using var r = await cmd.ExecuteReaderAsync();
        using var bulk = new SqlBulkCopy(Db.New, SqlBulkCopyOptions.Default) { DestinationTableName = table, BatchSize = size, BulkCopyTimeout = 900, EnableStreaming = true }; await bulk.WriteToServerAsync(r);
    }

    /// <summary>The way that survives: portions of whole orders, and the bookmark is written in the same transaction as the rows.</summary>
    public static async Task BookmarkAsync(int size = 25_000, string how = "together")
    {
        await using var to = new SqlConnection(Db.New); await to.OpenAsync(); var last = await Db.OneAsync<int?>(Db.New, "SELECT LastId FROM Bookmark WHERE Step = 'orders'") ?? 0;
        while (true)
        {
            var until = await Db.OneAsync<int?>(Db.Old, $"SELECT max(ONO) FROM (SELECT TOP {size} ONO FROM ORDH WHERE ONO > {last} ORDER BY ONO) t"); if (until is null) { break; }
            if (how == "before") { await Mark(null); if (Environment.GetEnvironmentVariable("STOP_AT") == until.ToString()) { Environment.FailFast(null); } }
            await using (var t = (SqlTransaction)await to.BeginTransactionAsync())
            {
                await Part("Orders", $"SELECT ONO, CNO, CAST(ODATE AS datetime2(0)), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END FROM ORDH WHERE ONO > {last} AND ONO <= {until} ORDER BY ONO", t);
                await Part("OrderLines", $"SELECT ONO, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT FROM ORDP WHERE ONO > {last} AND ONO <= {until} ORDER BY ONO, POS", t);
                if (how == "together") { await Mark(t); }
                await t.CommitAsync();
            }
            if (how == "after") { if (Environment.GetEnvironmentVariable("STOP_AT") == until.ToString()) { Environment.FailFast(null); } await Mark(null); }
            last = until.Value;
            async Task Mark(SqlTransaction? t) => await Db.RunAsync(to, t, "UPDATE Bookmark SET LastId = @last, Rows = Rows + 1 WHERE Step = 'orders'; IF @@ROWCOUNT = 0 INSERT Bookmark VALUES('orders', @last, 1)", ("@last", until.Value));
        }
        async Task Part(string table, string sql, SqlTransaction t)
        {
            await using var from = new SqlConnection(Db.Old); await from.OpenAsync(); await using var cmd = new SqlCommand(sql, from) { CommandTimeout = 900 }; await using var r = await cmd.ExecuteReaderAsync();
            using var bulk = new SqlBulkCopy(to, SqlBulkCopyOptions.Default, t) { DestinationTableName = table, BulkCopyTimeout = 900, EnableStreaming = true }; await bulk.WriteToServerAsync(r);
        }
    }

    public static async Task Run()
    {
        const long all = 4_603_648;
        await Load.NewAsync(); var w = Stopwatch.StartNew(); await KillAtAsync("copy-one", 3_000_000); var at = w.Elapsed.TotalSeconds; w.Restart(); long left; while ((left = await CountAsync()) > 0 && w.Elapsed.TotalSeconds < 120) { await Task.Delay(50); }
        Console.WriteLine($"everything in one go, killed at 3,000,000 lines after {at:0} s: after {w.Elapsed.TotalSeconds:0} s, {left:N0} lines are there");

        await Load.NewAsync(); await KillAtAsync("copy-portions", 3_000_000); await Task.Delay(3000); left = await CountAsync(); Console.WriteLine($"portions of 50,000 without a memory, killed at the same place: {left:N0} lines are there");
        using (var p = Start("copy-portions")) { var err = await p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); Console.WriteLine($"  started again: {err.Split('\n').FirstOrDefault(l => l.Contains("Violation"))?.Split("Exception")[^1].Trim(' ', '(', ')', ':', '0', 'x', '8', '1', '3', '9') ?? "no error"}"); }
        await Load.NewAsync(", PRIMARY KEY(OrderId, Position)"); await KillAtAsync("copy-portions", 3_000_000); await Task.Delay(3000); await CopyAsync(50_000); left = await CountAsync(); Console.WriteLine($"  the same into a table without a key, started again: no error, and {left:N0} lines instead of {all:N0}: {left - all:N0} twice");

        foreach (var how in new[] { "after", "before" })
        {
            await Load.NewAsync(how == "after" ? ", PRIMARY KEY(OrderId, Position)" : null); if (how == "after") { var pk = await Db.OneAsync<string>(Db.New, "SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('Orders')"); await Db.RunAsync(Db.New, $"ALTER TABLE Orders DROP CONSTRAINT [{pk}]"); }
            var info = new ProcessStartInfo("dotnet", [typeof(Crash).Assembly.Location, "mark-" + how]) { RedirectStandardError = true }; info.Environment["STOP_AT"] = "1349999"; using (var p = Process.Start(info)!) { _ = p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); }
            await BookmarkAsync(how: how); left = await Db.OneAsync<long>(Db.New, "SELECT count_big(*) FROM Orders"); Console.WriteLine($"bookmark in a transaction of its own, {(how == "after" ? "after the rows" : "before the rows")}, killed in between: {left:N0} orders instead of {OldSystem.Orders:N0}, {(left > OldSystem.Orders ? $"{left - OldSystem.Orders:N0} twice" : $"{OldSystem.Orders - left:N0} missing")}, no error");
        }
    }

    /// <summary>Killed twelve times, at random moments, and started again each time.</summary>
    public static async Task Twelve()
    {
        await Load.NewAsync(); var w = Stopwatch.StartNew(); await BookmarkAsync(); var calm = w.Elapsed.TotalSeconds; Console.WriteLine($"undisturbed: {calm:0} s"); await Verify();
        await Load.NewAsync(); var r = new Random(12); w.Restart(); var kills = new List<string>();
        for (var k = 0; k < 12; k++) { using var p = Start("mark-together"); if (p.WaitForExit(1200 + r.Next(3800))) { break; } p.Kill(); await p.WaitForExitAsync(); kills.Add($"{(await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders WITH (NOLOCK)")) / 1000:N0}k"); }
        using (var p = Start("mark-together")) { await p.WaitForExitAsync(); }
        Console.WriteLine($"killed {kills.Count} times, at {string.Join(", ", kills)} orders: {w.Elapsed.TotalSeconds:0} s"); await Verify();
        async Task Verify() => Console.WriteLine($"  orders {await CountAsync("Orders"):N0}, lines {await CountAsync():N0}, portions {await Db.OneAsync<int>(Db.New, "SELECT Rows FROM Bookmark"):N0}, sum of the totals {await Db.OneAsync<decimal>(Db.New, "SELECT sum(Total) FROM Orders"):N2} (old: {await Db.OneAsync<decimal>(Db.Old, "SELECT sum(TOTAL) FROM ORDH"):N2})");
    }

    /// <summary>How big should a portion be? Total time, what a crash costs, and how long somebody waits who looks at an order meanwhile.</summary>
    public static async Task Sizes()
    {
        foreach (var size in new[] { 100, 1_000, 5_000, 25_000, 100_000, 1_300_000 })
        {
            await Load.NewAsync(); await Db.RunAsync(Db.New, "INSERT Orders VALUES(1, 1, '20260508', 2, 10, 'EUR'); UPDATE STATISTICS Orders"); using var stop = new CancellationTokenSource(); double longest = 0; var asked = 0;
            var reader = Task.Run(async () => { await using var c = new SqlConnection(Db.New); await c.OpenAsync(); var r = new Random(1); while (!stop.IsCancellationRequested) { var w = Stopwatch.StartNew(); await using var cmd = new SqlCommand("SELECT max(Total) FROM Orders WHERE Id = @id", c) { CommandTimeout = 300 }; cmd.Parameters.AddWithValue("@id", 1); await cmd.ExecuteScalarAsync(); longest = Math.Max(longest, w.Elapsed.TotalMilliseconds); asked++; await Task.Delay(20); } });
            var limit = size == 100 ? 1_300 : 0; var all = Stopwatch.StartNew(); if (limit > 0) { await Db.RunAsync(Db.New, "INSERT Bookmark VALUES('orders', 1869999, 0)"); }     // the smallest one only with the last 130,000 orders
            await BookmarkAsync(size); var s = all.Elapsed.TotalSeconds; stop.Cancel(); await reader; Console.WriteLine($"portions of {size,9:N0} orders: {(limit > 0 ? $"{s * 10,5:0} s (measured with a tenth)" : $"{s,5:0} s")}, after a crash at most {size:N0} orders again, somebody looking at an order waits up to {longest,6:N0} ms ({asked} times asked)");
        }
    }
}
