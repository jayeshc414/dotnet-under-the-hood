using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Respawn;

namespace Containers;

/// <summary>48 small tests in 6 classes, like xUnit runs them: the classes at the same time, the tests of a class one after the other.</summary>
public static class Plans
{
    const int Classes = 6, Each = 8;

    /// <summary>One test: put a customer with three orders in, let the “app” work, look at the result.</summary>
    static async Task<bool> TestAsync(ShopDb db, string who, bool alone)
    {
        var c = new Customer { Email = who }; db.AddRange(Enumerable.Range(1, 3).Select(i => new Order { Customer = c, Total = i, At = DateTimeOffset.UtcNow })); await db.SaveChangesAsync();
        await Task.Delay(40); db.ChangeTracker.Clear();                                                                       // the app does something
        if (alone) return await db.Orders.CountAsync() == 3 && await db.Orders.SumAsync(o => o.Total) == 6;                   // “there are exactly three orders”
        return await db.Orders.CountAsync(o => o.Customer!.Email == who) == 3 && await db.Orders.Where(o => o.Customer!.Email == who).SumAsync(o => o.Total) == 6;    // “Nora has exactly three orders”
    }

    static async Task<Respawner> CleanerAsync(string name) { await using var c = new SqlConnection(ShopDb.At(name)); await c.OpenAsync(); return await Respawner.CreateAsync(c); }
    static async Task CleanAsync(Respawner r, string name) { await using var c = new SqlConnection(ShopDb.At(name)); await c.OpenAsync(); await r.ResetAsync(c); }
    static async Task BuildAsync(string name) { await using var db = ShopDb.Sql(name, Reset.Tables); await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); }

    public static async Task RunAsync()
    {
        async Task Plan(string what, Func<Task<int>> run) { var t = Stopwatch.StartNew(); var red = await run(); Console.WriteLine($"  {what}: {t.Elapsed.TotalSeconds:0.0} s, {red} of {Classes * Each} red"); }
        async Task<int> Count(bool parallel, Func<int, int, Task<bool>> test)
        {
            var red = 0; async Task Class(int c) { for (var i = 0; i < Each; i++) { bool ok; try { ok = await test(c, i); } catch { ok = false; } if (!ok) Interlocked.Increment(ref red); } }
            if (parallel) await Task.WhenAll(Enumerable.Range(0, Classes).Select(Class)); else for (var c = 0; c < Classes; c++) await Class(c); return red;
        }
        await BuildAsync("uth_warm");
        await Plan("a new database for each test, one after the other", () => Count(false, async (c, i) => { await BuildAsync("uth_one"); await using var db = ShopDb.Sql("uth_one", Reset.Tables); return await TestAsync(db, "ada@shop.example", true); }));
        await Plan("one database, Respawn, one after the other", async () => { await BuildAsync("uth_one"); var r = await CleanerAsync("uth_one"); return await Count(false, async (c, i) => { await CleanAsync(r, "uth_one"); await using var db = ShopDb.Sql("uth_one", Reset.Tables); return await TestAsync(db, "ada@shop.example", true); }); });
        await Plan("one database, Respawn, the classes in parallel", async () => { await BuildAsync("uth_one"); var r = await CleanerAsync("uth_one"); return await Count(true, async (c, i) => { await CleanAsync(r, "uth_one"); await using var db = ShopDb.Sql("uth_one", Reset.Tables); return await TestAsync(db, "ada@shop.example", true); }); });
        await Plan("a database for each class, Respawn, in parallel", async () => { var all = new Respawner[Classes]; await Task.WhenAll(Enumerable.Range(0, Classes).Select(async c => { await BuildAsync($"uth_class{c}"); all[c] = await CleanerAsync($"uth_class{c}"); })); return await Count(true, async (c, i) => { await CleanAsync(all[c], $"uth_class{c}"); await using var db = ShopDb.Sql($"uth_class{c}", Reset.Tables); return await TestAsync(db, "ada@shop.example", true); }); });
        await Plan("one database, own data, never cleaned, in parallel", async () => { await BuildAsync("uth_one"); return await Count(true, async (c, i) => { await using var db = ShopDb.Sql("uth_one", Reset.Tables); return await TestAsync(db, $"{Guid.NewGuid():n}@shop.example", false); }); });
        foreach (var name in new[] { "uth_warm", "uth_one" }.Concat(Enumerable.Range(0, Classes).Select(c => $"uth_class{c}"))) { await using var db = ShopDb.Sql(name, Reset.Tables); await db.Database.EnsureDeletedAsync(); }
    }
}
