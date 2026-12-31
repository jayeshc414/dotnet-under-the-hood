using System.Diagnostics;
using Microsoft.Data.SqlClient;

/// <summary>One page of the portal: 50 open orders, eight columns. Each column has got its own little question over the years. lab.sh slow puts milliseconds between the program and the database.</summary>
static class Slow
{
    static readonly string To = Sql.Server + ";Database=afar"; static int questions;
    static async Task<object?> Ask(SqlConnection c, string sql, int id = 0) { questions++; await using var q = new SqlCommand(sql, c); q.Parameters.AddWithValue("@id", id); return await q.ExecuteScalarAsync(); }

    public static async Task Setup()
    {
        await Sql.Do("IF DB_ID('afar') IS NOT NULL DROP DATABASE afar; CREATE DATABASE afar");
        await Sql.Do("""
            CREATE TABLE Customers (Id int PRIMARY KEY, Name nvarchar(60)); CREATE TABLE Orders (Id int PRIMARY KEY, CustomerId int, DriverId int, PlacedAt datetime2, Status tinyint); CREATE TABLE Lines (Id int IDENTITY PRIMARY KEY, OrderId int, ArticleId int, Pieces int, Price decimal(9,2));
            CREATE TABLE Articles (Id int PRIMARY KEY, Weight decimal(9,3), Stock int); CREATE TABLE Drivers (Id int PRIMARY KEY, Name nvarchar(60)); CREATE TABLE Invoices (Id int IDENTITY PRIMARY KEY, CustomerId int, Paid bit); CREATE TABLE Notes (Id int IDENTITY PRIMARY KEY, OrderId int, Text nvarchar(200));
            INSERT Customers SELECT value, CONCAT('customer ', value) FROM GENERATE_SERIES(1, 800); INSERT Drivers SELECT value, CONCAT('driver ', value) FROM GENERATE_SERIES(1, 20); INSERT Articles SELECT value, value % 90 / 7.0, value % 50 FROM GENERATE_SERIES(1, 48000);
            INSERT Orders SELECT value, 1 + value % 800, 1 + value % 20, DATEADD(minute, -value, '2026-10-06'), CASE WHEN value <= 50 THEN 0 ELSE 1 END FROM GENERATE_SERIES(1, 60000);
            INSERT Lines (OrderId, ArticleId, Pieces, Price) SELECT o.value, 1 + (o.value * 37 + l.value * 911) % 48000, 1 + l.value % 9, (o.value + l.value) % 200 + 0.5 FROM GENERATE_SERIES(1, 60000) o CROSS JOIN GENERATE_SERIES(1, 4) l;
            INSERT Invoices (CustomerId, Paid) SELECT 1 + value % 800, value % 3 FROM GENERATE_SERIES(1, 20000); INSERT Notes (OrderId, Text) SELECT value * 3, 'Ring twice' FROM GENERATE_SERIES(1, 20000);
            CREATE INDEX a ON Lines (OrderId) INCLUDE (ArticleId, Pieces, Price); CREATE INDEX b ON Invoices (CustomerId) INCLUDE (Paid); CREATE INDEX c ON Notes (OrderId); CREATE INDEX d ON Orders (Status) INCLUDE (CustomerId, DriverId, PlacedAt); CREATE INDEX e ON Orders (CustomerId) INCLUDE (PlacedAt);
            """, "afar");
    }

    /// <summary>As it has grown: for each row, eight questions.</summary>
    static async Task<int> Little(SqlConnection c)
    {
        var rows = new List<(int Id, int Customer, int Driver)>(); questions++; await using (var q = new SqlCommand("SELECT Id, CustomerId, DriverId FROM Orders WHERE Status = 0 ORDER BY PlacedAt DESC", c)) { await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { rows.Add((r.GetInt32(0), r.GetInt32(1), r.GetInt32(2))); } }
        foreach (var o in rows)
        {
            await Ask(c, "SELECT Name FROM Customers WHERE Id = @id", o.Customer); await Ask(c, "SELECT SUM(Pieces) FROM Lines WHERE OrderId = @id", o.Id); await Ask(c, "SELECT SUM(Pieces * Price) FROM Lines WHERE OrderId = @id", o.Id); await Ask(c, "SELECT SUM(l.Pieces * a.Weight) FROM Lines l JOIN Articles a ON a.Id = l.ArticleId WHERE OrderId = @id", o.Id);
            await Ask(c, "SELECT COUNT(*) FROM Lines l JOIN Articles a ON a.Id = l.ArticleId WHERE OrderId = @id AND a.Stock < l.Pieces", o.Id); await Ask(c, "SELECT Name FROM Drivers WHERE Id = @id", o.Driver); await Ask(c, "SELECT COUNT(*) FROM Invoices WHERE CustomerId = @id AND Paid = 0", o.Customer); await Ask(c, "SELECT TOP 1 Text FROM Notes WHERE OrderId = @id", o.Id);
        }
        return rows.Count;
    }

