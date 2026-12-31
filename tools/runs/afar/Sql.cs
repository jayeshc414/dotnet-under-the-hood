using Microsoft.Data.SqlClient;

/// <summary>The same SQL on somebody else's server: another language for the login, another alphabet for the database.</summary>
static class Sql
{
    public static readonly string Server = (Environment.GetEnvironmentVariable("SQL") ?? "") + ";TrustServerCertificate=True";
    public static async Task Do(string sql, string db = "master") { await using var c = new SqlConnection($"{Server};Database={db}"); await c.OpenAsync(); await using var q = new SqlCommand(sql, c) { CommandTimeout = 300 }; await q.ExecuteNonQueryAsync(); }
    static async Task<string> Try(string sql, string db, string language = "us_english") { try { await using var c = new SqlConnection($"{Server};Database={db}"); await c.OpenAsync(); await using var q = new SqlCommand($"SET LANGUAGE [{language}]; {sql}", c); return Convert.ToString(await q.ExecuteScalarAsync()) ?? "nothing"; } catch (SqlException e) { return $"Msg {e.Number}: {e.Message.Split('\n')[0]}"; } }

    public static async Task Run()
    {
        Console.WriteLine($"languages by the order of a date: {await Try("SELECT STRING_AGG(CONCAT(f, ' ', n), ', ') FROM (SELECT dateformat f, COUNT(*) n FROM sys.syslanguages GROUP BY dateformat) x", "master")}");
        Console.WriteLine("every day of 2026, as the text 'yyyy-MM-dd'"); foreach (var (language, type) in new[] { ("us_english", "datetime"), ("Deutsch", "datetime"), ("British", "datetime"), ("Français", "datetime"), ("Deutsch", "date"), ("Deutsch", "datetime2") })
        {
            Console.WriteLine($"   {language,-11} {type,-10} {await Try($"SELECT CONCAT('right ', SUM(IIF(t = d, 1, 0)), ', another day ', SUM(IIF(t <> d, 1, 0)), ', an error ', SUM(IIF(t IS NULL, 1, 0))) FROM (SELECT d, TRY_CAST(CONVERT(char(10), d, 23) AS {type}) t FROM (SELECT DATEADD(day, value, CAST('20260101' AS datetime)) d FROM GENERATE_SERIES(0, 364)) x) y", "master", language)}");
        }
        foreach (var text in new[] { "20260506", "2026-05-06T00:00:00", "2026-05-06", "2026-05-06 00:00:00" }) { Console.WriteLine($"   Deutsch, datetime, '{text}': {await Try($"SELECT CONVERT(varchar(10), CAST('{text}' AS datetime), 23)", "master", "Deutsch")}"); }
        Console.WriteLine($"   the message on the 13th: {await Try("SELECT CAST('2026-05-13' AS datetime)", "master", "Deutsch")}");

        foreach (var (db, collation) in new[] { ("afar_ours", "SQL_Latin1_General_CP1_CI_AS"), ("afar_theirs", "Latin1_General_100_CS_AS"), ("afar_turkish", "Turkish_100_CI_AS") })
        {
            await Do($"DROP DATABASE IF EXISTS {db}"); await Do($"CREATE DATABASE {db} COLLATE {collation}"); await Do("CREATE TABLE dbo.Orders (Id int, Status nvarchar(20), Article nvarchar(20)); INSERT dbo.Orders VALUES (1, 'Open', 'K-1'), (2, 'open', 'k-1'), (3, 'SHIPPING', 'K-2')", db); Console.WriteLine($"{collation}");
            foreach (var (what, sql) in new[] { ("Status = 'open'", "SELECT COUNT(*) FROM dbo.Orders WHERE Status = 'open'"), ("from orders, in small letters", "SELECT COUNT(*) FROM dbo.orders"), ("Status = 'shipping'", "SELECT COUNT(*) FROM dbo.Orders WHERE Status = 'shipping'"), ("SELECT id", "SELECT MAX(id) FROM dbo.Orders"), ("a temporary table", "CREATE TABLE #a (Article nvarchar(20)); INSERT #a VALUES ('K-1'); SELECT COUNT(*) FROM dbo.Orders o JOIN #a a ON a.Article = o.Article"), ("the same, COLLATE DATABASE_DEFAULT", "CREATE TABLE #a (Article nvarchar(20) COLLATE DATABASE_DEFAULT); INSERT #a VALUES ('K-1'); SELECT COUNT(*) FROM dbo.Orders o JOIN #a a ON a.Article = o.Article") }) { Console.WriteLine($"   {what,-36} {await Try(sql, db)}"); }
            SqlConnection.ClearAllPools(); await Do($"DROP DATABASE {db}");
        }
    }
}
