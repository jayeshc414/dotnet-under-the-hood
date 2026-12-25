using System.Diagnostics;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Npgsql;
using StackExchange.Redis;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace Containers;

public static class Start
{
    public const string SqlImage = "mcr.microsoft.com/mssql/server:2025-latest", PostgresImage = "postgres:18-alpine", RedisImage = "redis:8-alpine";

    static async Task QuerySqlAsync(string at) { await using var c = new SqlConnection(at); await c.OpenAsync(); await new SqlCommand("SELECT 1", c).ExecuteScalarAsync(); }
    static async Task QueryPostgresAsync(string at) { await using var c = new NpgsqlConnection(at); await c.OpenAsync(); await new NpgsqlCommand("SELECT 1", c).ExecuteScalarAsync(); }
    static async Task QueryRedisAsync(string at) { await using var c = await ConnectionMultiplexer.ConnectAsync(at); await c.GetDatabase().PingAsync(); }

    /// <summary>From “start” to the first answer. The images are there already.</summary>
    public static async Task TimesAsync()
    {
        foreach (var (what, run) in new (string, Func<Task>)[]
        {
            ("Redis 8", async () => { await using var c = new RedisBuilder(RedisImage).Build(); await c.StartAsync(); await QueryRedisAsync(c.GetConnectionString()); }),
            ("PostgreSQL 18", async () => { await using var c = new PostgreSqlBuilder(PostgresImage).Build(); await c.StartAsync(); await QueryPostgresAsync(c.GetConnectionString()); }),
            ("SQL Server 2025", async () => { await using var c = new MsSqlBuilder(SqlImage).Build(); await c.StartAsync(); await QuerySqlAsync(c.GetConnectionString()); }),
        })
        {
            var times = new List<double>();
            for (var i = 0; i < 3; i++) { var t = Stopwatch.StartNew(); await run(); times.Add(t.Elapsed.TotalSeconds); }      // the end of the container is included
            Console.WriteLine($"  {what}: started, asked, thrown away in {string.Join(", ", times.Select(x => $"{x:0.0}"))} s");
        }
    }

    /// <summary>What does “it's ready” mean? We ask right after the signal, once.</summary>
    public static async Task PortAsync()
    {
        const string password = "Local_Only_9x!";
        async Task Ask(string what, Func<IContainer> build, Func<IContainer, Task> query, int times)
        {
            int failed = 0; var said = ""; var ready = new List<double>(); var later = new List<double>();
            for (var i = 0; i < times; i++)
            {
                await using var c = build(); var t = Stopwatch.StartNew(); await c.StartAsync(); ready.Add(t.Elapsed.TotalSeconds);
                try { await query(c); } catch (Exception e) { failed++; said = $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}"; while (true) { try { await query(c); break; } catch { await Task.Delay(50); } } }
                later.Add(t.Elapsed.TotalSeconds);
            }
            Console.WriteLine($"  {what}: “ready” after {ready.Average():0.0} s, answers after {later.Average():0.0} s, first question failed {failed} of {times} times {said[..Math.Min(said.Length, 170)]}");
        }
        string Sql(IContainer c) => $"Server=127.0.0.1,{c.GetMappedPublicPort(1433)};User Id=sa;Password={password};TrustServerCertificate=true;Connect Timeout=5;Pooling=false;ConnectRetryCount=0";
        string Pg(IContainer c) => $"Host=127.0.0.1;Port={c.GetMappedPublicPort(5432)};Username=postgres;Password={password};Pooling=false;Timeout=5";
        ContainerBuilder Mssql() => new ContainerBuilder(SqlImage).WithEnvironment("ACCEPT_EULA", "Y").WithEnvironment("MSSQL_SA_PASSWORD", password).WithPortBinding(1433, true);
        ContainerBuilder Postgres() => new ContainerBuilder(PostgresImage).WithEnvironment("POSTGRES_PASSWORD", password).WithPortBinding(5432, true);

        await Ask("PostgreSQL, wait for nothing", () => Postgres().Build(), c => QueryPostgresAsync(Pg(c)), 5);
        await Ask("PostgreSQL, wait for the line “ready to accept connections”", () => Postgres().WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("database system is ready to accept connections")).Build(), c => QueryPostgresAsync(Pg(c)), 5);
        await Ask("PostgreSQL, wait for the port", () => Postgres().WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(5432)).Build(), c => QueryPostgresAsync(Pg(c)), 5);
        await Ask("PostgreSQL, as the module waits", () => new PostgreSqlBuilder(PostgresImage).WithPassword(password).Build(), c => QueryPostgresAsync(Pg(c)), 5);
        await Ask("SQL Server, wait for the port", () => Mssql().WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(1433)).Build(), c => QuerySqlAsync(Sql(c)), 3);
        await Ask("SQL Server, as the module waits", () => new MsSqlBuilder(SqlImage).WithPassword(password).Build(), c => QuerySqlAsync(Sql(c)), 3);
    }

    /// <summary>A container that stays for the next run.</summary>
    public static async Task ReuseAsync()
    {
        var made = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var c = new MsSqlBuilder(SqlImage).WithReuse(true).WithLabel("uth", "reuse").Build(); var t = Stopwatch.StartNew(); await c.StartAsync(); await QuerySqlAsync(c.GetConnectionString()); made.Add(c.Id);
            Console.WriteLine($"  start {i + 1}: {t.Elapsed.TotalSeconds:0.0} s, container {c.Id[..12]}");
            if (i == 2) { await c.StopAsync(); await c.DisposeAsync(); }
        }
        Console.WriteLine($"  different containers: {made.Distinct().Count()}"); foreach (var id in made.Distinct()) Process.Start("docker", ["rm", "-f", id]).WaitForExit();
    }
}
