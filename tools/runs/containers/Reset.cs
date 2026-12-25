using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;

namespace Containers;

/// <summary>A shop with 33 tables, and 20 rows in each of the 30 small ones. How do you get back to the beginning?</summary>
public static class Reset
{
    public const int Tables = 30;
    public static async Task FillAsync(ShopDb db, int rows = 20)
    {
        for (var i = 0; i < Tables; i++) for (var k = 0; k < rows; k++) db.Set<Dictionary<string, object>>($"Table{i:00}").Add(new() { ["Name"] = $"row {k}" });
        db.Add(new Order { Customer = new Customer { Email = "ada@shop.example" }, Total = 10 }); await db.SaveChangesAsync();
    }

    public static async Task RunAsync()
    {
        const string name = "uth_reset"; await using (var db = ShopDb.Sql(name, Tables)) { await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); }
        async Task<int> RowsAsync() { await using var db = ShopDb.Sql(name, Tables); return await db.Orders.CountAsync() + await db.Set<Dictionary<string, object>>("Table07").CountAsync(); }
        async Task Measure(string what, int times, Func<Task> reset, bool fill = true)
        {
            var all = new List<double>(); var left = 0;
            for (var i = 0; i < times + 1; i++) { if (fill) { await using var db = ShopDb.Sql(name, Tables); await FillAsync(db); } var t = Stopwatch.StartNew(); await reset(); if (i > 0) all.Add(t.Elapsed.TotalMilliseconds); left += await RowsAsync(); }
            all.Sort(); Console.WriteLine($"  {what}: {all[all.Count / 2]:0} ms ({all[0]:0} to {all[^1]:0}){(left > 0 ? $"  LEFT {left} rows" : "")}");
        }
        await Measure("SQL Server, throw the database away and build it again", 5, async () => { await using var db = ShopDb.Sql(name, Tables); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); });

        Respawner respawner; await using (var c = new SqlConnection(ShopDb.At(name))) { await c.OpenAsync(); var t = Stopwatch.StartNew(); respawner = await Respawner.CreateAsync(c); Console.WriteLine($"  Respawn looks at the tables once: {t.ElapsedMilliseconds} ms"); }
        await Measure("SQL Server, Respawn", 15, async () => { await using var c = new SqlConnection(ShopDb.At(name)); await c.OpenAsync(); await respawner.ResetAsync(c); });

        await ShopDb.DoAsync(name, $"DELETE FROM Orders; DELETE FROM Customers;"); var folder = "/var/opt/mssql/data";
        await ShopDb.DoAsync("master", $"IF DB_ID('{name}_shot') IS NOT NULL DROP DATABASE {name}_shot; CREATE DATABASE {name}_shot ON (NAME = {name}, FILENAME = '{folder}/{name}.ss') AS SNAPSHOT OF {name}");
        await Measure("SQL Server, back to a snapshot", 10, async () => { SqlConnection.ClearAllPools(); await ShopDb.DoAsync("master", $"ALTER DATABASE {name} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE {name} FROM DATABASE_SNAPSHOT = '{name}_shot'; ALTER DATABASE {name} SET MULTI_USER;"); });
        await ShopDb.DoAsync("master", $"DROP DATABASE {name}_shot");

        // the test in a transaction that is never completed
        var undo = new List<double>(); for (var i = 0; i < 16; i++) { await using var db = ShopDb.Sql(name, Tables); await using var tx = await db.Database.BeginTransactionAsync(); await FillAsync(db); var t = Stopwatch.StartNew(); await tx.RollbackAsync(); if (i > 0) undo.Add(t.Elapsed.TotalMilliseconds); }
        undo.Sort(); Console.WriteLine($"  SQL Server, roll the transaction back: {undo[undo.Count / 2]:0.0} ms, left {await RowsAsync()} rows");
        await using (var db = ShopDb.Sql(name, Tables))
        {
            await using var tx = await db.Database.BeginTransactionAsync(); db.Add(new Product { Name = "Lamp", Sku = "A-1" }); await db.SaveChangesAsync();
            try { await using var inner = await db.Database.BeginTransactionAsync(); Console.WriteLine("  … and the code begins a transaction of its own: works"); } catch (Exception e) { Console.WriteLine($"  … and the code begins a transaction of its own: {e.GetType().Name}: {e.Message}"); }
            await using var other = ShopDb.Sql(name, Tables); other.Database.SetCommandTimeout(2);
            try { Console.WriteLine($"  … and a second connection asks for the products: {await other.Products.CountAsync()}"); } catch (Exception e) { Console.WriteLine($"  … and a second connection asks for the products: {e.GetBaseException().Message.ReplaceLineEndings(" ")[..90]}"); }
        }
        await using (var db = ShopDb.Sql(name, Tables)) await db.Database.EnsureDeletedAsync();

        await using var pg = new PostgreSqlBuilder(Start.PostgresImage).Build(); await pg.StartAsync(); string At(string d) => new NpgsqlConnectionStringBuilder(pg.GetConnectionString()) { Database = d }.ConnectionString;
        ShopDb Pg(string d) => new(new DbContextOptionsBuilder<ShopDb>().UseNpgsql(At(d)).ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, ShopDb.BySize>().Options, Tables);
        async Task Do(string sql) { await using var c = new NpgsqlConnection(At("postgres")); await c.OpenAsync(); await using var k = new NpgsqlCommand(sql, c); await k.ExecuteNonQueryAsync(); }
        var build = Stopwatch.StartNew(); await using (var db = Pg("template_shop")) await db.Database.EnsureCreatedAsync(); Console.WriteLine($"  PostgreSQL, build the pattern once: {build.ElapsedMilliseconds} ms"); NpgsqlConnection.ClearAllPools();
        var copies = new List<double>(); for (var i = 0; i < 16; i++) { var t = Stopwatch.StartNew(); await Do($"CREATE DATABASE test_{i} TEMPLATE template_shop"); if (i > 0) copies.Add(t.Elapsed.TotalMilliseconds); await using (var db = Pg($"test_{i}")) await FillAsync(db); NpgsqlConnection.ClearAllPools(); await Do($"DROP DATABASE test_{i}"); }
        copies.Sort(); Console.WriteLine($"  PostgreSQL, a copy of the pattern for each test: {copies[copies.Count / 2]:0} ms ({copies[0]:0} to {copies[^1]:0})");
        await using (var db = Pg("resp")) await db.Database.EnsureCreatedAsync(); Respawner two; await using (var c = new NpgsqlConnection(At("resp"))) { await c.OpenAsync(); two = await Respawner.CreateAsync(c, new RespawnerOptions { DbAdapter = DbAdapter.Postgres }); }
        var clean = new List<double>(); for (var i = 0; i < 16; i++) { await using (var db = Pg("resp")) await FillAsync(db); var t = Stopwatch.StartNew(); await using var c = new NpgsqlConnection(At("resp")); await c.OpenAsync(); await two.ResetAsync(c); if (i > 0) clean.Add(t.Elapsed.TotalMilliseconds); }
        clean.Sort(); Console.WriteLine($"  PostgreSQL, Respawn: {clean[clean.Count / 2]:0} ms");
    }
}
