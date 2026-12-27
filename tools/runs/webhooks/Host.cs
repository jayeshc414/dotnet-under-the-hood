using Microsoft.Data.Sqlite;

static class Host
{
    /// <summary>A small web server on a free port.</summary>
    public static async Task<(WebApplication App, Uri Url)> Start(Action<WebApplication> map, string address = "127.0.0.1", int port = 0)
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls($"http://{address}:{port}");
        var app = b.Build(); map(app); await app.StartAsync();
        return (app, new Uri(app.Urls.First()));
    }
}

/// <summary>A database in a file of its own, thrown away at the end.</summary>
sealed class Db : IDisposable
{
    readonly string file = Path.Combine(Path.GetTempPath(), $"hooks-{Guid.NewGuid():N}.db");
    public Db(string schema) { Do("PRAGMA journal_mode=WAL"); Do(schema); }
    public SqliteConnection Open() { var c = new SqliteConnection($"Data Source={file}"); c.Open(); using var k = c.CreateCommand(); k.CommandText = "PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=20000"; k.ExecuteNonQuery(); return c; }
    public int Do(string sql, params (string, object)[] ps) { using var c = Open(); return Do(c, sql, ps); }
    public static int Do(SqliteConnection c, string sql, params (string, object)[] ps) { using var k = c.CreateCommand(); k.CommandText = sql; foreach (var (n, v) in ps) { k.Parameters.AddWithValue(n, v); } return k.ExecuteNonQuery(); }
    public T One<T>(string sql, params (string, object)[] ps) { using var c = Open(); using var k = c.CreateCommand(); k.CommandText = sql; foreach (var (n, v) in ps) { k.Parameters.AddWithValue(n, v); } return (T)Convert.ChangeType(k.ExecuteScalar()!, typeof(T)); }
    public void Dispose() { SqliteConnection.ClearAllPools(); foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) { File.Delete(f); } }
}
