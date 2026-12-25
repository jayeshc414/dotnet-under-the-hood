using Microsoft.Data.SqlClient;

namespace Background;

public static class Db
{
    static readonly string Server = Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true";
    public static string To(string database) => $"{Server};Database={database};Max Pool Size=50";

    public static async Task<string> FreshAsync(string database)
    {
        await RunAsync(To("master"), $"IF DB_ID('{database}') IS NOT NULL BEGIN ALTER DATABASE {database} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {database} END; CREATE DATABASE {database}");
        return To(database);
    }

    public static async Task<int> RunAsync(string cs, string sql, params (string, object)[] ps)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var k = new SqlCommand(sql, c);
        foreach (var (n, v) in ps) k.Parameters.AddWithValue(n, v); return await k.ExecuteNonQueryAsync();
    }

    public static async Task<int> CountAsync(string cs, string sql)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var k = new SqlCommand(sql, c); return Convert.ToInt32(await k.ExecuteScalarAsync());
    }
}
