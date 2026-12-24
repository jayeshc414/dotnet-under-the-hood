using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

// Transfers between accounts. Each one updates two rows in one transaction, in the order the request names them.
static class Deadlocks
{
    public static async Task Run()
    {
        var cs = await Db.Create("IncidentDeadlocks", "Max Pool Size=200");
        await using var con = new SqlConnection(cs); await con.OpenAsync();
        await Db.Exec(con, "CREATE TABLE dbo.Accounts (Id int PRIMARY KEY, Balance decimal(12,2) NOT NULL); INSERT dbo.Accounts SELECT TOP (40) ROW_NUMBER() OVER (ORDER BY (SELECT 1)), 10000 FROM sys.all_columns");

        async Task Transfer(int from, int to, decimal amount, bool ordered)
        {
            var steps = new[] { (Id: from, Change: -amount), (Id: to, Change: amount) };
            if (ordered) { steps = [.. steps.OrderBy(s => s.Id)]; }     // every transfer now takes its locks in the same order
            await using var c = new SqlConnection(cs); await c.OpenAsync();
            await using var tx = await c.BeginTransactionAsync();
            foreach (var s in steps)
            {
                await using var cmd = new SqlCommand("UPDATE dbo.Accounts SET Balance = Balance + @d WHERE Id = @id", c, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@d", s.Change); cmd.Parameters.AddWithValue("@id", s.Id);
                await cmd.ExecuteNonQueryAsync();
                await Task.Delay(3);                                 // the ledger entry and the audit row
            }
            await tx.CommitAsync();
        }

        foreach (var (name, ordered, retry) in new[] { ("as it is", false, false), ("retry on 1205", false, true), ("lowest id first", true, false) })
        {
            await Db.Exec(con, "UPDATE dbo.Accounts SET Balance = 10000");
            int failed = 0, victims = 0; var times = new List<double>(); var rng = new Random(11);
            var pairs = Enumerable.Range(0, 3000).Select(_ => { var a = rng.Next(1, 41); var b = rng.Next(1, 40); return (a, b >= a ? b + 1 : b); }).ToArray();
            var clock = Stopwatch.StartNew();
            await Parallel.ForEachAsync(pairs, new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (p, _) =>
            {
                var sw = Stopwatch.StartNew();
                for (var attempt = 1; ; attempt++)
                {
                    try { await Transfer(p.a, p.Item2, 10, ordered); break; }
                    catch (SqlException e) when (e.Number == 1205)
                    {
                        Interlocked.Increment(ref victims);
                        if (!retry || attempt == 5) { Interlocked.Increment(ref failed); break; }
                        await Task.Delay(Random.Shared.Next(10, 50) * attempt);
                    }
                }
                lock (times) { times.Add(sw.Elapsed.TotalMilliseconds); }
            });
            Console.WriteLine($"{name}: 3,000 transfers in {clock.Elapsed.TotalSeconds:F1} s, {victims} deadlocks, {failed} failed for the user, p50 {Web.Percentile(times, 50):F0} ms, p99 {Web.Percentile(times, 99):N0} ms, slowest {times.Max():N0} ms, "
                + $"total balance {await Db.One<decimal>(con, "SELECT SUM(Balance) FROM dbo.Accounts"):N0}");
        }

        // what SQL Server recorded about one of them (the system_health session is on by default)
        var xml = await Db.One<string>(con, """
            SELECT TOP 1 CAST(x.query('.') AS nvarchar(max)) FROM
              (SELECT CAST(event_data AS xml) AS d FROM sys.fn_xe_file_target_read_file('system_health*.xel', NULL, NULL, NULL) WHERE object_name = 'xml_deadlock_report') e
            CROSS APPLY d.nodes('/event/data/value/deadlock') t(x)
            WHERE d.value('(/event/data/value/deadlock/process-list/process/@currentdbname)[1]', 'sysname') = 'IncidentDeadlocks'
            ORDER BY d.value('(/event/@timestamp)[1]', 'datetime2') DESC
            """);
        var victim = Regex.Match(xml, "victimProcess id=\"([^\"]+)\"").Groups[1].Value;
        Console.WriteLine("the deadlock report from system_health:");
        foreach (Match p in Regex.Matches(xml, "<process id=\"([^\"]+)\"(.*?)</process>", RegexOptions.Singleline))
        {
            var body = p.Groups[2].Value; string A(string n) => Regex.Match(body, n + "=\"([^\"]*)\"").Groups[1].Value;
            Console.WriteLine($"  {p.Groups[1].Value}{(p.Groups[1].Value == victim ? " (victim)" : "")}: waited {A("waittime")} ms for {A("waitresource")}, lock mode {A("lockMode")}");
            Console.WriteLine($"    {Regex.Replace(Regex.Match(body, "<inputbuf>(.*?)</inputbuf>", RegexOptions.Singleline).Groups[1].Value.Trim(), "\\s+", " ")}");
        }
        foreach (Match k in Regex.Matches(xml, "<keylock (.*?)</keylock>", RegexOptions.Singleline))
        {
            var body = k.Groups[1].Value;
            Console.WriteLine($"  key lock on {Regex.Match(body, "objectname=\"([^\"]+)\"").Groups[1].Value} {Regex.Match(body, "indexname=\"([^\"]+)\"").Groups[1].Value[..6]}…: owner {Regex.Match(body, "<owner id=\"([^\"]+)\"").Groups[1].Value}, waiter {Regex.Match(body, "<waiter id=\"([^\"]+)\"").Groups[1].Value}");
        }
    }
}
