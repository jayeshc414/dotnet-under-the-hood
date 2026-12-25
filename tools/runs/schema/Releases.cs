using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>Releases of the same small program. Each knows the table Customers in its own way.</summary>
abstract class Shop(string cs) : DbContext { protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlServer(cs); }

class OnlyOld { public int Id { get; set; } public required string Name { get; set; } public int Server { get; set; } }
class OnlyNew { public int Id { get; set; } public required string DisplayName { get; set; } public int Server { get; set; } }
class Both { public int Id { get; set; } public required string Name { get; set; } public string? DisplayName { get; set; } public int Server { get; set; } }

class KnowsOld(string cs) : Shop(cs) { protected override void OnModelCreating(ModelBuilder b) => b.Entity<OnlyOld>().ToTable("Customers"); }
class KnowsOldAndTrigger(string cs) : Shop(cs) { protected override void OnModelCreating(ModelBuilder b) => b.Entity<OnlyOld>().ToTable("Customers", t => t.HasTrigger("Follow")); }       // a class of its own: EF keeps one model for each context class
class KnowsNew(string cs) : Shop(cs) { protected override void OnModelCreating(ModelBuilder b) => b.Entity<OnlyNew>().ToTable("Customers"); }
class KnowsBoth(string cs) : Shop(cs) { protected override void OnModelCreating(ModelBuilder b) => b.Entity<Both>().ToTable("Customers"); }

/// <summary>What a release does when somebody looks at a customer, renames one or signs up.</summary>
record Release(string Title, Func<string, int, Task<string?>> Read, Func<string, int, string, Task> Rename, Func<string, int, string, Task<int>> SignUp)
{
    public static readonly Release One = Of("1", cs => new KnowsOld(cs), (c, id) => c.Set<OnlyOld>().Where(x => x.Id == id).Select(x => x.Name).SingleAsync()!, (c, n, s) => new OnlyOld { Name = n, Server = s }, (x, n) => x.Name = n, x => x.Id);
    public static readonly Release Two = Of("2", cs => new KnowsNew(cs), (c, id) => c.Set<OnlyNew>().Where(x => x.Id == id).Select(x => x.DisplayName).SingleAsync()!, (c, n, s) => new OnlyNew { DisplayName = n, Server = s }, (x, n) => x.DisplayName = n, x => x.Id);
    public static readonly Release WritesBoth = Of("writes both, reads the old one", cs => new KnowsBoth(cs), (c, id) => c.Set<Both>().Where(x => x.Id == id).Select(x => x.Name).SingleAsync()!, (c, n, s) => new Both { Name = n, DisplayName = n, Server = s }, (x, n) => (x.Name, x.DisplayName) = (n, n), x => x.Id);
    public static readonly Release ReadsNew = WritesBoth with { Title = "writes both, reads the new one", Read = async (cs, id) => { await using var c = new KnowsBoth(cs); return await c.Set<Both>().Where(x => x.Id == id).Select(x => x.DisplayName).SingleAsync(); } };
    public static readonly Release OneWithTrigger = Of("1, told about the trigger", cs => new KnowsOldAndTrigger(cs), (c, id) => c.Set<OnlyOld>().Where(x => x.Id == id).Select(x => x.Name).SingleAsync()!, (c, n, s) => new OnlyOld { Name = n, Server = s }, (x, n) => x.Name = n, x => x.Id);

    static Release Of<T>(string title, Func<string, Shop> open, Func<Shop, int, Task<string?>> read, Func<Shop, string, int, T> create, Action<T, string> rename, Func<T, int> id) where T : class => new(title,
        async (cs, i) => { await using var c = open(cs); return await read(c, i); },
        async (cs, i, name) => { await using var c = open(cs); var x = await c.Set<T>().FindAsync(i); rename(x!, name); await c.SaveChangesAsync(); },
        async (cs, server, name) => { await using var c = open(cs); var x = create(c, name, server); c.Add(x); await c.SaveChangesAsync(); return id(x); });
}

/// <summary>Six servers with customers of their own, about 30 requests a second each. One second is one second.</summary>
class Farm(string cs)
{
    public const int Servers = 6, Each = 1000;
    readonly Release[] _running = new Release[Servers]; readonly Stopwatch _clock = Stopwatch.StartNew(); readonly CancellationTokenSource _stop = new();
    readonly ConcurrentDictionary<int, string> _names = new(); public ConcurrentDictionary<(int Second, bool Ok), int> Count = new(); public ConcurrentDictionary<string, int> Errors = new(); public int Wrong;
    Task[] _loops = [];

