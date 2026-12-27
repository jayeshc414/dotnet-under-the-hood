using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

/// <summary>1.3 million orders with 4.6 million lines have to get into the new database. How fast, how much memory, and what if the plug is pulled?</summary>
static class Load
{
    public const string Schema = """
        CREATE TABLE Customers(Id int NOT NULL PRIMARY KEY, Name nvarchar(80) NOT NULL, Street nvarchar(80), Zip varchar(10), City nvarchar(80), Country char(2) NOT NULL, Phone varchar(40), Since date NULL, Status varchar(10) NOT NULL, Blocked bit NOT NULL, PaymentDays smallint NOT NULL, Prepayment bit NOT NULL, Remark nvarchar(255));
        CREATE TABLE Orders(Id int NOT NULL PRIMARY KEY, CustomerId int NOT NULL, OrderedAt datetime2(0) NOT NULL, Status smallint NOT NULL, Total decimal(12,2) NOT NULL, Currency char(3) NOT NULL);
        CREATE TABLE OrderLines(OrderId int NOT NULL, Position smallint NOT NULL, Article varchar(12) NOT NULL, Quantity decimal(10,3) NOT NULL, Price decimal(12,4) NOT NULL, Per smallint NOT NULL, Discount decimal(5,2) NOT NULL, Amount decimal(12,2) NOT NULL, PRIMARY KEY(OrderId, Position));
        CREATE TABLE Bookmark(Step varchar(40) NOT NULL PRIMARY KEY, LastId int NOT NULL, Rows bigint NOT NULL);
        """;
    public static async Task NewAsync(string? without = null) { await Db.FreshAsync("new"); await Db.RunAsync(Db.New, without is null ? Schema : Schema.Replace(without, "")); }
    const string Heads = "SELECT ONO, CNO, CAST(ODATE AS datetime2(0)), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END FROM ORDH", Lines = "SELECT ONO, POS, ANO, QTY, PRICE, PER, DISC, AMOUNT FROM ORDP";
    static async Task<double> LogMbAsync() => await Db.OneAsync<double>(Db.New, "SELECT num_of_bytes_written / 1048576.0 FROM sys.dm_io_virtual_file_stats(DB_ID('new'), 2)");
    static string Time(double seconds) => seconds < 100 ? $"{seconds:0.0} s" : seconds < 6000 ? $"{seconds / 60:0} min" : $"{seconds / 3600:0.0} h";

