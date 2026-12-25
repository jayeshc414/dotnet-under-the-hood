using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data;
using System.Diagnostics;
using System.Text.Json;

class Product { public int Id { get; set; } public required string Name { get; set; } public decimal Price { get; set; } public string? ChangedBy { get; set; } public DateTime? ChangedAt { get; set; } }
class Entry { public long Id { get; set; } public int Product { get; set; } public string? Before { get; set; } public string? After { get; set; } public string? Who { get; set; } public DateTime At { get; set; } }

/// <summary>A catalogue that writes down each change in four ways at once: columns, an interceptor, a trigger and a temporal table.</summary>
class Catalogue(string cs, string who) : DbContext
{
    public DbSet<Product> Products => Set<Product>(); public DbSet<Entry> Audit => Set<Entry>();
    protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlServer(cs).AddInterceptors(new Recorder(who));
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Product>(p => { p.ToTable("Products", t => { t.IsTemporal(x => { x.HasPeriodStart("ValidFrom"); x.HasPeriodEnd("ValidTo"); x.UseHistoryTable("ProductsHistory"); }); t.HasTrigger("Watch"); }); p.Property(x => x.Price).HasPrecision(10, 2); });
        b.Entity<Entry>().ToTable("Audit");
    }
}

/// <summary>Sets the columns and writes an entry with the old and the new values, in the same transaction.</summary>
class Recorder(string who) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
    {
        foreach (var x in e.Context!.ChangeTracker.Entries<Product>().Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
        {
            var before = x.State == EntityState.Added ? null : JsonSerializer.Serialize(x.OriginalValues.ToObject());
            if (x.State != EntityState.Deleted) (x.Entity.ChangedBy, x.Entity.ChangedAt) = (who, DateTime.UtcNow);
            e.Context.Add(new Entry { Product = x.Entity.Id, Before = before, After = x.State == EntityState.Deleted ? null : JsonSerializer.Serialize(x.Entity), Who = who, At = DateTime.UtcNow });
        }
        return ValueTask.FromResult(result);
    }
}

/// <summary>Who changed what, and when? Four ways to record it, and what each of them misses.</summary>
static class History
{
    const string Period = "ValidFrom datetime2 GENERATED ALWAYS AS ROW START HIDDEN NOT NULL, ValidTo datetime2 GENERATED ALWAYS AS ROW END HIDDEN NOT NULL, PERIOD FOR SYSTEM_TIME (ValidFrom, ValidTo)";
    static string Versioned(string table) => $"WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = dbo.{table}History))";

