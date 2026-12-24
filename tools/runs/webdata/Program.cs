// Runs behind the ASP.NET Core and data animations. Pick one: middleware, captive, calls, nplus1, tracking, lookups, deadlock.
// The data runs need a SQL Server; set UTH_SQL to its connection string (default: localhost,14330 with the sa login).
using System.Data.Common;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

var cs = Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true";
switch (args[0])
{
    case "middleware": await Middleware(); break;
    case "captive": await Captive(); break;
    case "calls": await Calls(); break;
    case "nplus1": NPlusOne(cs); break;
    case "tracking": Tracking(cs); break;
    case "lookups": Lookups(cs); break;
    case "deadlock": await Deadlock(cs); break;
}

// The same five items asked for one at a time, all at once, and in one batch. The endpoint waits 35 ms per call and 6 ms per item.
static async Task Calls()
{
    var b = WebApplication.CreateBuilder();
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:5296");
    await using var app = b.Build();
    var requests = 0;
    app.MapGet("/stock/{sku}", async (string sku) => { Interlocked.Increment(ref requests); await Task.Delay(35 + 6); return sku; });
    app.MapPost("/stock/batch", async (string[] skus) => { Interlocked.Increment(ref requests); await Task.Delay(35 + 6 * skus.Length); return skus; });
    await app.StartAsync();
    using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5296") };
    foreach (var n in new[] { 5, 5, 12 })
    {
        var skus = Enumerable.Range(1, n).Select(i => $"SKU-{i}").ToArray();
        var parts = new List<string>();
        foreach (var (name, run) in new (string, Func<Task>)[]
        {
            ("in turn", async () => { foreach (var s in skus) { await http.GetStringAsync("/stock/" + s); } }),
            ("in parallel", () => Task.WhenAll(skus.Select(s => http.GetStringAsync("/stock/" + s)))),
            ("batched", () => http.PostAsJsonAsync("/stock/batch", skus)),
        })
        {
            requests = 0; var sw = Stopwatch.StartNew(); await run();
            parts.Add($"{name} {sw.ElapsedMilliseconds} ms ({requests} request(s))");
        }
        Console.WriteLine($"{n} items: {string.Join(", ", parts)}");
    }
    await app.StopAsync();
}

