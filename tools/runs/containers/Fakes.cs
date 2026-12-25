using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Testcontainers.PostgreSql;

namespace Containers;

public static class Fakes
{
    /// <summary>One kind of database. Each case gets an empty one.</summary>
    sealed class Kind(string name, Func<string, Action<DbContextOptionsBuilder>> use)
    {
        public string Name => name;
        public async Task<string> TryAsync(int n, Func<Func<ShopDb>, Func<SeatDb>, Task<string>> run)
        {
            var place = use($"uth_fake_{n}"); var shop = new DbContextOptionsBuilder<ShopDb>(); place(shop); var seats = new DbContextOptionsBuilder<SeatDb>(); use($"uth_seat_{n}")(seats);
            ShopDb Shop() => new(shop.Options); SeatDb Seats() => new(seats.Options);
            await using (var db = Shop()) { await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); }
            await using (var db = Seats()) { await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); }
            try { return await run(Shop, Seats); }
            catch (Exception e) { var inner = e.GetBaseException(); return $"{e.GetType().Name}: {(inner is SqlException s ? $"[{s.Number}] " : "")}{inner.Message.ReplaceLineEndings(" ")}"; }
            finally { await using (var db = Shop()) await db.Database.EnsureDeletedAsync(); await using (var db = Seats()) await db.Database.EnsureDeletedAsync(); }
        }
    }

    static string Clean(string s) => s.Trim().ToLowerInvariant();

    static readonly (string What, Func<Func<ShopDb>, Func<SeatDb>, Task<string>> Run)[] Cases =
    [
        ("the same SKU twice", async (shop, _) => { await using var db = shop(); db.AddRange(new Product { Name = "Lamp", Sku = "A-1" }, new Product { Name = "Vase", Sku = "A-1" }); await db.SaveChangesAsync(); return $"{await db.Products.CountAsync()} rows"; }),
        ("an order for a customer who doesn't exist", async (shop, _) => { await using var db = shop(); db.Add(new Order { CustomerId = 999 }); await db.SaveChangesAsync(); return $"{await db.Orders.CountAsync()} row"; }),
        ("a name with 30 characters in a column for 20", async (shop, _) => { await using var db = shop(); db.Add(new Product { Name = new string('x', 30), Sku = "A-1" }); await db.SaveChangesAsync(); return "saved"; }),
        ("0.125 in a decimal(10,2)", async (shop, _) => { await using (var db = shop()) { db.Add(new Product { Name = "Screw", Sku = "A-1", Price = 0.125m }); await db.SaveChangesAsync(); } await using var again = shop(); return (await again.Products.Select(p => p.Price).SingleAsync()).ToString(System.Globalization.CultureInfo.InvariantCulture); }),
        ("saved as ada@…, looked for as ADA@…", async (shop, _) => { await using var db = shop(); db.Add(new Customer { Email = "ada@shop.example" }); await db.SaveChangesAsync(); return $"{await db.Customers.CountAsync(c => c.Email == "ADA@SHOP.EXAMPLE")} found"; }),
        ("a method of our own in the query", async (shop, _) => { await using var db = shop(); db.Add(new Product { Name = "Lamp ", Sku = "A-1" }); await db.SaveChangesAsync(); return $"{await db.Products.Where(p => Clean(p.Name) == "lamp").CountAsync()} found"; }),
        ("save, then roll back", async (shop, _) => { await using (var db = shop()) { await using var t = await db.Database.BeginTransactionAsync(); db.Add(new Product { Name = "Lamp", Sku = "A-1" }); await db.SaveChangesAsync(); await t.RollbackAsync(); } await using var again = shop(); return $"{await again.Products.CountAsync()} rows"; }),
        ("two people change the same row", async (_, seats) =>
        {
            await using (var db = seats()) { db.Add(new Seat { Name = "free" }); await db.SaveChangesAsync(); }
            await using var a = seats(); await using var b = seats(); var one = await a.Seats.SingleAsync(); var two = await b.Seats.SingleAsync(); one.Name = "Ada"; await a.SaveChangesAsync(); two.Name = "Omar"; await b.SaveChangesAsync(); return "the second one wins";
        }),
        ("delete a customer who has orders", async (shop, _) => { int id; await using (var db = shop()) { var c = new Customer { Email = "ada@shop.example" }; db.Add(new Order { Customer = c }); await db.SaveChangesAsync(); id = c.Id; } await using (var db = shop()) { db.Remove(await db.Customers.SingleAsync(c => c.Id == id)); await db.SaveChangesAsync(); } await using var again = shop(); return $"{await again.Customers.CountAsync()} customers, {await again.Orders.CountAsync()} order"; }),
        ("SQL written by hand: SELECT TOP 1", async (shop, _) => { await using var db = shop(); db.AddRange(new Product { Name = "Lamp", Sku = "A-1", Price = 5 }, new Product { Name = "Vase", Sku = "A-2", Price = 9 }); await db.SaveChangesAsync(); return (await db.Products.FromSqlRaw("SELECT TOP 1 * FROM Products ORDER BY Price DESC").AsNoTracking().ToListAsync()).Single().Name; }),
        ("two transactions wait for each other", async (shop, _) =>
        {
            await using (var db = shop()) { db.AddRange(new Product { Name = "Lamp", Sku = "A-1" }, new Product { Name = "Vase", Sku = "A-2" }); await db.SaveChangesAsync(); }
            await using var a = shop(); await using var b = shop(); await using var ta = await a.Database.BeginTransactionAsync(); await using var tb = await b.Database.BeginTransactionAsync();
            async Task Change(ShopDb db, string sku) { var p = await db.Products.SingleAsync(x => x.Sku == sku); p.Price++; await db.SaveChangesAsync(); }
            await Change(a, "A-1"); await Change(b, "A-2"); var first = Change(a, "A-2"); await Task.Delay(300); var second = Change(b, "A-1"); await Task.WhenAll(first, second); return "both done";
        }),
        ("sort the orders by date", async (shop, _) => { await using var db = shop(); var c = new Customer { Email = "ada@shop.example" }; db.AddRange(new Order { Customer = c, At = DateTimeOffset.UtcNow }, new Order { Customer = c, At = DateTimeOffset.UtcNow.AddDays(-1) }); await db.SaveChangesAsync(); return $"{(await db.Orders.OrderBy(x => x.At).ToListAsync()).Count} rows"; }),
        ("add up the orders", async (shop, _) => { await using var db = shop(); var c = new Customer { Email = "ada@shop.example" }; db.AddRange(new Order { Customer = c, Total = 1.10m }, new Order { Customer = c, Total = 2.20m }); await db.SaveChangesAsync(); return (await db.Orders.SumAsync(x => x.Total)).ToString(System.Globalization.CultureInfo.InvariantCulture); }),
    ];

    public static async Task RunAsync()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:18-alpine").Build(); await postgres.StartAsync(); var open = new Dictionary<string, SqliteConnection>();
        SqliteConnection Lite(string name) { if (!open.TryGetValue(name, out var c)) { c = new SqliteConnection("Data Source=:memory:"); c.Open(); open[name] = c; } return c; }
        Kind[] kinds =
        [
            new("InMemory", name => o => o.UseInMemoryDatabase(name).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))),
            new("SQLite", name => o => o.UseSqlite(Lite(name))),
            new("PostgreSQL", name => o => o.UseNpgsql(new Npgsql.NpgsqlConnectionStringBuilder(postgres.GetConnectionString()) { Database = name }.ConnectionString)),
            new("SQL Server", name => o => o.UseSqlServer(ShopDb.At(name))),
        ];
        for (var i = 0; i < Cases.Length; i++)
        {
            Console.WriteLine($"  {i + 1}. {Cases[i].What}"); var said = new List<string>();
            foreach (var k in kinds) said.Add(await k.TryAsync(i, Cases[i].Run));
            for (var n = 0; n < kinds.Length; n++) Console.WriteLine($"      {kinds[n].Name,-11}{(n == 3 ? "production" : Same(said[n], said[3]) ? "same" : said[n].Contains("Exception") ? said[3].Contains("Exception") ? "fails too" : "RED, but fine" : said[3].Contains("Exception") ? "GREEN, but broken" : "GREEN, but different"),-22}{said[n][..Math.Min(said[n].Length, 150)]}");
        }
        static bool Same(string a, string b) => a == b;
    }
}