    public static async Task CatchAsync()
    {
        var cs = await Db.FreshAsync("SchemaCatch"); await using (var c = new Catalogue(cs, "setup")) await c.Database.EnsureCreatedAsync();
        await Db.RunAsync(cs, "CREATE TABLE TriggerLog (Id int IDENTITY PRIMARY KEY, Product int, OldPrice decimal(10,2), NewPrice decimal(10,2), Login sysname DEFAULT ORIGINAL_LOGIN(), At datetime2 DEFAULT SYSUTCDATETIME())");
        await Db.RunAsync(cs, "CREATE TRIGGER Watch ON Products AFTER INSERT, UPDATE, DELETE AS BEGIN SET NOCOUNT ON; INSERT TriggerLog (Product, OldPrice, NewPrice) SELECT COALESCE(i.Id, d.Id), d.Price, i.Price FROM inserted i FULL JOIN deleted d ON d.Id = i.Id END");
        await using (var c = new Catalogue(cs, "ada")) { for (var i = 1; i <= 6; i++) c.Add(new Product { Name = $"Lamp {i}", Price = 100 }); await c.SaveChangesAsync(); }

        await StepAsync("Ben, in the program: SaveChanges", 1, async () => { await using var c = new Catalogue(cs, "ben"); (await c.Products.FindAsync(1))!.Price = 90; await c.SaveChangesAsync(); });
        await StepAsync("the nightly job: ExecuteUpdate", 2, async () => { await using var c = new Catalogue(cs, "nightly job"); await c.Products.Where(p => p.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(p => p.Price, 90)); });
        await StepAsync("somebody, by hand in SQL", 3, () => Db.RunAsync(cs, "UPDATE Products SET Price = 90 WHERE Id = 3"));
        await StepAsync("Ben deletes it: SaveChanges", 4, async () => { await using var c = new Catalogue(cs, "ben"); c.Remove((await c.Products.FindAsync(4))!); await c.SaveChangesAsync(); });
        await StepAsync("the import: SqlBulkCopy", 1000, async () =>
        {
            var t = new DataTable(); t.Columns.Add("Id", typeof(int)); t.Columns.Add("Name", typeof(string)); t.Columns.Add("Price", typeof(decimal)); t.Rows.Add(1000, "Imported lamp", 90m);
            using var bulk = new SqlBulkCopy(cs, SqlBulkCopyOptions.KeepIdentity) { DestinationTableName = "Products" }; foreach (DataColumn x in t.Columns) bulk.ColumnMappings.Add(x.ColumnName, x.ColumnName); await bulk.WriteToServerAsync(t);
        });
        await StepAsync("somebody only looks at it", 5, () => Db.OneAsync<string>(cs, "SELECT Name FROM Products WHERE Id = 5"));

        async Task StepAsync(string what, int id, Func<Task> change)
        {
            var (audit, log, old) = (await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM Audit"), await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM TriggerLog"), await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM ProductsHistory"));
            await Task.Delay(50); await change();
            var row = (await Db.RowsAsync(cs, $"SELECT ISNULL(ChangedBy, 'empty') FROM Products WHERE Id = {id}")).FirstOrDefault()?[0] ?? "the row is gone";
            var a = (await Db.RowsAsync(cs, $"SELECT CONCAT(Who, ': ', JSON_VALUE([Before], '$.Price'), ' -> ', JSON_VALUE([After], '$.Price')) FROM Audit ORDER BY Id OFFSET {audit} ROWS")).FirstOrDefault()?[0] ?? "nothing";
            var t = (await Db.RowsAsync(cs, $"SELECT CONCAT(Login, ': ', OldPrice, ' -> ', NewPrice) FROM TriggerLog ORDER BY Id OFFSET {log} ROWS")).FirstOrDefault()?[0] ?? "nothing";
            var h = await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM ProductsHistory") > old ? await Db.OneAsync<string>(cs, $"SELECT TOP 1 CONCAT('old price ', Price, ', last changed by ', ChangedBy) FROM ProductsHistory WHERE Id = {id} ORDER BY ValidTo DESC") : "nothing in the history";
            Console.WriteLine($"  {what}\n      columns:     {row}\n      interceptor: {a}\n      trigger:     {t}\n      temporal:    {h}");
        }
    }

