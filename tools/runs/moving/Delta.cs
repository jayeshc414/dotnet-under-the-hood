using System.Diagnostics;
using Microsoft.Data.SqlClient;

/// <summary>The big load ran on Tuesday at 14:00. Until Friday at 18:00, people go on working in the old system. How does the new one get to know about that?</summary>
static class Delta
{
    static readonly DateTime loaded = new(2026, 5, 5, 14, 0, 0);
    const string Strong = "SUM(CONVERT(decimal(38,0), CONVERT(bigint, SUBSTRING(HASHBYTES('SHA2_256', {0}), 1, 8))))", Quick = "SUM(CONVERT(decimal(38,0), BINARY_CHECKSUM({0})))";
    const string OldHead = "CONCAT_WS('|', ONO, CNO, CONVERT(char(19), CAST(ODATE AS datetime2(0)), 126), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END)", NewHead = "CONCAT_WS('|', Id, CustomerId, CONVERT(char(19), OrderedAt, 126), Status, Total, Currency)";
    const string OldLine = "CONCAT_WS('|', ONO, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT)", NewLine = "CONCAT_WS('|', OrderId, Position, Article, Quantity, Price, Per, Discount, Amount)";

    /// <summary>What happens in the old system in these three days. Each of the five leaves other traces.</summary>
    static async Task<Dictionary<string, HashSet<int>>> WorkAsync()
    {
        async Task<HashSet<int>> Ids(string sql) { var s = Db.Rows(Db.Old, sql).Select(r => (int)r[0]!).ToHashSet(); await Task.CompletedTask; return s; }
        var r = new Dictionary<string, HashSet<int>>(); var first = OldSystem.Orders + 700_000;
        await Db.RunAsync(Db.Old, $"INSERT ORDH SELECT TOP 1214 {first} + ROW_NUMBER() OVER (ORDER BY ONO) - 1, CNO, DATEADD(minute, 3 * ROW_NUMBER() OVER (ORDER BY ONO), '20260505 14:02'), 2, TOTAL, CUR, TAKENBY, DATEADD(minute, 3 * ROW_NUMBER() OVER (ORDER BY ONO), '20260505 14:02') FROM ORDH WHERE ONO >= 1900000 ORDER BY ONO; INSERT ORDP SELECT {first} + p.ONO - 1900000, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT FROM ORDP p WHERE p.ONO >= 1900000 AND p.ONO < 1901214");
        r["new orders"] = await Ids($"SELECT ONO FROM ORDH WHERE ONO >= {first}");
        var used = "SELECT ONO FROM TOUCHED"; await Db.RunAsync(Db.Old, "CREATE TABLE TOUCHED(ONO int PRIMARY KEY, WHO varchar(40))");
        async Task Touch(string who, string where, int n, string change) { await Db.RunAsync(Db.Old, $"INSERT TOUCHED SELECT TOP {n} ONO, '{who}' FROM ORDH WHERE {where} AND ONO < {first} AND ONO NOT IN ({used}) ORDER BY ONO DESC"); await Db.RunAsync(Db.Old, change.Replace("$ids", $"(SELECT ONO FROM TOUCHED WHERE WHO = '{who}')")); r[who] = await Ids($"SELECT ONO FROM TOUCHED WHERE WHO = '{who}'"); }
        await Touch("changed on the screen", "STAT = 2", 1_870, "UPDATE ORDH SET STAT = 5, CHANGED = DATEADD(minute, ONO % 4000, '20260505 14:10') WHERE ONO IN $ids");
        await Touch("the job at night", "STAT = 2", 640, "UPDATE ORDH SET STAT = 5 WHERE ONO IN $ids");                                             // plain SQL: nobody has thought of CHANGED
        await Touch("total typed over", "TAKENBY IN ('HK','MB') AND STAT = 5", 85, "UPDATE ORDH SET TOTAL = ROUND(TOTAL * 0.95, 2), CHANGED = '20260505' WHERE ONO IN $ids");   // this window only knows the day, not the time
        await Touch("only a line changed", "STAT = 5 AND ONO % 7 = 3", 140, "UPDATE ORDP SET ANO = 'AB-20001' WHERE POS = 10 AND ONO IN $ids");                         // the order itself isn't touched
        await Touch("deleted", "STAT = 9 AND ONO % 3 = 1", 23, "DELETE FROM ORDP WHERE ONO IN $ids; DELETE FROM ORDH WHERE ONO IN $ids");
        return r;
    }