    public static async Task<Farm> OpenAsync(string database, Release release)
    {
        var cs = await Db.FreshAsync(database);
        await Db.RunAsync(cs, "CREATE TABLE Customers (Id int IDENTITY PRIMARY KEY, Name nvarchar(100) NOT NULL, Server int NOT NULL)");
        await Db.RunAsync(cs, $"INSERT Customers SELECT CONCAT('Customer ', value), (value - 1) / {Each} FROM GENERATE_SERIES(1, {Servers * Each})");
        var farm = new Farm(cs); for (var i = 1; i <= Servers * Each; i++) farm._names[i] = $"Customer {i}";
        for (var i = 0; i < Servers; i++) farm._running[i] = release;
        foreach (var r in new[] { Release.One, Release.Two, Release.WritesBoth, Release.ReadsNew, Release.OneWithTrigger }) try { await r.Read(cs, 1); } catch { }       // the models are built once, before the clock runs
        farm._clock.Restart(); farm._loops = [.. Enumerable.Range(0, Servers).Select(farm.ServeAsync)]; return farm;
    }

    async Task ServeAsync(int server)
    {
        var dice = new Random(server); var mine = Enumerable.Range(server * Each + 1, Each).ToList(); var next = _clock.Elapsed;
        while (!_stop.IsCancellationRequested)
        {
            next += TimeSpan.FromMilliseconds(33); var release = _running[server]; var id = mine[dice.Next(mine.Count)]; var roll = dice.Next(100); var second = (int)_clock.Elapsed.TotalSeconds;
            try
            {
                if (roll < 70) { var name = await release.Read(cs, id); if (name != _names[id]) Interlocked.Increment(ref Wrong); }
                else if (roll < 90) { var name = $"Name {dice.Next(1_000_000)}"; await release.Rename(cs, id, name); _names[id] = name; }
                else { var name = $"New {dice.Next(1_000_000)}"; var created = await release.SignUp(cs, server, name); _names[created] = name; mine.Add(created); }
                Count.AddOrUpdate((second, true), 1, (_, n) => n + 1);
            }
            catch (Exception e) { Count.AddOrUpdate((second, false), 1, (_, n) => n + 1); Errors.AddOrUpdate($"release {release.Title}: {e.First()}", 1, (_, n) => n + 1); }
            var wait = next - _clock.Elapsed; if (wait > TimeSpan.Zero) await Task.Delay(wait);
        }
    }

    public async Task SqlAsync(string what, string sql) { var t = Stopwatch.StartNew(); var at = _clock.Elapsed.TotalSeconds; try { await Db.RunAsync(cs, sql); Console.WriteLine($"  {at,5:0.0} s  {what} ({t.ElapsedMilliseconds} ms)"); } catch (SqlException e) { Console.WriteLine($"  {at,5:0.0} s  {what}: {e.First()}"); } }
    /// <summary>A rolling deploy: one server a second.</summary>
    public async Task RollAsync(Release to) { Console.WriteLine($"  {_clock.Elapsed.TotalSeconds,5:0.0} s  the servers change to release {to.Title}, one a second"); for (var i = 0; i < Servers; i++) { _running[i] = to; await Task.Delay(1000); } }
    public Task WaitAsync(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));
    public async Task<T> AskAsync<T>(string sql) => await Db.OneAsync<T>(cs, sql);

    public async Task EndAsync()
    {
        await _stop.CancelAsync(); await Task.WhenAll(_loops); var last = Count.Keys.Max(k => k.Second);
        Console.WriteLine("  failed in each second: " + string.Join(" ", Enumerable.Range(0, last + 1).Select(s => Count.GetValueOrDefault((s, false)))));
        Console.WriteLine("  fine in each second:   " + string.Join(" ", Enumerable.Range(0, last + 1).Select(s => Count.GetValueOrDefault((s, true)))));
        Console.WriteLine($"  requests: {Count.Values.Sum():N0}, failed: {Count.Where(c => !c.Key.Ok).Sum(c => c.Value):N0}, a wrong or empty name shown: {Wrong:N0}");
        foreach (var (text, n) in Errors.OrderByDescending(e => e.Value)) Console.WriteLine($"    {n,5:N0} x {text}");
    }
}

static class Releases
{
    const string Fill = "UPDATE Customers SET DisplayName = Name WHERE DisplayName IS NULL";

    public static async Task RenameAsync()
    {
        Console.WriteLine("--- first the database, then the servers");
        var f = await Farm.OpenAsync("SchemaRename", Release.One); await f.WaitAsync(3); await f.SqlAsync("the column gets its new name", "EXEC sp_rename 'Customers.Name', 'DisplayName', 'COLUMN'"); await f.RollAsync(Release.Two); await f.WaitAsync(2); await f.EndAsync();
        Console.WriteLine("--- first the servers, then the database");
        f = await Farm.OpenAsync("SchemaRename", Release.One); await f.WaitAsync(3); await f.RollAsync(Release.Two); await f.SqlAsync("the column gets its new name", "EXEC sp_rename 'Customers.Name', 'DisplayName', 'COLUMN'"); await f.WaitAsync(2); await f.EndAsync();
    }