static async Task Middleware()
{
    var log = new List<string>();
    var b = WebApplication.CreateBuilder();
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:5291");
    var app = b.Build();
    app.Use(async (ctx, next) => { log.Add("Timing: in"); await next(ctx); log.Add($"Timing: out ({ctx.Response.StatusCode})"); });
    app.Use(async (ctx, next) => { log.Add("Errors: in"); try { await next(ctx); } finally { log.Add("Errors: out"); } });
    app.Use(async (ctx, next) =>
    {
        log.Add("ApiKey: in");
        if (ctx.Request.Headers["X-Api-Key"] != "k1") { ctx.Response.StatusCode = 401; log.Add("ApiKey: no key, 401, next not called"); return; }
        await next(ctx); log.Add("ApiKey: out");
    });
    app.MapGet("/orders", () => { log.Add("Endpoint: GET /orders"); return "ok"; });
    await app.StartAsync();
    using var http = new HttpClient();
    var req = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:5291/orders"); req.Headers.Add("X-Api-Key", "k1");
    Console.WriteLine($"request 1 (with key): {(int)(await http.SendAsync(req)).StatusCode}");
    foreach (var l in log) Console.WriteLine("  " + l);
    log.Clear();
    Console.WriteLine($"request 2 (no key): {(int)(await http.GetAsync("http://127.0.0.1:5291/orders")).StatusCode}");
    foreach (var l in log) Console.WriteLine("  " + l);
    await app.StopAsync();
}

static async Task Captive()
{
    foreach (var validate in new[] { false, true })
    {
        var b = WebApplication.CreateBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls("http://127.0.0.1:5292");
        b.Host.UseDefaultServiceProvider(o => { o.ValidateScopes = validate; o.ValidateOnBuild = validate; });
        b.Services.AddScoped<Cart>();
        b.Services.AddSingleton<PriceCache>();
        WebApplication app;
        try { app = b.Build(); }
        catch (Exception e) { Console.WriteLine($"validation on: Build() threw {e.GetType().Name}: {e.Message.Split('\n')[0]}"); continue; }
        app.MapGet("/", (Cart cart, PriceCache cache) => $"request cart #{cart.Id}, cache holds cart #{cache.Cart.Id}");
        await app.StartAsync();
        using var http = new HttpClient();
        for (var i = 1; i <= 3; i++) Console.WriteLine($"validation off: request {i}: {await http.GetStringAsync("http://127.0.0.1:5292/")}");
        await app.StopAsync();
    }
}

static void NPlusOne(string cs)
{
    using (var db = Shop.Create(cs, lazy: false)) { db.Database.EnsureDeleted(); db.Database.EnsureCreated(); db.Seed(); }
    foreach (var mode in new[] { "lazy", "include", "projection" })
    {
        var counter = new CommandLog();
        using var db = Shop.Create(cs, lazy: mode == "lazy", counter);
        var sw = Stopwatch.StartNew();
        decimal total;
        if (mode == "lazy") total = db.Customers.ToList().Sum(c => c.Orders.Sum(o => o.Total));
        else if (mode == "include") total = db.Customers.Include(c => c.Orders).ToList().Sum(c => c.Orders.Sum(o => o.Total));
        else total = db.Customers.Select(c => new { c.Name, T = c.Orders.Sum(o => o.Total) }).ToList().Sum(x => x.T);
        Console.WriteLine($"{mode}: total {total}, {counter.Commands.Count} queries, {sw.ElapsedMilliseconds} ms");
        foreach (var (sql, ms) in counter.Commands.Take(3)) Console.WriteLine($"    {ms:F1} ms  {Regex.Replace(sql, @"\s+", " ")[..Math.Min(110, Regex.Replace(sql, @"\s+", " ").Length)]}");
    }
}

static void Tracking(string cs)
{
    using (var db = Shop.Create(cs, lazy: false)) { db.Database.EnsureDeleted(); db.Database.EnsureCreated(); db.Seed(); }
    var log = new CommandLog();
    using var ctx = Shop.Create(cs, lazy: false, log);
    ctx.ChangeTracker.AutoDetectChangesEnabled = false;
    var c1 = ctx.Customers.OrderBy(c => c.Id).First();
    var c2 = ctx.Customers.OrderBy(c => c.Id).Skip(1).First();
    void States(string when) => Console.WriteLine($"{when}: " + string.Join(", ", ctx.ChangeTracker.Entries().Select(e => $"{((Customer)e.Entity).Name}={e.State}")));
    States("after loading two customers");
    c1.Name = "Ana Silva";
    States("after c1.Name = \"Ana Silva\" (auto-detect off)");
    ctx.ChangeTracker.DetectChanges();
    var prop = ctx.Entry(c1).Property(c => c.Name);
    States($"after DetectChanges (snapshot \"{prop.OriginalValue}\", current \"{prop.CurrentValue}\")");
    ctx.Customers.Add(new Customer { Name = "New customer" });
    ctx.Customers.Remove(c2);
    States("after Add and Remove");
    log.Commands.Clear();
    ctx.SaveChanges();
    Console.WriteLine($"SaveChanges sent {log.Commands.Count} command(s):");
    foreach (var (sql, _) in log.Commands) Console.WriteLine("    " + Regex.Replace(sql, @"\s+", " "));
    States("after SaveChanges");
}

static void Lookups(string cs)
{
    using var con = new SqlConnection(cs); con.Open();
    void Exec(string sql) { using var c = new SqlCommand(sql, con) { CommandTimeout = 300 }; c.ExecuteNonQuery(); }
    Exec("IF DB_ID('uth_idx') IS NOT NULL BEGIN ALTER DATABASE uth_idx SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE uth_idx; END; CREATE DATABASE uth_idx;");
    con.ChangeDatabase("uth_idx");
    Exec(@"CREATE TABLE Orders (Id int IDENTITY PRIMARY KEY, CustomerId int NOT NULL, CreatedAt datetime2 NOT NULL, Total decimal(10,2) NOT NULL, Notes char(200) NOT NULL);
           WITH n AS (SELECT TOP (200000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b)
           INSERT Orders (CustomerId, CreatedAt, Total, Notes) SELECT (i * 7919) % 10000, DATEADD(second, i * 60, '2025-01-01'), (i % 500) + 0.99, 'x' FROM n;
           CREATE INDEX IX_Orders_CreatedAt ON Orders (CreatedAt);");
    var reads = 0; string? plan = null;
    con.InfoMessage += (_, e) => { var m = Regex.Match(e.Message, @"Table 'Orders'. Scan count \d+, logical reads (\d+)"); if (m.Success) reads += int.Parse(m.Groups[1].Value); };
    Exec("SET STATISTICS IO ON;");
    using (var c = new SqlCommand("SELECT SUM(used_page_count) FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('Orders') AND index_id = 1", con))
        Console.WriteLine($"table: 200,000 rows, {c.ExecuteScalar()} pages in the clustered index");
    foreach (var rows in new[] { 1, 10, 100, 500, 1000, 1200, 1400, 1600, 1800, 2000, 5000, 10000 })
    {
        foreach (var hint in new[] { "", "WITH (INDEX(IX_Orders_CreatedAt))", "WITH (INDEX(1))" })
        {
            reads = 0;
            var sql = $"SELECT SUM(Total) FROM Orders {hint} WHERE CreatedAt >= '2025-01-01T00:01:00' AND CreatedAt < DATEADD(minute, {rows + 1}, CAST('2025-01-01' AS datetime2))";
            using (var c = new SqlCommand(sql, con)) c.ExecuteScalar();
            var r = reads;
            if (hint == "")
            {
                Exec("SET STATISTICS IO OFF;"); Exec("SET SHOWPLAN_TEXT ON;");
                using (var c = new SqlCommand(sql, con)) using (var rd = c.ExecuteReader()) { var sb = new List<string>(); do while (rd.Read()) sb.Add(rd.GetString(0)); while (rd.NextResult()); plan = sb.Any(s => s.Contains("LOOKUP")) ? "seek + key lookups" : sb.Any(s => s.Contains("Clustered Index Scan")) ? "clustered scan" : "other"; }
                Exec("SET SHOWPLAN_TEXT OFF;"); Exec("SET STATISTICS IO ON;");
                Console.Write($"rows {rows,6}: optimizer chose {plan,-18} {r,5} reads");
            }
            else Console.Write(hint.Contains("IX_") ? $" | forced seek+lookups {r,6}" : $" | forced scan {r,5}");
        }
        Console.WriteLine();
    }
    Exec("CREATE INDEX IX_Orders_CreatedAt_Total ON Orders (CreatedAt) INCLUDE (Total);");
    foreach (var rows in new[] { 1, 100, 1000, 5000, 10000 })
    {
        reads = 0;
        using (var c = new SqlCommand($"SELECT SUM(Total) FROM Orders WITH (INDEX(IX_Orders_CreatedAt_Total)) WHERE CreatedAt >= '2025-01-01T00:01:00' AND CreatedAt < DATEADD(minute, {rows + 1}, CAST('2025-01-01' AS datetime2))", con)) c.ExecuteScalar();
        Console.WriteLine($"covering index, rows {rows,6}: {reads} reads");
    }
}

static async Task Deadlock(string cs)
{
    await using (var con = new SqlConnection(cs))
    {
        await con.OpenAsync();
        await new SqlCommand("IF DB_ID('uth_dl') IS NULL CREATE DATABASE uth_dl;", con).ExecuteNonQueryAsync();
        con.ChangeDatabase("uth_dl");
        await new SqlCommand("DROP TABLE IF EXISTS Accounts; CREATE TABLE Accounts (Id int PRIMARY KEY, Balance int NOT NULL); INSERT Accounts VALUES (1, 500), (2, 400);", con).ExecuteNonQueryAsync();
    }
    var sw = Stopwatch.StartNew();
    var log = new List<string>();
    void Log(string s) { lock (log) log.Add($"{sw.ElapsedMilliseconds,5} ms  {s}"); }
    var gate = new Barrier(2);
    async Task Transfer(string name, int first, int second)
    {
        await using var con = new SqlConnection(cs + ";Database=uth_dl");
        await con.OpenAsync();
        await using var tx = (SqlTransaction)await con.BeginTransactionAsync();
        try
        {
            await new SqlCommand($"UPDATE Accounts SET Balance = Balance - 50 WHERE Id = {first}", con, tx).ExecuteNonQueryAsync();
            Log($"{name}: locked account {first}");
            gate.SignalAndWait();
            Log($"{name}: wants account {second}");
            await new SqlCommand($"UPDATE Accounts SET Balance = Balance + 50 WHERE Id = {second}", con, tx).ExecuteNonQueryAsync();
            await tx.CommitAsync();
            Log($"{name}: got account {second}, committed");
        }
        catch (SqlException e) { Log($"{name}: error {e.Number}: {e.Message.Split('.')[0]}"); }
    }
    await Task.WhenAll(Task.Run(() => Transfer("T1", 1, 2)), Task.Run(() => Transfer("T2", 2, 1)));
    foreach (var l in log) Console.WriteLine(l);
    await using var c2 = new SqlConnection(cs + ";Database=uth_dl"); await c2.OpenAsync();
    await using var rd = await new SqlCommand("SELECT Id, Balance FROM Accounts ORDER BY Id", c2).ExecuteReaderAsync();
    while (await rd.ReadAsync()) Console.WriteLine($"account {rd.GetInt32(0)}: {rd.GetInt32(1)}");
}

class Cart { static int _n; public int Id { get; } = Interlocked.Increment(ref _n); }
class PriceCache(Cart cart) { public Cart Cart { get; } = cart; }

public class Customer { public int Id { get; set; } public string Name { get; set; } = ""; public virtual List<Order> Orders { get; set; } = []; }
public class Order { public int Id { get; set; } public int CustomerId { get; set; } public decimal Total { get; set; } }

class Shop(DbContextOptions<Shop> o) : DbContext(o)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder m) => m.Entity<Order>().Property(x => x.Total).HasPrecision(10, 2);
    public static Shop Create(string cs, bool lazy, CommandLog? log = null)
    {
        var b = new DbContextOptionsBuilder<Shop>().UseSqlServer(cs + ";Database=uth_shop");
        if (lazy) b.UseLazyLoadingProxies();
        if (log != null) b.AddInterceptors(log);
        return new Shop(b.Options);
    }
    public void Seed()
    {
        string[] names = ["Ana", "Ben", "Chen", "Dara", "Eli", "Fay", "Gus", "Hana", "Ivo", "Jun"];
        for (var i = 0; i < 10; i++)
            Customers.Add(new Customer { Name = names[i], Orders = [.. Enumerable.Range(1, 5).Select(k => new Order { Total = 10 * (i + 1) + k })] });
        SaveChanges();
    }
}

class CommandLog : DbCommandInterceptor
{
    public List<(string Sql, double Ms)> Commands { get; } = [];
    public override DbDataReader ReaderExecuted(DbCommand c, CommandExecutedEventData e, DbDataReader r) { Commands.Add((c.CommandText, e.Duration.TotalMilliseconds)); return r; }
    public override int NonQueryExecuted(DbCommand c, CommandExecutedEventData e, int r) { Commands.Add((c.CommandText, e.Duration.TotalMilliseconds)); return r; }
    public override object? ScalarExecuted(DbCommand c, CommandExecutedEventData e, object? r) { Commands.Add((c.CommandText, e.Duration.TotalMilliseconds)); return r; }
}
