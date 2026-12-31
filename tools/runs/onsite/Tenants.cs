using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

/// <summary>Forty customers in one table. Ten ways to read their orders: who gets whose? First with a filter in EF Core only, then with a rule in the database, too.</summary>
static class Tenants
{
    public sealed class Order { public int Id { get; set; } public int TenantId { get; set; } public string Buyer { get; set; } = ""; public decimal Total { get; set; } public DateTime PlacedAt { get; set; } public bool Deleted { get; set; } }
    public sealed class Who { public int Id { get; set; } }

    /// <summary>The usual way: a filter for the tenant and one for deleted rows, each with a name (EF Core 10).</summary>
    public sealed class Shop(DbContextOptions<Shop> o, Who who) : DbContext(o)
    {
        public DbSet<Order> Orders => Set<Order>();
        protected override void OnModelCreating(ModelBuilder m) => m.Entity<Order>(e => { e.ToTable("Orders"); e.Property(x => x.Total).HasPrecision(10, 2); e.HasQueryFilter("tenant", x => x.TenantId == who.Id); e.HasQueryFilter("deleted", x => !x.Deleted); });
    }
    /// <summary>From a pool: the context lives on, and so does what its constructor was told.</summary>
    public sealed class Pooled(DbContextOptions<Pooled> o) : DbContext(o)
    {
        int tenant = Current.Value; public static readonly AsyncLocal<int> Current = new();
        protected override void OnModelCreating(ModelBuilder m) => m.Entity<Order>(e => { e.ToTable("Orders"); e.Property(x => x.Total).HasPrecision(10, 2); e.HasQueryFilter("tenant", x => x.TenantId == tenant); });
    }
    /// <summary>Tells the database who's asking, each time a connection is taken from the pool.</summary>
    sealed class SaysWho(Func<int> who) : DbConnectionInterceptor
    {
        const string Sql = "EXEC sp_set_session_context N'tenant', @t, @read_only = 1";
        public override void ConnectionOpened(DbConnection c, ConnectionEndEventData d) { using var q = Command(c); q.ExecuteNonQuery(); }
        public override async Task ConnectionOpenedAsync(DbConnection c, ConnectionEndEventData d, CancellationToken stop = default) { await using var q = Command(c); await q.ExecuteNonQueryAsync(stop); }
        DbCommand Command(DbConnection c) { var q = c.CreateCommand(); q.CommandText = Sql; var p = q.CreateParameter(); p.ParameterName = "@t"; p.Value = who(); q.Parameters.Add(p); return q; }
    }