    public static async Task Run()
    {
        if (await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM sys.tables WHERE name = 'TOUCHED'") > 0) { await OldSystem.CreateAsync(); }
        await Load.NewAsync(); await Crash.BookmarkAsync();
        try { await Db.RunAsync(Db.Old, "ALTER DATABASE old SET CHANGE_TRACKING = ON (CHANGE_RETENTION = 14 DAYS)"); await Db.RunAsync(Db.Old, "ALTER TABLE ORDH ENABLE CHANGE_TRACKING"); } catch (SqlException e) { Console.WriteLine($"change tracking: {e.Message.Split('\n')[0]}"); }
        foreach (var (t, k) in new[] { ("ORDH", "ONO"), ("ORDP", "ONO, POS") }) { await Db.RunAsync(Db.Old, $"DROP INDEX pk_{t.ToLower()} ON {t}; ALTER TABLE {t} ADD CONSTRAINT pk_{t.ToLower()} PRIMARY KEY CLUSTERED ({k}); ALTER TABLE {t} ENABLE CHANGE_TRACKING"); }
        var before = await Db.OneAsync<long>(Db.Old, "SELECT CHANGE_TRACKING_CURRENT_VERSION()"); var real = await WorkAsync(); var all = real.Values.Sum(v => v.Count);
        Console.WriteLine($"three days of work: {string.Join(", ", real.Select(p => $"{p.Key} {p.Value.Count:N0}"))}; altogether {all:N0} orders");
        void Show(string how, HashSet<int> found, double s) => Console.WriteLine($"{how,-46} {found.Count,6:N0} found, {all - real.Values.Sum(v => v.Count(found.Contains)),4:N0} of {all:N0} missed{(real.Any(p => p.Value.Any(x => !found.Contains(x))) ? $" ({string.Join(", ", real.Select(p => (p.Key, N: p.Value.Count(x => !found.Contains(x)))).Where(x => x.N > 0).Select(x => $"{x.Key} {x.N}"))})" : "")}, {s:0.0} s");
        var w = Stopwatch.StartNew(); Show("CHANGED after the last load", [.. Db.Rows(Db.Old, $"SELECT ONO FROM ORDH WHERE CHANGED > '{loaded:s}'").Select(r => (int)r[0]!)], w.Elapsed.TotalSeconds);
        w.Restart(); Show("CHANGED, with a day to spare", [.. Db.Rows(Db.Old, $"SELECT ONO FROM ORDH WHERE CHANGED >= '{loaded.AddDays(-1):s}'").Select(r => (int)r[0]!)], w.Elapsed.TotalSeconds);
        w.Restart(); Show("change tracking in the old database", [.. Db.Rows(Db.Old, $"SELECT ONO FROM CHANGETABLE(CHANGES ORDH, {before}) c UNION SELECT ONO FROM CHANGETABLE(CHANGES ORDP, {before}) c").Select(r => (int)r[0]!)], w.Elapsed.TotalSeconds);
        w.Restart(); Show("fingerprints with BINARY_CHECKSUM", Compare(Quick).Found, w.Elapsed.TotalSeconds);
        w.Restart(); var (found, blocks, rows) = Compare(); Show("fingerprints with SHA-256", found, w.Elapsed.TotalSeconds); Console.WriteLine($"  compared: {blocks.All:N0} blocks of 1,000 orders, {blocks.Off:N0} of them different, and in those {rows:N0} orders one by one");
        // Taking it over: what's changed goes out and comes in again, as whole orders, in one transaction.
        w.Restart(); await ApplyAsync(found); var t1 = w.Elapsed.TotalSeconds; w.Restart(); var again = Compare(); Console.WriteLine($"taken over in {t1:0.0} s; compared again in {w.Elapsed.TotalSeconds:0.0} s: {again.Found.Count} different");
        Console.WriteLine($"  orders: old {await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH"):N0}, new {await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders"):N0}");
    }

