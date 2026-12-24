using System.Diagnostics;
using Microsoft.Data.SqlClient;

// A one-line migration on a busy table: what it waits for, who waits behind it, and which statements are safe.
static class Migration
{
    public static async Task Run()
    {
        var cs = await Db.Create("IncidentMigration", "Max Pool Size=100;Connect Timeout=5");
        await using var con = new SqlConnection(cs); await con.OpenAsync();
        await Db.Exec(con, """
            CREATE TABLE dbo.Orders (Id int IDENTITY PRIMARY KEY, CustomerId int NOT NULL, Status tinyint NOT NULL, Total decimal(9,2) NOT NULL, Address char(100) NOT NULL DEFAULT 'x');
            INSERT dbo.Orders (CustomerId, Status, Total) SELECT n % 50000, n % 5, n % 90 + 10 FROM (SELECT TOP (3000000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_columns a CROSS JOIN sys.all_columns b) t;
            """);
        Console.WriteLine($"dbo.Orders: 3,000,000 rows, {await Db.One<long>(con, "SELECT SUM(used_page_count) * 8 / 1024 FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('dbo.Orders')")} MB");

        foreach (var lockTimeout in new int?[] { null, 1000 })
        {
            Console.WriteLine(lockTimeout is null ? "--- the migration as written" : "--- with SET LOCK_TIMEOUT 1000 and retries");
            var results = new List<(int Second, double Ms, string Error)>(); var clock = Stopwatch.StartNew(); string log = "";
            var seconds = lockTimeout is null ? 25 : 20;
            // someone exports all orders to CSV: a plain SELECT, read slowly, from 3 s to 15 s
            var export = Task.Run(async () =>
            {
                await Task.Delay(3000); await using var c = new SqlConnection(cs + ";Pooling=false"); await c.OpenAsync();
                await using var cmd = new SqlCommand("SELECT Id, CustomerId, Total, Address FROM dbo.Orders", c) { CommandTimeout = 60 }; await using var r = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess);
                while (clock.ElapsedMilliseconds < 15_000 && await r.ReadAsync()) { if (r.GetInt32(0) % 1000 == 0) { await Task.Delay(5); } }
                cmd.Cancel(); log += $"  {clock.Elapsed.TotalSeconds,5:F1} s  export finished\n";
            });
            var column = lockTimeout is null ? "Channel" : "Channel2";
            var migration = Task.Run(async () =>
            {
                await Task.Delay(5000); await using var c = new SqlConnection(cs + ";Pooling=false"); await c.OpenAsync();
                if (lockTimeout is not null) { await Db.Exec(c, $"SET LOCK_TIMEOUT {lockTimeout}"); }
                for (var attempt = 1; ; attempt++)
                {
                    var sw = Stopwatch.StartNew();
                    try { await Db.Exec(c, $"ALTER TABLE dbo.Orders ADD {column} tinyint NULL"); log += $"  {clock.Elapsed.TotalSeconds,5:F1} s  migration attempt {attempt}: done after {sw.ElapsedMilliseconds:N0} ms\n"; break; }
                    catch (SqlException e) when (e.Number == 1222) { log += $"  {clock.Elapsed.TotalSeconds,5:F1} s  migration attempt {attempt}: error 1222, lock request time out period exceeded\n"; await Task.Delay(3000); }
                }
            });
            var chain = lockTimeout is null ? Task.Run(async () =>
            {
                await Task.Delay(9000); await using var c = new SqlConnection(cs + ";Pooling=false"); await c.OpenAsync();
                await using var cmd = new SqlCommand("""
                    SELECT r.session_id, r.blocking_session_id, r.wait_type, r.wait_time, LEFT(REPLACE(REPLACE(t.text, CHAR(13), ''), CHAR(10), ' '), 70) FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t
                    WHERE r.database_id = DB_ID() AND r.session_id <> @@SPID ORDER BY r.start_time
                    """, c);
                await using var r = await cmd.ExecuteReaderAsync(); var rows = new List<string>();
                while (await r.ReadAsync()) { rows.Add($"    session {r.GetInt16(0)}, blocked by {r.GetInt16(1)}, {(r.IsDBNull(2) ? "running" : r.GetString(2))} {r.GetInt32(3):N0} ms: {r.GetString(4)}"); }
                log += $"  {clock.Elapsed.TotalSeconds,5:F1} s  sys.dm_exec_requests: {rows.Count} requests\n" + string.Join("\n", rows.Take(4)) + "\n";
            }) : Task.CompletedTask;
            await Task.WhenAll(Enumerable.Range(0, seconds * 100).Select(async i =>
            {
                await Task.Delay(i * 10); var start = clock.Elapsed.TotalMilliseconds; var error = "";
                try
                {
                    await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand($"SELECT Total FROM dbo.Orders WHERE Id = {i * 997 % 3000000 + 1}", c) { CommandTimeout = 30 };
                    await cmd.ExecuteScalarAsync();
                }
                catch (Exception e) { error = e.Message.Split('.')[0]; }
                lock (results) { results.Add((i / 100, clock.Elapsed.TotalMilliseconds - start, error)); }
            }));
            await Task.WhenAll(export, migration, chain);
            Console.Write(log); Console.WriteLine("second slowest-ms failed");
            foreach (var g in results.GroupBy(r => r.Second).OrderBy(g => g.Key)) { Console.WriteLine($"{g.Key,2} {g.Max(r => r.Ms):F0} {g.Count(r => r.Error != "")}"); }
            foreach (var g in results.Where(r => r.Error != "").GroupBy(r => r.Error)) { Console.WriteLine($"{g.Count()} x {g.Key}"); }
        }

