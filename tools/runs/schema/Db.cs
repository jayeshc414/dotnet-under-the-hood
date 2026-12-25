using Microsoft.Data.SqlClient;

/// <summary>Small helpers around SqlClient: a fresh database, a statement, a number.</summary>
static class Db
{
    public const int Enterprise = 14330, Standard = 14331;
    public static string For(string database, int port = Enterprise, string extra = "") => $"Server=localhost,{port};Database={database};User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true;Max Pool Size=400;{extra}";

    public static async Task<string> FreshAsync(string database, int port = Enterprise)
    {
        await RunAsync(For("master", port), $"IF DB_ID('{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END; CREATE DATABASE [{database}]; ALTER DATABASE [{database}] SET RECOVERY SIMPLE;");
        SqlConnection.ClearAllPools(); return For(database, port);
    }

    public static async Task<int> RunAsync(string cs, string sql, int timeout = 600, params (string, object)[] args)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync();
        await using var cmd = new SqlCommand(sql, c) { CommandTimeout = timeout }; foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
        return await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<T> OneAsync<T>(string cs, string sql, int timeout = 600, params (string, object)[] args)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync();
        await using var cmd = new SqlCommand(sql, c) { CommandTimeout = timeout }; foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
        var x = await cmd.ExecuteScalarAsync(); return x is null or DBNull ? default! : (T)Convert.ChangeType(x, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    public static async Task<List<object?[]>> RowsAsync(string cs, string sql)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand(sql, c) { CommandTimeout = 600 };
        await using var r = await cmd.ExecuteReaderAsync(); List<object?[]> rows = [];
        while (await r.ReadAsync()) { var v = new object?[r.FieldCount]; r.GetValues(v!); rows.Add([.. v.Select(x => x is DBNull ? null : x)]); }
        return rows;
    }

    public static string First(this Exception e) => ((e.InnerException ?? e).Message.Split('\n')[0]).Trim();
}