    public static async Task ExpandAsync()
    {
        var f = await Farm.OpenAsync("SchemaExpand", Release.One); await f.WaitAsync(2);
        await f.SqlAsync("a second column", "ALTER TABLE Customers ADD DisplayName nvarchar(100) NULL"); await f.RollAsync(Release.WritesBoth);
        await f.SqlAsync("the old rows are filled in", Fill); await f.RollAsync(Release.ReadsNew);
        await f.SqlAsync("the old column may be empty", "ALTER TABLE Customers ALTER COLUMN Name nvarchar(100) NULL"); await f.RollAsync(Release.Two);
        await f.SqlAsync("the old column goes", "ALTER TABLE Customers DROP COLUMN Name"); await f.WaitAsync(2); await f.EndAsync();
    }

    public static async Task EarlyAsync(int only = 0)
    {
        foreach (var (title, trigger, first, late) in new[] { ("filled in at once, together with the new column", false, Release.One, false), ("filled in when the last old server is gone", false, Release.One, true), ("filled in at once, and a trigger keeps the columns together", true, Release.One, false), ("the same, but release 1 has been told about the trigger", true, Release.OneWithTrigger, false) }.Skip(only))
        {
            Console.WriteLine("--- " + title); var f = await Farm.OpenAsync("SchemaEarly", first); await f.WaitAsync(2);
            await f.SqlAsync("a second column", "ALTER TABLE Customers ADD DisplayName nvarchar(100) NULL");
            if (trigger) await f.SqlAsync("the trigger", "CREATE TRIGGER Follow ON Customers AFTER INSERT, UPDATE AS BEGIN SET NOCOUNT ON; IF UPDATE(Name) UPDATE c SET DisplayName = i.Name FROM Customers c JOIN inserted i ON i.Id = c.Id WHERE c.DisplayName IS NULL OR c.DisplayName <> i.Name; END");
            if (!late) await f.SqlAsync("the old rows are filled in", Fill);
            if (trigger) { await f.WaitAsync(6); } else await f.RollAsync(Release.WritesBoth);
            if (late) await f.SqlAsync("the old rows are filled in", "UPDATE Customers SET DisplayName = Name WHERE DisplayName IS NULL OR DisplayName <> Name");
            Console.WriteLine($"  empty in the new column: {await f.AskAsync<int>("SELECT COUNT(*) FROM Customers WHERE DisplayName IS NULL"):N0}, an old name in it: {await f.AskAsync<int>("SELECT COUNT(*) FROM Customers WHERE DisplayName <> Name"):N0}, of {await f.AskAsync<int>("SELECT COUNT(*) FROM Customers"):N0}");
            if (!trigger) { await f.RollAsync(Release.ReadsNew); await f.WaitAsync(2); }
            await f.EndAsync();
        }
    }

    public static async Task LeftoverAsync()
    {
        var f = await Farm.OpenAsync("SchemaLeft", Release.WritesBoth); await f.SqlAsync("a second column", "ALTER TABLE Customers ADD DisplayName nvarchar(100) NULL"); await f.SqlAsync("the old rows are filled in", Fill);
        await f.WaitAsync(2); await f.RollAsync(Release.Two); await f.WaitAsync(1);
        await f.SqlAsync("the old column goes", "ALTER TABLE Customers DROP COLUMN Name"); await f.WaitAsync(1);
        Console.WriteLine("  ... and the new release has a mistake: back to the one before"); await f.RollAsync(Release.ReadsNew); await f.WaitAsync(1); await f.EndAsync();
    }

    public static async Task AtOnceAsync()
    {
        var cs = await Db.FreshAsync("SchemaAtOnce"); var clock = Stopwatch.StartNew();
        var done = await Task.WhenAll(Enumerable.Range(1, 6).Select(async i =>
        {
            await using var c = new Migrated(cs); try { await c.Database.MigrateAsync(); return $"  server {i}: ready after {clock.ElapsedMilliseconds:N0} ms"; } catch (Exception e) { return $"  server {i}: {e.First()}"; }
        }));
        foreach (var line in done) Console.WriteLine(line);
        Console.WriteLine($"  the slow migration ran {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM Ran")} time(s); in the history: {string.Join(", ", (await Db.RowsAsync(cs, "SELECT MigrationId FROM __EFMigrationsHistory")).Select(r => r[0]))}");
    }
}

class Migrated(string cs) : DbContext { protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlServer(cs).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)); }
[DbContext(typeof(Migrated)), Migration("20261201080000_Slow")]
class Slow : Migration { protected override void Up(MigrationBuilder b) { b.Sql("CREATE TABLE Ran (At datetime2 NOT NULL)"); b.Sql("WAITFOR DELAY '00:00:03'; INSERT Ran VALUES (SYSUTCDATETIME())"); } }