    static readonly string Server = Environment.GetEnvironmentVariable("SQL") ?? ""; static string To(string db, string more = "") => $"{Server};TrustServerCertificate=True;Database={db}{more}";
    static async Task<T> One<T>(string db, string sql, int timeout = 600) { await using var c = new SqlConnection(To(db)); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = timeout }; var r = await q.ExecuteScalarAsync(); return r is null or DBNull ? default! : (T)Convert.ChangeType(r, typeof(T)); }
    static Task Do(string db, string sql) => One<string>(db, sql);

    public static async Task Run()
    {
        var w = Stopwatch.StartNew(); await Do("master", "IF DB_ID('portal_all') IS NOT NULL BEGIN ALTER DATABASE portal_all SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE portal_all; END; CREATE DATABASE portal_all; ALTER DATABASE portal_all SET RECOVERY SIMPLE;");
        await Do("portal_all", """
            CREATE TABLE Orders (Id int IDENTITY PRIMARY KEY, TenantId int NOT NULL, Buyer nvarchar(60) NOT NULL, Total decimal(10,2) NOT NULL, PlacedAt datetime2(0) NOT NULL, Deleted bit NOT NULL);
            INSERT Orders WITH (TABLOCK) (TenantId, Buyer, Total, PlacedAt, Deleted)
            SELECT CASE WHEN n % 5 < 2 THEN 1 ELSE 2 + n % 39 END, CONCAT('Buyer ', n % 997), (n * 7919 % 500000) / 100.0, DATEADD(second, n * 31, '2026-01-01'), CASE WHEN n % 97 = 0 THEN 1 ELSE 0 END FROM (SELECT TOP (1000000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) n FROM sys.all_columns a CROSS JOIN sys.all_columns b) t;
            CREATE INDEX IX_Orders_Tenant_PlacedAt ON Orders (TenantId, PlacedAt DESC) INCLUDE (Buyer, Total, Deleted);
            """);
        Console.WriteLine($"1,000,000 orders of 40 customers in {w.Elapsed.TotalSeconds:0.0} s; customer 1 has {await One<int>("portal_all", "SELECT COUNT(*) FROM Orders WHERE TenantId = 1"):N0}, customer 7 has {await One<int>("portal_all", "SELECT COUNT(*) FROM Orders WHERE TenantId = 7"):N0}");
        await Ways("with a filter in EF Core", rule: false);
        await Do("portal_all", "CREATE FUNCTION dbo.OnlyMine(@TenantId int) RETURNS TABLE WITH SCHEMABINDING AS RETURN SELECT 1 AS ok WHERE @TenantId = CAST(SESSION_CONTEXT(N'tenant') AS int);");
        await Do("portal_all", "CREATE SECURITY POLICY dbo.EachTheirOwn ADD FILTER PREDICATE dbo.OnlyMine(TenantId) ON dbo.Orders, ADD BLOCK PREDICATE dbo.OnlyMine(TenantId) ON dbo.Orders AFTER INSERT WITH (STATE = ON);");
        await Ways("and with a rule in the database", rule: true); await Pool(); await Cost();
    }

    static async Task Ways(string title, bool rule)
    {
        var who = new Who { Id = 7 }; Pooled.Current.Value = 7; var o = new DbContextOptionsBuilder<Shop>().UseSqlServer(To("portal_all")); var po = new DbContextOptionsBuilder<Pooled>().UseSqlServer(To("portal_all"));
        if (rule) { o.AddInterceptors(new SaysWho(() => who.Id)); po.AddInterceptors(new SaysWho(() => Pooled.Current.Value)); }
        Shop New() => new(o.Options, who); var foreign = await Foreign(); Console.WriteLine($"\n{title}: customer 7 asks, and gets this many rows of somebody else");
        async Task<int> Foreign() { await using var c = new SqlConnection(To("portal_all")); await c.OpenAsync(); await using var q = new SqlCommand($"{(rule ? "EXEC sp_set_session_context N'tenant', 3; " : "")}SELECT TOP 1 Id FROM Orders WHERE TenantId = 3 AND Deleted = 0", c); return (int)(await q.ExecuteScalarAsync())!; }
        void Say(string way, int mine, int others) => Console.WriteLine($"   {way,-62}{others,10:N0}   (own: {mine:N0})");
        async Task Way(string name, Func<Shop, Task<List<int>>> read) { await using var db = New(); var t = await read(db); Say(name, t.Count(x => x == 7), t.Count(x => x != 7)); }

        await Way("db.Orders", db => db.Orders.Select(x => x.TenantId).ToListAsync());
        await Way("somebody else's number in the address", db => db.Orders.Where(x => x.Id == foreign).Select(x => x.TenantId).ToListAsync());
        await Way("FromSql(\"SELECT * FROM Orders\")", db => db.Orders.FromSql($"SELECT * FROM Orders").Select(x => x.TenantId).ToListAsync());
        await Way("IgnoreQueryFilters([\"deleted\"]), to see deleted ones", db => db.Orders.IgnoreQueryFilters(["deleted"]).Select(x => x.TenantId).ToListAsync());
        await Way("IgnoreQueryFilters(), to see deleted ones", db => db.Orders.IgnoreQueryFilters().Select(x => x.TenantId).ToListAsync());
        await Way("Database.SqlQuery, for a report", db => db.Database.SqlQuery<int>($"SELECT TenantId AS Value FROM Orders").ToListAsync());
        { await using var c = new SqlConnection(To("portal_all")); await c.OpenAsync(); await using var q = new SqlCommand("SELECT TenantId FROM Orders", c); await using var r = await q.ExecuteReaderAsync(); var t = new List<int>(); while (await r.ReadAsync()) { t.Add(r.GetInt32(0)); } Say("a connection of its own, or Dapper", t.Count(x => x == 7), t.Count(x => x != 7)); }
        { var cache = new MemoryCache(new MemoryCacheOptions()); async Task<List<int>> Latest(int tenant) { who.Id = tenant; await using var db = New(); return (await cache.GetOrCreateAsync("latest orders", _ => db.Orders.OrderByDescending(x => x.PlacedAt).Take(20).Select(x => x.TenantId).ToListAsync()))!; } await Latest(3); var t = await Latest(7); Say("a cache with the key \"latest orders\"", t.Count(x => x == 7), t.Count(x => x != 7)); }
        { var pool = new Microsoft.EntityFrameworkCore.Infrastructure.PooledDbContextFactory<Pooled>(po.Options); Pooled.Current.Value = 3; await using (var first = await pool.CreateDbContextAsync()) { await first.Set<Order>().Take(1).ToListAsync(); } Pooled.Current.Value = 7; await using var db = await pool.CreateDbContextAsync(); var t = await db.Set<Order>().Select(x => x.TenantId).ToListAsync(); Say("a context from the pool that knows its customer", t.Count(x => x == 7), t.Count(x => x != 7)); }
        { who.Id = 0; await using var db = New(); var t = await db.Orders.Select(x => x.TenantId).ToListAsync(); Say("a job at night that nobody has told who it's for", t.Count(x => x == 7), t.Count(x => x != 7)); who.Id = 7; }
    }

    static async Task Pool()
    {
        await using var c = new SqlConnection(To("portal_all", ";Max Pool Size=1;Application Name=pool")); await c.OpenAsync(); async Task<string> Ask(string sql) { await using var q = new SqlCommand(sql, c); return (await q.ExecuteScalarAsync())?.ToString() ?? "NULL"; }
        await Ask("EXEC sp_set_session_context N'tenant', 3"); var a = await Ask("SELECT CONCAT('connection ', @@SPID, ', tenant ', CAST(SESSION_CONTEXT(N'tenant') AS int))"); await c.CloseAsync(); await c.OpenAsync(); var b = await Ask("SELECT CONCAT('connection ', @@SPID, ', tenant ', ISNULL(CAST(SESSION_CONTEXT(N'tenant') AS varchar), 'unknown'))"); Console.WriteLine($"\nthe same connection again from the pool: before: {a}; after: {b}");
        try { await Ask("EXEC sp_set_session_context N'tenant', 7; INSERT Orders (TenantId, Buyer, Total, PlacedAt, Deleted) VALUES (3, 'x', 1, '2026-12-27', 0)"); } catch (SqlException e) { Console.WriteLine($"writing a row for somebody else: {e.Message.ReplaceLineEndings(" ")}"); }
    }

    static async Task Cost()
    {
        const string page = "SELECT TOP 20 Id, Buyer, Total FROM Orders WHERE TenantId = 7 AND Deleted = 0 ORDER BY PlacedAt DESC", sum = "SELECT COUNT(*), SUM(Total) FROM Orders WHERE TenantId = 1"; Console.WriteLine();
        foreach (var on in new[] { false, true, false, true })
        {
            await Do("portal_all", $"ALTER SECURITY POLICY dbo.EachTheirOwn WITH (STATE = {(on ? "ON" : "OFF")})"); await using var c = new SqlConnection(To("portal_all")); await c.OpenAsync();
            async Task<double> Time(string sql, int tenant, int times) { await using (var s = new SqlCommand($"EXEC sp_set_session_context N'tenant', {tenant}", c)) { await s.ExecuteNonQueryAsync(); } var all = new List<double>(); for (var i = 0; i < times; i++) { await using var q = new SqlCommand(sql, c); var t = Stopwatch.StartNew(); await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { } all.Add(t.Elapsed.TotalMilliseconds); } all.Sort(); return all[times / 2]; }
            Console.WriteLine($"rule {(on ? "on " : "off")}: a page of 20 orders {await Time(page, 7, 2000):0.00} ms, a sum over 400,000 orders {await Time(sum, 1, 40):0.0} ms");
        }
    }
}