    public static async Task AsOfAsync()
    {
        var cs = await Db.FreshAsync("SchemaAsOf"); await Db.RunAsync(cs, $"CREATE TABLE Prices (Id int PRIMARY KEY, Price decimal(10,2) NOT NULL, {Period}) {Versioned("Prices")}"); await Db.RunAsync(cs, "INSERT Prices VALUES (1, 10)");
        await Task.Delay(1000); var start = DateTime.UtcNow; await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var t = (SqlTransaction)await c.BeginTransactionAsync();
        await Task.Delay(1000); var between = DateTime.UtcNow; Console.WriteLine($"  1.0 s  a customer looks at the price: {await Db.OneAsync<decimal>(cs, "SELECT Price FROM Prices WHERE Id = 1")}");
        await Task.Delay(1000); await using (var cmd = new SqlCommand("UPDATE Prices SET Price = 12 WHERE Id = 1", c, t)) await cmd.ExecuteNonQueryAsync(); await Task.Delay(500); await t.CommitAsync(); Console.WriteLine("  2.5 s  a change that began at 0 s is committed: 12");
        foreach (var (what, at) in new[] { ("just before it began", start.AddMilliseconds(-200)), ("when the customer looked", between), ("now", DateTime.UtcNow), ("one hour from now", DateTime.UtcNow.AddHours(1)) })
            Console.WriteLine($"  AS OF {what}: {await Db.OneAsync<decimal>(cs, "SELECT Price FROM Prices FOR SYSTEM_TIME AS OF @at WHERE Id = 1", 30, ("@at", at))}");
        Console.WriteLine("  valid from, seen from the beginning of the change: " + string.Join(", ", (await Db.RowsAsync(cs, "SELECT Price, ValidFrom FROM Prices FOR SYSTEM_TIME ALL ORDER BY ValidFrom")).Select(r => $"{r[0]} at {((DateTime)r[1]! - start).TotalSeconds:0.0} s")));

        await Db.RunAsync(cs, "BEGIN TRAN; UPDATE Prices SET Price = 13 WHERE Id = 1; UPDATE Prices SET Price = 14 WHERE Id = 1; UPDATE Prices SET Price = 15 WHERE Id = 1; COMMIT");
        Console.WriteLine($"  three changes in one transaction: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM Prices FOR SYSTEM_TIME ALL WHERE Id = 1")} versions with FOR SYSTEM_TIME ALL, {await Db.OneAsync<int>(cs, "SELECT (SELECT COUNT(*) FROM PricesHistory) + 1")} in the two tables");
        var n = await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM PricesHistory"); await Db.RunAsync(cs, "UPDATE Prices SET Price = Price WHERE Id = 1"); Console.WriteLine($"  an UPDATE that changes nothing: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM PricesHistory") - n} more row in the history");
    }

    /// <summary>A deleted row can't say who deleted it. Three attempts.</summary>
    public static async Task DeletedAsync()
    {
        var cs = await Db.FreshAsync("SchemaDeleted"); await Db.RunAsync(cs, $"CREATE TABLE Goods (Id int PRIMARY KEY, Name nvarchar(50) NOT NULL, ChangedBy nvarchar(50) NOT NULL, {Period}) {Versioned("Goods")}"); await Db.RunAsync(cs, "INSERT Goods VALUES (1, 'Lamp', 'ada'), (2, 'Lamp', 'ada'), (3, 'Lamp', 'ada')"); await Task.Delay(50);
        await Db.RunAsync(cs, "DELETE Goods WHERE Id = 1");
        await Db.RunAsync(cs, "BEGIN TRAN; UPDATE Goods SET ChangedBy = 'ben' WHERE Id = 2; DELETE Goods WHERE Id = 2; COMMIT");
        await Db.RunAsync(cs, "UPDATE Goods SET ChangedBy = 'ben' WHERE Id = 3"); await Task.Delay(50); await Db.RunAsync(cs, "DELETE Goods WHERE Id = 3");
        foreach (var (id, what) in new[] { (1, "only deleted"), (2, "name first, then deleted, in one transaction"), (3, "the same in two transactions") })
            Console.WriteLine($"  {what}: FOR SYSTEM_TIME ALL says {await WhoAsync($"Goods FOR SYSTEM_TIME ALL WHERE Id = {id}")}; the history table says {await WhoAsync($"GoodsHistory WHERE Id = {id}")}");
        async Task<string> WhoAsync(string from) => string.Join(", ", (await Db.RowsAsync(cs, $"SELECT ChangedBy, ValidFrom, ValidTo FROM {from} ORDER BY ValidFrom, ValidTo")).Select(r => $"{r[0]}{(Equals(r[1], r[2]) ? " (for 0 s)" : "")}"));
    }

    public static async Task ClashAsync()
    {
        var cs = await Db.FreshAsync("SchemaClash"); await Db.RunAsync(cs, $"CREATE TABLE Stock (Id int PRIMARY KEY, Quantity int NOT NULL, {Period}) {Versioned("Stock")}"); await Db.RunAsync(cs, "INSERT Stock SELECT value, 100000 FROM GENERATE_SERIES(1, 10)");
        int fine = 0, failed = 0; string? text = null;
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async worker =>
        {
            var dice = new Random(worker);
            for (var i = 0; i < 250; i++)
            {
                await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var t = (SqlTransaction)await c.BeginTransactionAsync(); await Task.Delay(dice.Next(20));       // some other work first
                try { await using var cmd = new SqlCommand("UPDATE Stock SET Quantity -= 1 WHERE Id = @id", c, t); cmd.Parameters.AddWithValue("@id", dice.Next(1, 11)); await cmd.ExecuteNonQueryAsync(); await t.CommitAsync(); Interlocked.Increment(ref fine); }
                catch (SqlException e) { text ??= $"{e.Number}: {e.First()}"; Interlocked.Increment(ref failed); }
            }
        }));
        Console.WriteLine($"  8 at the same time, 10 products, up to 20 ms of other work before the change: {fine:N0} fine, {failed:N0} failed\n  {text}");
    }

    public static async Task GrowAsync()
    {
        const int products = 100_000, rounds = 20; const string Size = "SELECT ISNULL(SUM(used_page_count) * 8 / 1024.0, 0) FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('";
        var cs = await Db.FreshAsync("SchemaGrow");
        await Db.RunAsync(cs, $"CREATE TABLE Goods (Id int PRIMARY KEY, Name nvarchar(100) NOT NULL, Description nvarchar(600) NOT NULL, Price decimal(10,2) NOT NULL, Quantity int NOT NULL, {Period}) {Versioned("Goods")}; CREATE TABLE GoodsStock (Id int PRIMARY KEY, Quantity int NOT NULL)");
        await Db.RunAsync(cs, $"INSERT Goods SELECT value, CONCAT('Product ', value), CONCAT('No. ', value, ': ', CONVERT(varchar(400), HASHBYTES('SHA2_512', CONVERT(varchar(20), value)), 2), CONVERT(varchar(400), HASHBYTES('SHA2_512', CONCAT('b', value)), 2)), value % 100, 1000 FROM GENERATE_SERIES(1, {products}); INSERT GoodsStock SELECT Id, Quantity FROM Goods");
        async Task TellAsync(string what) => Console.WriteLine($"  {what}: products {await Db.OneAsync<double>(cs, Size + "Goods')"):N0} MB, history {await Db.OneAsync<double>(cs, Size + "GoodsHistory')"):N0} MB with {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM GoodsHistory"):N0} rows, stock on its own {await Db.OneAsync<double>(cs, Size + "GoodsStock')"):N1} MB");
        await TellAsync("at the start"); var t = Stopwatch.StartNew(); for (var i = 0; i < rounds; i++) await Db.RunAsync(cs, "UPDATE Goods SET Quantity -= 1"); await TellAsync($"{rounds} sales of each product, {t.Elapsed.TotalSeconds:0} s");
        t.Restart(); for (var i = 0; i < rounds; i++) await Db.RunAsync(cs, "UPDATE GoodsStock SET Quantity -= 1"); await TellAsync($"the same {rounds} sales in the small table, {t.Elapsed.TotalSeconds:0} s");
        var at = DateTime.UtcNow; await Db.RunAsync(cs, "UPDATE Goods SET Price += 1");
        foreach (var (what, sql) in new[] { ("one product, today", "SELECT Price FROM Goods WHERE Id = 77"), ("one product, as of then", "SELECT Price FROM Goods FOR SYSTEM_TIME AS OF @at WHERE Id = 77"), ("all prices added up, today", "SELECT SUM(Price) FROM Goods"), ("all prices added up, as of then", "SELECT SUM(Price) FROM Goods FOR SYSTEM_TIME AS OF @at") })
        { double best = double.MaxValue; decimal x = 0; for (var i = 0; i < 5; i++) { t.Restart(); x = await Db.OneAsync<decimal>(cs, sql, 60, ("@at", at)); best = Math.Min(best, t.Elapsed.TotalMilliseconds); } Console.WriteLine($"  {what}: {best:0.0} ms ({x:N0})"); }
        await Db.RunAsync(cs, "CREATE INDEX IX_GoodsHistory_Id ON GoodsHistory (Id, ValidTo) INCLUDE (ValidFrom, Price)"); double with = double.MaxValue;
        for (var i = 0; i < 5; i++) { t.Restart(); await Db.OneAsync<decimal>(cs, "SELECT Price FROM Goods FOR SYSTEM_TIME AS OF @at WHERE Id = 77", 60, ("@at", at)); with = Math.Min(with, t.Elapsed.TotalMilliseconds); }
        Console.WriteLine($"  one product, as of then, with an index on the number in the history: {with:0.0} ms");
    }

    public static async Task CostAsync()
    {
        const int changes = 2000; var cs = await Db.FreshAsync("SchemaCost");
        foreach (var (what, table, extra, after) in new[]
        {
            ("nothing is recorded", "Plain", "", ""), ("a trigger writes a line", "Watched", "", "CREATE TRIGGER WatchIt ON Watched AFTER UPDATE AS INSERT WatchedLog SELECT i.Id, d.Price, i.Price, SYSUTCDATETIME() FROM inserted i JOIN deleted d ON d.Id = i.Id"), ("temporal table", "Timed", $", {Period}", "")
        })
        {
            if (table == "Watched") await Db.RunAsync(cs, "CREATE TABLE WatchedLog (Id int, OldPrice decimal(10,2), NewPrice decimal(10,2), At datetime2)");
            await Db.RunAsync(cs, $"CREATE TABLE {table} (Id int PRIMARY KEY, Price decimal(10,2) NOT NULL{extra}) {(extra == "" ? "" : Versioned(table))}"); await Db.RunAsync(cs, $"INSERT {table} (Id, Price) SELECT value, 10 FROM GENERATE_SERIES(1, 10000)"); if (after != "") await Db.RunAsync(cs, after);
            await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand($"UPDATE {table} SET Price += 1 WHERE Id = @id", c); var id = cmd.Parameters.Add("@id", SqlDbType.Int);
            for (var i = 0; i < 300; i++) { id.Value = i % 10000 + 1; await cmd.ExecuteNonQueryAsync(); }
            var t = Stopwatch.StartNew(); for (var i = 0; i < changes; i++) { id.Value = i * 7 % 10000 + 1; await cmd.ExecuteNonQueryAsync(); }
            Console.WriteLine($"  {what}: {t.Elapsed.TotalMilliseconds / changes:0.00} ms for each change");
        }
    }

    public static async Task ForgetAsync()
    {
        var cs = await Db.FreshAsync("SchemaForget"); await Db.RunAsync(cs, $"CREATE TABLE Customers (Id int PRIMARY KEY, Name nvarchar(100) NOT NULL, Street nvarchar(100) NOT NULL, {Period}) {Versioned("Customers")}"); await Db.RunAsync(cs, "INSERT Customers VALUES (7, 'Ada', 'Long Lane 1')"); await Task.Delay(20);
        await Db.RunAsync(cs, "UPDATE Customers SET Street = 'New Street 2' WHERE Id = 7"); await Task.Delay(20); await Db.RunAsync(cs, "DELETE Customers WHERE Id = 7");
        Console.WriteLine($"  deleted. In the table: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM Customers")}, in the history: {string.Join("; ", (await Db.RowsAsync(cs, "SELECT Name, Street FROM CustomersHistory ORDER BY ValidFrom")).Select(r => $"{r[0]}, {r[1]}"))}");
        try { await Db.RunAsync(cs, "DELETE CustomersHistory WHERE Id = 7"); } catch (SqlException e) { Console.WriteLine($"  DELETE CustomersHistory -> {e.Number}: {e.First()}"); }
        await Db.RunAsync(cs, "SET XACT_ABORT ON; BEGIN TRAN; ALTER TABLE Customers SET (SYSTEM_VERSIONING = OFF); EXEC('DELETE CustomersHistory WHERE Id = 7'); ALTER TABLE Customers SET (SYSTEM_VERSIONING = ON (HISTORY_TABLE = dbo.CustomersHistory)); COMMIT");
        Console.WriteLine($"  switched off, deleted, switched on: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM CustomersHistory")} left");
        await Db.RunAsync(cs, "ALTER TABLE Customers SET (SYSTEM_VERSIONING = OFF); ALTER TABLE Customers SET (SYSTEM_VERSIONING = ON)");
        Console.WriteLine("  switched on again without naming the history table: " + string.Join(", ", (await Db.RowsAsync(cs, "SELECT name, temporal_type_desc FROM sys.tables ORDER BY create_date")).Select(r => $"{r[0]} ({r[1]})")));
        await Db.RunAsync(cs, "ALTER TABLE Customers ADD Phone nvarchar(30) NULL"); Console.WriteLine($"  a new column in the table is in the history too: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE c.name = 'Phone'")} tables have it");
    }
}