    const string OneQuestion = """
        SELECT o.Id, c.Name, l.Pieces, l.Total, l.Weight, l.Missing, d.Name, i.Unpaid, n.Text
        FROM Orders o JOIN Customers c ON c.Id = o.CustomerId JOIN Drivers d ON d.Id = o.DriverId
        CROSS APPLY (SELECT SUM(x.Pieces) Pieces, SUM(x.Pieces * x.Price) Total, SUM(x.Pieces * a.Weight) Weight, COUNT(CASE WHEN a.Stock < x.Pieces THEN 1 END) Missing FROM Lines x JOIN Articles a ON a.Id = x.ArticleId WHERE x.OrderId = o.Id) l
        CROSS APPLY (SELECT COUNT(*) Unpaid FROM Invoices WHERE CustomerId = o.CustomerId AND Paid = 0) i OUTER APPLY (SELECT TOP 1 Text FROM Notes WHERE OrderId = o.Id) n
        WHERE o.Status = 0 ORDER BY o.PlacedAt DESC
        """;
    static async Task<int> One(SqlConnection c) { questions++; await using var q = new SqlCommand(OneQuestion, c); await using var r = await q.ExecuteReaderAsync(); var n = 0; while (await r.ReadAsync()) { n++; } return n; }
    static async Task<int> AtOnce()   // the little ones, eight connections at the same time
    {
        await using var c = new SqlConnection(To); await c.OpenAsync(); questions++; var ids = new List<int>(); await using (var q = new SqlCommand("SELECT Id FROM Orders WHERE Status = 0", c)) { await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { ids.Add(r.GetInt32(0)); } }
        await Parallel.ForEachAsync(Enumerable.Range(0, 400), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, _) => { await using var x = new SqlConnection(To); await x.OpenAsync(CancellationToken.None); Interlocked.Increment(ref questions); await using var q = new SqlCommand("SELECT SUM(Pieces) FROM Lines WHERE OrderId = @id", x); q.Parameters.AddWithValue("@id", ids[i / 8]); await q.ExecuteScalarAsync(CancellationToken.None); }); return ids.Count;
    }

    public static async Task Run()
    {
        await using var c = new SqlConnection(To); await c.OpenAsync(); await Little(c); await One(c); await AtOnce(); var way = await Way(c, 100);
        Console.WriteLine($"one question that needs no work: {way:N2} ms");
        async Task Page(string name, Func<Task<int>> page) { var times = new List<(double Ms, double Cpu)>(); var asked = 0; for (var i = 0; i < 3; i++) { questions = 0; var cpu = Environment.CpuUsage.TotalTime; var w = Stopwatch.StartNew(); await page(); times.Add((w.Elapsed.TotalMilliseconds, (Environment.CpuUsage.TotalTime - cpu).TotalMilliseconds)); asked = questions; } var (ms, used) = times.OrderBy(t => t.Ms).ElementAt(1); Console.WriteLine($"   {name,-34} {asked,3} questions   {ms,7:N0} ms, of which this program has worked {used,4:N0} ms   ({asked} x {way:N1} ms = {asked * way:N0} ms)"); }
        await Page("the page as it has grown", () => Little(c)); await Page("... eight at the same time", AtOnce); await Page("the page with one question", () => One(c));
        long bytes = 0; var times = new List<double>(); for (var i = 0; i < 4; i++) { bytes = 0; var big = Stopwatch.StartNew(); await using var q = new SqlCommand("SELECT TOP 60000 *, REPLICATE('x', 100) p FROM Lines", c); await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { bytes += 130; } times.Add(big.Elapsed.TotalMilliseconds); }
        Console.WriteLine($"   60,000 rows, about {bytes / 1048576} MB, in one question: {times.Skip(1).Order().ElementAt(1):N0} ms");
        var open = Stopwatch.StartNew(); for (var i = 0; i < 5; i++) { await using var x = new SqlConnection(To + ";Pooling=false"); await x.OpenAsync(); } Console.WriteLine($"   opening a new connection: {open.Elapsed.TotalMilliseconds / 5:N0} ms, that's {open.Elapsed.TotalMilliseconds / 5 / way:N0} times there and back");
    }
    public static async Task<double> Way(SqlConnection c, int n) { var all = new List<double>(); for (var i = 0; i < n; i++) { var w = Stopwatch.StartNew(); await using var q = new SqlCommand("SELECT 1", c); await q.ExecuteScalarAsync(); all.Add(w.Elapsed.TotalMilliseconds); } return all.Order().ElementAt(n / 2); }
}
