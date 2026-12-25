using Microsoft.Data.SqlClient;

namespace Owasp;

/// <summary>A05, Injection: values can be parameters. The name of a column can't.</summary>
public static class Sorting
{
    public static async Task RunAsync()
    {
        await using var c = new SqlConnection(Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true;Database=tempdb");
        await c.OpenAsync();
        await Run("CREATE TABLE #Goods (Name nvarchar(20), Price int, Purchase int); INSERT #Goods VALUES ('Lamp', 90, 41), ('Chair', 30, 22), ('Desk', 60, 35)");
        await Try("the column as a parameter", "SELECT Name FROM #Goods ORDER BY @by", ("@by", "Price"));
        await Try("the same, wrapped in a CASE nobody finishes", "SELECT Name FROM #Goods ORDER BY CASE WHEN 1 = 1 THEN @by END", ("@by", "Price"));
        await Try("glued into the text", $"SELECT Name FROM #Goods ORDER BY {"Price"}");
        await Try("glued, and somebody asks for something else", $"SELECT Name FROM #Goods ORDER BY {"(SELECT 1); SELECT CONCAT(Name, ' costs us ', Purchase) FROM #Goods"}");
        var allowed = new Dictionary<string, string> { ["price"] = "Price", ["name"] = "Name" };
        await Try("only what's on a list", $"SELECT Name FROM #Goods ORDER BY {allowed.GetValueOrDefault("price", "Name")}");
        await Try("on a list, with something else", $"SELECT Name FROM #Goods ORDER BY {allowed.GetValueOrDefault("(SELECT 1); …", "Name")}");

        async Task Run(string sql) { await using var k = new SqlCommand(sql, c); await k.ExecuteNonQueryAsync(); }
        async Task Try(string what, string sql, params (string, object)[] ps)
        {
            try
            {
                await using var k = new SqlCommand(sql, c); foreach (var (n, v) in ps) k.Parameters.AddWithValue(n, v);
                await using var r = await k.ExecuteReaderAsync(); var sets = new List<string>();
                do { var rows = new List<string>(); while (await r.ReadAsync()) rows.Add(r.GetString(0)); sets.Add(string.Join(", ", rows)); } while (await r.NextResultAsync());
                Console.WriteLine($"  {what}: {string.Join("  AND  ", sets)}");
            }
            catch (SqlException e) { Console.WriteLine($"  {what}: error {e.Number}, {e.Message.Split('\n')[0]}"); }
        }
    }
}
