using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.Data.SqlClient;

/// <summary>One customer runs the reports for the whole year, the others only want a page. And: how many connections, how big a backup, and what does it take to give one customer yesterday's data back? Run "tenants" and "fleet" first.</summary>
static class Neighbours
{
    static readonly string Server = Environment.GetEnvironmentVariable("SQL") ?? ""; static string To(string db, string app, int max = 16) => $"{Server};TrustServerCertificate=True;Database={db};Application Name={app};Max Pool Size={max};Connect Timeout=60";
    static async Task Do(string db, string sql) { await using var c = new SqlConnection(To(db, "do")); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = 600 }; await q.ExecuteNonQueryAsync(); }
    static async Task<string> One(string db, string sql) { await using var c = new SqlConnection(To(db, "one")); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = 600 }; return $"{await q.ExecuteScalarAsync()}"; }

    public static async Task Run()
    {
        ThreadPool.SetMinThreads(100, 100); await Do("portal_all", "IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = 'EachTheirOwn') ALTER SECURITY POLICY dbo.EachTheirOwn WITH (STATE = OFF)");
        await Round("warm-up", 20, null); await Round("nobody runs a report", 0, null); await Round("customer 1 runs 200 reports", 200, null); await Round("the same, at most 2 at a time for each customer", 200, 2);
        await Round("a database each, one server: nobody runs a report", 0, null, own: true); await Round("a database each, one server: 40 big reports", 40, null, own: true); await Round("the same, at most 2 at a time for each customer", 40, 2, own: true);

        Console.WriteLine(); foreach (var n in Enumerable.Range(1, 40)) { await using var c = new SqlConnection(To($"portal_c{n:00}", "forty")); await c.OpenAsync(); await using var q = new SqlCommand("SELECT 1", c); await q.ExecuteScalarAsync(); await using var d = new SqlConnection(To("portal_all", "one table")); await d.OpenAsync(); await using var r = new SqlCommand("SELECT 1", d); await r.ExecuteScalarAsync(); }
        Console.WriteLine($"40 customers, one call each, one after the other: {await One("master", "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = 'forty'")} connections with a database each, {await One("master", "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = 'one table'")} with one table");

        await Do("master", "BACKUP DATABASE portal_c07 TO DISK = '/tmp/c07.bak' WITH INIT; BACKUP DATABASE portal_all TO DISK = '/tmp/all.bak' WITH INIT;"); await Do("portal_c07", "DELETE Orders WHERE Id % 2 = 0"); await Do("portal_all", "DELETE Orders WHERE TenantId = 7 AND Id % 2 = 0");
        var w = Stopwatch.StartNew(); await Do("master", "ALTER DATABASE portal_c07 SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE portal_c07 FROM DISK = '/tmp/c07.bak' WITH REPLACE; ALTER DATABASE portal_c07 SET MULTI_USER;"); Console.WriteLine($"customer 7 gets yesterday back, a database of their own: {w.Elapsed.TotalSeconds:0.0} s, {await One("portal_c07", "SELECT COUNT(*) FROM Orders")} orders");
        w.Restart(); await Do("master", "IF DB_ID('portal_back') IS NOT NULL DROP DATABASE portal_back; DECLARE @d nvarchar(260) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(200)); DECLARE @s nvarchar(1000) = CONCAT('RESTORE DATABASE portal_back FROM DISK = ''/tmp/all.bak'' WITH MOVE ''portal_all'' TO ''', @d, 'back.mdf'', MOVE ''portal_all_log'' TO ''', @d, 'back.ldf'''); EXEC (@s);");
        await Do("portal_all", "SET XACT_ABORT ON; BEGIN TRAN; DELETE Orders WHERE TenantId = 7; SET IDENTITY_INSERT Orders ON; INSERT Orders (Id, TenantId, Buyer, Total, PlacedAt, Deleted) SELECT Id, TenantId, Buyer, Total, PlacedAt, Deleted FROM portal_back.dbo.Orders WHERE TenantId = 7; COMMIT;"); Console.WriteLine($"the same with one table for all: {w.Elapsed.TotalSeconds:0.0} s, {await One("portal_all", "SELECT COUNT(*) FROM Orders WHERE TenantId = 7")} orders, through a copy of everybody's data"); await Do("master", "DROP DATABASE portal_back");
        Console.WriteLine(await One("master", "SELECT STRING_AGG(CONCAT(database_name, ' ', CAST(backup_size / 1048576 AS int), ' MB'), ', ') FROM (SELECT database_name, backup_size, ROW_NUMBER() OVER (PARTITION BY database_name ORDER BY backup_finish_date DESC) n FROM msdb.dbo.backupset WHERE database_name IN ('portal_c07', 'portal_all')) t WHERE n = 1"));
    }

    static async Task Round(string title, int reports, int? each, bool own = false)
    {
        await using var limit = each is { } n ? PartitionedRateLimiter.Create<int, int>(customer => RateLimitPartition.GetConcurrencyLimiter(customer, _ => new ConcurrencyLimiterOptions { PermitLimit = n, QueueLimit = 1000 })) : null;
        var waits = new ConcurrentBag<double>(); var at = Stopwatch.StartNew(); using var over = new CancellationTokenSource();
        async Task Ask(int customer, string sql) {  using var place = limit is null ? null : await limit.AcquireAsync(customer); await using var c = new SqlConnection(To(own ? $"portal_c{customer:00}" : "portal_all", "shop")); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = 300 }; await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { } }
        var big = Task.WhenAll(Enumerable.Range(0, reports).Select(_ => Task.Run(() => own ? Ask(23, "SELECT BuyerId, YEAR(PlacedAt), COUNT(*), SUM(Total) FROM Orders GROUP BY BuyerId, YEAR(PlacedAt) ORDER BY SUM(Total) DESC OPTION (MAXDOP 1)") : Ask(1, "SELECT Buyer, YEAR(PlacedAt), COUNT(*), SUM(Total) FROM Orders WHERE TenantId = 1 GROUP BY Buyer, YEAR(PlacedAt) ORDER BY SUM(Total) DESC OPTION (MAXDOP 1)"))));
        var small = Task.WhenAll(Enumerable.Range(1, 40).Where(x => x != (own ? 23 : 1)).Select(customer => Task.Run(async () => { await Task.Delay(customer * 7); while (!over.IsCancellationRequested) { var w = Stopwatch.StartNew(); await Ask(customer, own ? "SELECT TOP 20 Id, BuyerId, Total FROM Orders ORDER BY PlacedAt DESC" : $"SELECT TOP 20 Id, Buyer, Total FROM Orders WHERE TenantId = {customer} AND Deleted = 0 ORDER BY PlacedAt DESC"); waits.Add(w.Elapsed.TotalMilliseconds); await Task.Delay(250); } })));
        await big; var done = at.Elapsed; if (reports == 0) { await Task.Delay(5000); } over.Cancel(); await small; var s = waits.Order().ToArray(); if (title != "warm-up") { Console.WriteLine($"{title,-48} a page takes {s[s.Length / 2],7:0} ms, 95 of 100 at most {s[(int)(s.Length * .95)],7:0} ms, the slowest {s[^1],7:0} ms{(reports > 0 ? $"; the reports are done after {done.TotalSeconds:0.0} s" : "")}"); }
    }
}