    sealed class Order { public int Id { get; set; } public int CustomerId { get; set; } public DateTime OrderedAt { get; set; } public short Status { get; set; } public decimal Total { get; set; } public string Currency { get; set; } = ""; public List<Line> Lines { get; set; } = []; }
    sealed class Line { public int OrderId { get; set; } public short Position { get; set; } public string Article { get; set; } = ""; public decimal Quantity { get; set; } public decimal Price { get; set; } public short Per { get; set; } public decimal Discount { get; set; } public decimal Amount { get; set; } }
    sealed class Shop : DbContext
    {
        public DbSet<Order> Orders => Set<Order>();
        protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlServer(Db.New);
        protected override void OnModelCreating(ModelBuilder b)
        {
            b.Entity<Order>(e => { e.ToTable("Orders"); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Total).HasPrecision(12, 2); e.Property(x => x.OrderedAt).HasColumnType("datetime2(0)"); e.Property(x => x.Currency).HasColumnType("char(3)"); e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId); });
            b.Entity<Line>(e => { e.ToTable("OrderLines"); e.HasKey(x => new { x.OrderId, x.Position }); e.Property(x => x.Quantity).HasPrecision(10, 3); e.Property(x => x.Price).HasPrecision(12, 4); e.Property(x => x.Discount).HasPrecision(5, 2); e.Property(x => x.Amount).HasPrecision(12, 2); e.Property(x => x.Article).HasColumnType("varchar(12)"); });
        }
    }

    /// <summary>The same 20,000 orders in four ways, and what that would mean for all of them.</summary>
    public static async Task Ways()
    {
        const int n = 20_000; var from = 1_500_000; var heads = Db.Rows(Db.Old, $"{Heads} WHERE ONO >= {from} AND ONO < {from + n} ORDER BY ONO").ToList(); var lines = Db.Rows(Db.Old, $"{Lines} WHERE ONO >= {from} AND ONO < {from + n} ORDER BY ONO, POS").ToList(); var by = lines.ToLookup(l => (int)l[0]!);
        List<Order> Make() => [.. heads.Select(h => new Order { Id = (int)h[0]!, CustomerId = (int)h[1]!, OrderedAt = (DateTime)h[2]!, Status = (short)h[3]!, Total = (decimal)h[4]!, Currency = (string)h[5]!, Lines = [.. by[(int)h[0]!].Select(l => new Line { OrderId = (int)l[0]!, Position = (short)l[1]!, Article = (string)l[2]!, Quantity = (decimal)l[3]!, Price = (decimal)l[4]!, Per = (short)l[5]!, Discount = (decimal)l[6]!, Amount = (decimal)l[7]! })] })];
        Console.WriteLine($"{n:N0} orders with {lines.Count:N0} lines; all of them: {OldSystem.Orders:N0} orders"); var rows = n + lines.Count;
        var ways = new (string, Func<Task>)[]
        {
            ("one INSERT per row, each on its own", async () => { await using var c = new SqlConnection(Db.New); await c.OpenAsync(); foreach (var h in heads) { await Db.RunAsync(c, null, "INSERT Orders VALUES(@a,@b,@c,@d,@e,@f)", ("@a", h[0]!), ("@b", h[1]!), ("@c", h[2]!), ("@d", h[3]!), ("@e", h[4]!), ("@f", h[5]!)); } foreach (var l in lines) { await Db.RunAsync(c, null, "INSERT OrderLines VALUES(@a,@b,@c,@d,@e,@f,@g,@h)", ("@a", l[0]!), ("@b", l[1]!), ("@c", l[2]!), ("@d", l[3]!), ("@e", l[4]!), ("@f", l[5]!), ("@g", l[6]!), ("@h", l[7]!)); } }),
            ("EF Core, SaveChanges after each order", async () => { foreach (var o in Make()) { await using var db = new Shop(); db.Add(o); await db.SaveChangesAsync(); } }),
            ("EF Core, SaveChanges after 1,000 orders", async () => { foreach (var part in Make().Chunk(1_000)) { await using var db = new Shop(); db.AddRange(part); await db.SaveChangesAsync(); } }),
            ("SqlBulkCopy", async () => { await Db.BulkAsync(Db.New, "Orders", heads); await Db.BulkAsync(Db.New, "OrderLines", lines); }),
        };
        await NewAsync(); await using (var warm = new Shop()) { _ = await warm.Orders.CountAsync(); }
        foreach (var (name, run) in ways)
        {
            await Db.RunAsync(Db.New, "TRUNCATE TABLE OrderLines; TRUNCATE TABLE Orders"); var w = Stopwatch.StartNew(); await run(); var s = w.Elapsed.TotalSeconds;
            Console.WriteLine($"{name,-42} {s,7:0.00} s  {rows / s,9:N0} rows a second  all of them: {Time(s * OldSystem.Orders / n)}   ({await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders"):N0} + {await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM OrderLines"):N0})");
        }
    }

    /// <summary>Everything, straight through: the reader of the old database is the source of the bulk copy. "list" collects all rows first.</summary>
    public static async Task Memory()
    {
        foreach (var how in new[] { "list", "stream" }) { await NewAsync(); using var p = Process.Start(new ProcessStartInfo("dotnet", [Environment.ProcessPath!.EndsWith("dotnet") ? typeof(Load).Assembly.Location : typeof(Load).Assembly.Location, "copy-" + how]))!; await p.WaitForExitAsync(); }
    }
    public static async Task CopyList() { var w = Stopwatch.StartNew(); var all = Db.Rows(Db.Old, Lines).ToList(); await Db.BulkAsync(Db.New, "OrderLines", all); Peak("all rows in a list first", w, all.Count); }
    public static async Task CopyStream()
    {
        var w = Stopwatch.StartNew(); await using var from = new SqlConnection(Db.Old); await from.OpenAsync(); await using var cmd = new SqlCommand(Lines + " ORDER BY ONO, POS", from) { CommandTimeout = 900 }; await using var reader = await cmd.ExecuteReaderAsync();
        using var bulk = new SqlBulkCopy(Db.New, SqlBulkCopyOptions.TableLock) { DestinationTableName = "OrderLines", BatchSize = 50_000, BulkCopyTimeout = 900, EnableStreaming = true }; await bulk.WriteToServerAsync(reader); Peak("from reader to bulk copy", w, bulk.RowsCopied64);
    }
    static void Peak(string how, Stopwatch w, long rows) => Console.WriteLine($"{how,-26} {rows:N0} lines in {w.Elapsed.TotalSeconds:0.0} s, at most {int.Parse(File.ReadLines("/proc/self/status").First(l => l.StartsWith("VmHWM")).Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) / 1024:N0} MB of memory");

    /// <summary>Two more indexes on the lines: there from the beginning, or built at the end?</summary>
    public static async Task Indexes()
    {
        const string more = "CREATE INDEX ix_article ON OrderLines(Article) INCLUDE(Quantity, Amount); CREATE INDEX ix_amount ON OrderLines(Amount)";
        foreach (var (name, before, after, sorted) in new[] { ("all three there from the start", more, "", true), ("only the key, the other two at the end", "", more, true), ("only the key, rows in any order", "", more, false), ("no key at all, everything at the end", "ALTER", more, true) })
        {
            await NewAsync(); if (before == "ALTER") { var pk = await Db.OneAsync<string>(Db.New, "SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('OrderLines')"); await Db.RunAsync(Db.New, $"ALTER TABLE OrderLines DROP CONSTRAINT [{pk}]"); } else if (before != "") { await Db.RunAsync(Db.New, before); }
            var log = await LogMbAsync(); var w = Stopwatch.StartNew();
            await using (var from = new SqlConnection(Db.Old)) { await from.OpenAsync(); await using var cmd = new SqlCommand(Lines + (sorted ? " ORDER BY ONO, POS" : " ORDER BY ANO"), from) { CommandTimeout = 900 }; await using var reader = await cmd.ExecuteReaderAsync(); using var bulk = new SqlBulkCopy(Db.New, SqlBulkCopyOptions.TableLock) { DestinationTableName = "OrderLines", BatchSize = 50_000, BulkCopyTimeout = 900, EnableStreaming = true }; if (sorted && before != "ALTER") { bulk.ColumnOrderHints.Add("OrderId", SortOrder.Ascending); bulk.ColumnOrderHints.Add("Position", SortOrder.Ascending); } await bulk.WriteToServerAsync(reader); }
            var load = w.Elapsed.TotalSeconds; if (before == "ALTER") { await Db.RunAsync(Db.New, "ALTER TABLE OrderLines ADD PRIMARY KEY(OrderId, Position)"); } if (after != "") { await Db.RunAsync(Db.New, after); }
            Console.WriteLine($"{name,-40} loading {load,5:0.0} s + indexes {w.Elapsed.TotalSeconds - load,5:0.0} s = {w.Elapsed.TotalSeconds,5:0.0} s, {await LogMbAsync() - log,6:N0} MB written to the log");
        }
    }

    /// <summary>The new table has a foreign key to the customers. 16,190 orders belong to customers that aren't there any more. Does the key stop them?</summary>
    public static async Task Keys()
    {
        async Task Fill() { await NewAsync(); await Db.BulkAsync(Db.New, "Customers", Mapping.Load().Select(c => new object?[] { c.No, c.Name1, c.Street, c.Zip, c.City, "DE", c.Phone, null, "active", false, c.Terms, false, null })); await Db.RunAsync(Db.New, "ALTER TABLE Orders ADD CONSTRAINT fk_customer FOREIGN KEY(CustomerId) REFERENCES Customers(Id)"); }
        async Task Copy(SqlBulkCopyOptions o) { await using var from = new SqlConnection(Db.Old); await from.OpenAsync(); await using var cmd = new SqlCommand(Heads + " ORDER BY ONO", from); await using var r = await cmd.ExecuteReaderAsync(); using var bulk = new SqlBulkCopy(Db.New, o) { DestinationTableName = "Orders", BatchSize = 50_000, EnableStreaming = true, BulkCopyTimeout = 900 }; await bulk.WriteToServerAsync(r); }
        async Task State(string when) => Console.WriteLine($"  {when}: {await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders"):N0} orders, {await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders o WHERE NOT EXISTS (SELECT * FROM Customers c WHERE c.Id = o.CustomerId)"):N0} of them without a customer. The key is {(await Db.OneAsync<bool>(Db.New, "SELECT is_not_trusted FROM sys.foreign_keys WHERE name = 'fk_customer'") ? "there, but the database doesn't trust it any more" : "there and trusted")}");
        await Fill(); try { await Db.RunAsync(Db.New, "INSERT Orders SELECT TOP 1 ONO, CNO, ODATE, STAT, TOTAL, CUR FROM old.dbo.ORDH o WHERE NOT EXISTS (SELECT * FROM old.dbo.CUST c WHERE c.CNO = o.CNO)"); } catch (SqlException e) { Console.WriteLine($"a normal INSERT of such an order: {e.Message.Split('\n')[0]}"); }
        await Copy(SqlBulkCopyOptions.TableLock); await State("SqlBulkCopy as it comes");
        try { await Db.RunAsync(Db.New, "ALTER TABLE Orders WITH CHECK CHECK CONSTRAINT fk_customer"); } catch (SqlException e) { Console.WriteLine($"  checking afterwards: {e.Message.Split('\n')[0]}"); }
        await Fill(); try { await Copy(SqlBulkCopyOptions.TableLock | SqlBulkCopyOptions.CheckConstraints); } catch (SqlException e) { Console.WriteLine($"with CheckConstraints: {e.Message.Split('\n')[0]}"); } await State("with CheckConstraints");
        await Db.RunAsync(Db.New, "TRUNCATE TABLE Orders; ALTER TABLE Orders WITH CHECK CHECK CONSTRAINT fk_customer; INSERT Customers(Id, Name, Country, Status, Blocked, PaymentDays, Prepayment) VALUES(1, 'Former customers', 'DE', 'closed', 1, 0, 1)");
        var w = Stopwatch.StartNew(); await Copy(SqlBulkCopyOptions.TableLock); await Db.RunAsync(Db.New, "UPDATE o SET CustomerId = 1 FROM Orders o WHERE NOT EXISTS (SELECT * FROM Customers c WHERE c.Id = o.CustomerId)"); var t = w.Elapsed.TotalSeconds; await Db.RunAsync(Db.New, "ALTER TABLE Orders WITH CHECK CHECK CONSTRAINT fk_customer"); await State($"with a customer called 'Former customers' (loading {t:0.0} s, checking {w.Elapsed.TotalSeconds - t:0.0} s)");
    }
}
