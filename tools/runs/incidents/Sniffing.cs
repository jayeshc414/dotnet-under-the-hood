using System.Data;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

// One order-totals query, one cached plan. One call in ten is for a reseller with 200,000 orders; everyone else has 10.
static class Sniffing
{
    const string Query = "SELECT COUNT(*), SUM(Total) FROM dbo.Orders WHERE CustomerId = @c";
    const int Reseller = 1;

    public static async Task Run()
    {
        var cs = await Db.Create("IncidentSniffing", "Max Pool Size=200");
        await using var con = new SqlConnection(cs); await con.OpenAsync();
        await Db.Exec(con, """
            ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = 150;
            CREATE TABLE dbo.Orders (Id int IDENTITY PRIMARY KEY, CustomerId int NOT NULL, Total decimal(9,2) NOT NULL, Address char(180) NOT NULL DEFAULT 'x');
            INSERT dbo.Orders (CustomerId, Total) SELECT CASE WHEN n % 5 < 2 THEN 1 ELSE 2 + n % 50000 END, n % 90 + 10
              FROM (SELECT TOP (500000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_columns a CROSS JOIN sys.all_columns b) t;
            CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId);
            UPDATE STATISTICS dbo.Orders WITH FULLSCAN;
            ALTER DATABASE CURRENT SET QUERY_STORE = ON (OPERATION_MODE = READ_WRITE, QUERY_CAPTURE_MODE = ALL);
            """);
        var small = await Db.One<int>(con, "SELECT TOP 1 CustomerId FROM dbo.Orders WHERE CustomerId > 1 GROUP BY CustomerId HAVING COUNT(*) = 10 ORDER BY CustomerId");
        Console.WriteLine($"reseller {Reseller}: {await Db.One<int>(con, "SELECT COUNT(*) FROM dbo.Orders WHERE CustomerId = 1"):N0} orders, customer {small}: 10 orders");

        async Task<double> Call(int customer, string sql = Query, string session = "")
        {
            var sw = Stopwatch.StartNew();
            await using var c = new SqlConnection(cs); await c.OpenAsync();
            if (session != "") { await Db.Exec(c, session); }
            await using var cmd = new SqlCommand(sql, c) { CommandTimeout = 60 }; cmd.Parameters.Add("@c", SqlDbType.Int).Value = customer;
            await using (var r = await cmd.ExecuteReaderAsync()) { await r.ReadAsync(); }
            if (session != "") { SqlConnection.ClearPool(c); }
            return sw.Elapsed.TotalMilliseconds;
        }

        // --- the timeline: 40 seconds at 20 calls a second; at 15 s the plan leaves the cache and a small customer compiles the next one
        await Db.Exec(con, "ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE"); await Call(Reseller);
        var results = new List<(int Second, bool Big, double Ms)>(); var clock = Stopwatch.StartNew();
        var rng = new Random(5); var customers = Enumerable.Range(0, 40 * 20).Select(i => i % 10 == 5 ? Reseller : 2 + rng.Next(10000) * 5 + rng.Next(2, 5)).ToArray();   // every one of these has 10 orders
        var evict = Task.Run(async () =>
        {
            await Task.Delay(15_000);
            await using var c = new SqlConnection(cs); await c.OpenAsync(); await Db.Exec(c, "UPDATE STATISTICS dbo.Orders WITH FULLSCAN; ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE");
            await Call(small);
        });
        await Task.WhenAll(customers.Select(async (customer, i) =>
        {
            var due = i * 50.0; await Task.Delay(TimeSpan.FromMilliseconds(due));
            var sw = clock.Elapsed.TotalMilliseconds; await Call(customer);
            lock (results) { results.Add(((int)(due / 1000), customer == Reseller, clock.Elapsed.TotalMilliseconds - sw)); }
        }));
        await evict;
        Console.WriteLine("second p50 p99");
        foreach (var g in results.GroupBy(r => r.Second).OrderBy(g => g.Key))
        {
            var ms = g.Select(r => r.Ms).ToList(); Console.WriteLine($"{g.Key,2} {Web.Percentile(ms, 50):F1} {Web.Percentile(ms, 99):F0}");
        }

        // --- the same query for the reseller from a query window: SSMS sets ARITHABORT ON, so it compiles its own plan
        var ssms = await Call(Reseller, session: "SET ARITHABORT ON"); ssms = await Call(Reseller, session: "SET ARITHABORT ON");
        Console.WriteLine($"reseller from the app: {await Call(Reseller):F0} ms; the same query and value from a query window: {ssms:F0} ms");
        Console.WriteLine("cached plans for this query (sys.dm_exec_query_stats): executions, max logical reads, max ms, ARITHABORT, compiled for, estimated rows, operators");
        await using (var c = new SqlCommand("""
            SELECT s.execution_count, s.max_logical_reads, s.max_elapsed_time / 1000, CAST(a.value AS int) & 4096, CAST(p.query_plan AS nvarchar(max))
            FROM sys.dm_exec_query_stats s CROSS APPLY sys.dm_exec_sql_text(s.sql_handle) t CROSS APPLY sys.dm_exec_query_plan(s.plan_handle) p
            CROSS APPLY sys.dm_exec_plan_attributes(s.plan_handle) a
            WHERE a.attribute = 'set_options' AND t.text LIKE '%SUM(Total)%WHERE CustomerId = @c' AND t.text NOT LIKE '%dm_exec%' ORDER BY s.execution_count DESC
            """, con))
        await using (var r = await c.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var xml = r.GetString(4);
                var ops = string.Join(" + ", Regex.Matches(xml, "PhysicalOp=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Where(o => o is "Index Seek" or "Clustered Index Seek" or "Clustered Index Scan"));
                Console.WriteLine($"  {r.GetInt64(0)}, {r.GetInt64(1):N0}, {r.GetInt64(2):N0}, {(r.GetInt32(3) == 0 ? "OFF" : "ON")}, customer {Regex.Match(xml, "ParameterCompiledValue=\"\\((\\d+)\\)").Groups[1].Value}, "
                    + $"{Regex.Match(xml, "PhysicalOp=\"(?:Index Seek|Clustered Index Scan)\"[^>]*EstimateRows=\"([\\d.e+]+)\"|EstimateRows=\"([\\d.e+]+)\"[^>]*PhysicalOp=\"(?:Index Seek|Clustered Index Scan)\"").Groups.Values.Skip(1).First(g => g.Success).Value} rows, {ops}");
            }
        }

        // --- the fixes: reads and time for each customer when the small one compiles first
        async Task Try(string name, string sql, string? setup = null)
        {
            if (setup is not null) { await Db.Exec(con, setup); }
            await Db.Exec(con, "ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE");
            async Task<(long Reads, double Ms, double Cpu)> Measure(int customer)
            {
                await using var c = new SqlConnection(cs) { StatisticsEnabled = true }; long reads = 0; double cpu = 0;
                c.InfoMessage += (_, e) =>
                {
                    foreach (Match m in Regex.Matches(e.Message, "logical reads (\\d+)")) { reads += long.Parse(m.Groups[1].Value); }
                    foreach (Match m in Regex.Matches(e.Message, "CPU time = (\\d+) ms")) { cpu += double.Parse(m.Groups[1].Value); }
                };
                await c.OpenAsync();
                await using var cmd = new SqlCommand(sql, c) { CommandTimeout = 60 }; cmd.Parameters.Add("@c", SqlDbType.Int).Value = customer;
                await cmd.ExecuteScalarAsync(); await Db.Exec(c, "SET STATISTICS IO, TIME ON");
                var times = new List<double>(); var sw = Stopwatch.StartNew();
                for (var i = 0; i < 9; i++) { reads = 0; if (i == 0) { cpu = 0; } sw.Restart(); await using (var r = await cmd.ExecuteReaderAsync()) { while (await r.ReadAsync()) { } await r.NextResultAsync(); } times.Add(sw.Elapsed.TotalMilliseconds); }
                var ms = times.Order().ElementAt(4); await Db.Exec(c, "SET STATISTICS IO, TIME OFF"); return (reads, ms, cpu / 9);
            }
            var s = await Measure(small); var b = await Measure(Reseller);
            Console.WriteLine($"{name}: small customer {s.Reads:N0} reads {s.Ms:F1} ms; reseller {b.Reads:N0} reads {b.Ms:F0} ms, {b.Cpu:F0} ms of CPU");
        }
        await Try("as it is", Query);
        // the quick way out: Query Store still has the plan from before the incident, so force that one
        await Db.Exec(con, "EXEC sp_query_store_flush_db"); (long Query, long Plan) good;
        await using (var c = new SqlCommand("""
            SELECT TOP 1 p.query_id, p.plan_id FROM sys.query_store_plan p JOIN sys.query_store_query q ON q.query_id = p.query_id JOIN sys.query_store_query_text t ON t.query_text_id = q.query_text_id
            JOIN sys.query_context_settings s ON s.context_settings_id = q.context_settings_id
            WHERE t.query_sql_text LIKE '%SUM(Total)%WHERE CustomerId = @c' AND p.query_plan LIKE '%Clustered Index Scan%' AND CAST(s.set_options AS int) & 4096 = 0
            """, con))
        await using (var r = await c.ExecuteReaderAsync()) { await r.ReadAsync(); good = (r.GetInt64(0), r.GetInt64(1)); }
        await Try("yesterday's plan forced with Query Store", Query, $"EXEC sp_query_store_force_plan {good.Query}, {good.Plan}");
        await Db.Exec(con, $"EXEC sp_query_store_unforce_plan {good.Query}, {good.Plan}");
        await Try("OPTIMIZE FOR UNKNOWN", Query + " OPTION (OPTIMIZE FOR UNKNOWN)");
        await Try("OPTION (RECOMPILE)", Query + " OPTION (RECOMPILE)");
        await Try("SQL Server 2022 compatibility level (160)", Query, "ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = 160");
        var why = "not recorded";
        await Db.Exec(con, """
            IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = 'uth_psp') DROP EVENT SESSION uth_psp ON SERVER;
            CREATE EVENT SESSION uth_psp ON SERVER ADD EVENT sqlserver.parameter_sensitive_plan_optimization_skipped_reason ADD TARGET package0.ring_buffer WITH (MAX_DISPATCH_LATENCY = 1 SECONDS);
            ALTER EVENT SESSION uth_psp ON SERVER STATE = START; ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;
            """);
        await Call(small); await Task.Delay(2500);
        await using (var c = new SqlCommand("SELECT CAST(t.target_data AS nvarchar(max)) FROM sys.dm_xe_sessions s JOIN sys.dm_xe_session_targets t ON t.event_session_address = s.address WHERE s.name = 'uth_psp'", con))
        {
            var xml = (string)(await c.ExecuteScalarAsync())!; var reasons = Regex.Matches(xml, "<data name=\"reason\">.*?<text>([^<]+)</text>", RegexOptions.Singleline).Select(m => m.Groups[1].Value).GroupBy(r => r);
            if (reasons.Any()) { why = string.Join(", ", reasons.Select(g => $"{g.Key} x{g.Count()}")); }
        }
        await Db.Exec(con, "DROP EVENT SESSION uth_psp ON SERVER"); Console.WriteLine($"  why level 160 kept one plan: {why}");
        await Try("covering index", Query, "ALTER DATABASE CURRENT SET COMPATIBILITY_LEVEL = 150; CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId) INCLUDE (Total) WITH (DROP_EXISTING = ON)");
    }
}