        Console.WriteLine("--- each statement on its own, with no long query running: how long it ran, and the longest any insert or read waited");
        foreach (var sql in new[]
        {
            "ALTER TABLE dbo.Orders ADD Notes nvarchar(200) NULL",
            "ALTER TABLE dbo.Orders ADD Priority int NOT NULL CONSTRAINT DF_Priority DEFAULT 0",
            "CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId)",
            "CREATE INDEX IX_Orders_CustomerId_Online ON dbo.Orders (CustomerId) WITH (ONLINE = ON)",
            "ALTER TABLE dbo.Orders ALTER COLUMN CustomerId bigint NOT NULL",
        })
        {
            if (sql.Contains("ALTER COLUMN")) { await Db.Exec(con, "DROP INDEX IX_Orders_CustomerId ON dbo.Orders; DROP INDEX IX_Orders_CustomerId_Online ON dbo.Orders"); }
            using var stop = new CancellationTokenSource(); double worstRead = 0, worstWrite = 0;
            async Task Probe(string s, Action<double> report)
            {
                await using var c = new SqlConnection(cs); await c.OpenAsync(); var rng = new Random(1);
                while (!stop.IsCancellationRequested)
                {
                    var sw = Stopwatch.StartNew(); await using var cmd = new SqlCommand(s, c) { CommandTimeout = 120 }; await cmd.ExecuteNonQueryAsync(); report(sw.Elapsed.TotalMilliseconds); await Task.Delay(5);
                }
            }
            var probes = Task.WhenAll(Probe("DECLARE @t decimal(9,2); SELECT @t = Total FROM dbo.Orders WHERE Id = 1234567", ms => worstRead = Math.Max(worstRead, ms)),
                Probe("INSERT dbo.Orders (CustomerId, Status, Total) VALUES (1, 1, 1)", ms => worstWrite = Math.Max(worstWrite, ms)));
            await Task.Delay(500); worstRead = worstWrite = 0;
            var run = Stopwatch.StartNew(); await Db.Exec(con, sql, 300); var took = run.ElapsedMilliseconds;
            await Task.Delay(200); stop.Cancel(); await probes;
            Console.WriteLine($"{sql}: {took:N0} ms, reads waited up to {worstRead:N0} ms, inserts up to {worstWrite:N0} ms");
        }
    }
}