    public static (HashSet<int> Found, (int All, int Off) Blocks, int Rows) Compare(string hash = Strong)
    {
        var quick = hash == Quick; string T(string text) => quick ? text["CONCAT_WS('|', ".Length..^1] : text;
        Dictionary<int, (long, decimal)> Read(string cs, string sql) => Db.Rows(cs, sql).ToDictionary(r => (int)r[0]!, r => ((long)r[1]!, (decimal)r[2]!));
        string Q(string id, string text, string table, string by, string where = "") => $"SELECT {by}, count_big(*), {string.Format(hash, T(text))} FROM {table} {where} GROUP BY {by}";
        var tasks = new[] { Task.Run(() => Read(Db.Old, Q("ONO", OldHead, "ORDH", "ONO / 1000"))), Task.Run(() => Read(Db.New, Q("Id", NewHead, "Orders", "Id / 1000"))), Task.Run(() => Read(Db.Old, Q("ONO", OldLine, "ORDP", "ONO / 1000"))), Task.Run(() => Read(Db.New, Q("OrderId", NewLine, "OrderLines", "OrderId / 1000"))) };
        Task.WaitAll(tasks); var (a, b, c, d) = (tasks[0].Result, tasks[1].Result, tasks[2].Result, tasks[3].Result);
        var off = a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k) || c.GetValueOrDefault(k) != d.GetValueOrDefault(k)).ToList(); var found = new HashSet<int>(); var rows = 0;
        if (off.Count > 0)
        {
            var some = string.Join(',', off); var (a1, b1, c1, d1) = (Read(Db.Old, Q("", OldHead, "ORDH", "ONO", $"WHERE ONO / 1000 IN ({some})")), Read(Db.New, Q("", NewHead, "Orders", "Id", $"WHERE Id / 1000 IN ({some})")), Read(Db.Old, Q("", OldLine, "ORDP", "ONO", $"WHERE ONO / 1000 IN ({some})")), Read(Db.New, Q("", NewLine, "OrderLines", "OrderId", $"WHERE OrderId / 1000 IN ({some})")));
            foreach (var k in a1.Keys.Union(b1.Keys)) { rows++; if (a1.GetValueOrDefault(k) != b1.GetValueOrDefault(k) || c1.GetValueOrDefault(k) != d1.GetValueOrDefault(k)) { found.Add(k); } }
        }
        return (found, (a.Keys.Union(b.Keys).Count(), off.Count), rows);
    }

    static async Task ApplyAsync(HashSet<int> ids)
    {
        await using var to = new SqlConnection(Db.New); await to.OpenAsync(); await using var t = (SqlTransaction)await to.BeginTransactionAsync(); var list = string.Join(',', ids);
        await Db.RunAsync(to, t, $"DELETE FROM OrderLines WHERE OrderId IN ({list}); DELETE FROM Orders WHERE Id IN ({list})");
        foreach (var (table, sql) in new[] { ("Orders", $"SELECT ONO, CNO, CAST(ODATE AS datetime2(0)), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END FROM ORDH WHERE ONO IN ({list})"), ("OrderLines", $"SELECT ONO, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT FROM ORDP WHERE ONO IN ({list})") }) { using var bulk = new SqlBulkCopy(to, SqlBulkCopyOptions.CheckConstraints, t) { DestinationTableName = table }; using var rows = new RowReader(Db.Rows(Db.Old, sql)); await bulk.WriteToServerAsync(rows); }
        await t.CommitAsync();
    }
}
