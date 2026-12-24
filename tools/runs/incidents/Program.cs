using Microsoft.Data.SqlClient;

// The programs behind the incident scenarios. Pick one: slow-deploy, leak, double-charge, wrong-user, everyone-401, regex;
// with SQL Server on localhost,14330 or UTH_SQL set: sniffing, deadlocks, migration, pool, rollout; with SQL Server and Redis (localhost:6390 or UTH_REDIS): expiry;
// with Redis: stale-price; with RabbitMQ on localhost: backlog, shipped-twice, out-of-order; with Docker and the image from ../cluster: cpu-limit.
switch (args[0])
{
    case "slow-deploy": await SlowDeploy.Run(); break;
    case "leak": await Leak.Run(); break;
    case "leak-until-killed": Leak.Forever(); break;
    case "double-charge": await DoubleCharge.Run(); break;
    case "wrong-user": await WrongUser.Run(); break;
    case "everyone-401": await Everyone401.Run(); break;
    case "sniffing": await Sniffing.Run(); break;
    case "deadlocks": await Deadlocks.Run(); break;
    case "migration": await Migration.Run(); break;
    case "pool": await PoolExhaustion.Run(); break;
    case "rollout": await Rollout.Run(); break;
    case "expiry": await HourlyExpiry.Run(); break;
    case "stale-price": await StalePrice.Run(); break;
    case "backlog": await Queues.Backlog(); break;
    case "shipped-twice": await Queues.ShippedTwice(); break;
    case "out-of-order": await Queues.OutOfOrder(); break;
    case "regex": await RegexRun.Run(); break;
    case "regex-serve": await RegexRun.Serve(); break;
    case "regex-default-timeout": RegexRun.DefaultTimeout(); break;
    case "cpu-limit": await CpuLimit.Run(); break;
}

static class Web
{
    /// <summary>A quiet Kestrel app on one port.</summary>
    public static async Task<WebApplication> Start(int port, Action<WebApplication> map, Action<WebApplicationBuilder>? setup = null)
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        b.Logging.ClearProviders(); b.WebHost.UseUrls($"http://127.0.0.1:{port}");
        setup?.Invoke(b);
        var app = b.Build(); map(app); await app.StartAsync();
        return app;
    }

    public static HttpClient Client(int port, int timeoutMs = 100_000) =>
        new(new SocketsHttpHandler { MaxConnectionsPerServer = 2000 }) { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromMilliseconds(timeoutMs) };

    public static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0) { return 0; }
        var s = values.Order().ToList();
        return s[Math.Min(s.Count - 1, (int)Math.Ceiling(p / 100 * s.Count) - 1)];
    }
}

static class Db
{
    public static readonly string Server = Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=True";

    /// <summary>A fresh database, and the connection string for it.</summary>
    public static async Task<string> Create(string name, string extra = "")
    {
        await using var con = new SqlConnection(Server); await con.OpenAsync();
        await Exec(con, $"IF DB_ID('{name}') IS NOT NULL BEGIN ALTER DATABASE {name} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {name}; END; CREATE DATABASE {name}; ALTER DATABASE {name} SET RECOVERY SIMPLE;");
        return new SqlConnectionStringBuilder(Server + ";" + extra) { InitialCatalog = name }.ConnectionString;
    }

    public static async Task Exec(SqlConnection con, string sql, int timeout = 120)
    {
        await using var c = new SqlCommand(sql, con) { CommandTimeout = timeout }; await c.ExecuteNonQueryAsync();
    }

    public static async Task<T> One<T>(SqlConnection con, string sql)
    {
        await using var c = new SqlCommand(sql, con) { CommandTimeout = 120 }; return (T)(await c.ExecuteScalarAsync())!;
    }
}
