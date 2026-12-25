using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Background;

/// <summary>Every night at three each customer with an open invoice gets a reminder. There are two servers.</summary>
public static class Reminders
{
    public static async Task ServerAsync(string[] a)
    {
        var (way, at, cs) = (a[1], DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(a[2])), a[3]);
        await Db.CountAsync(cs, "SELECT 1"); await Task.Delay(at - DateTimeOffset.UtcNow);                                            // three o'clock
        const string Take = "UPDATE Runs SET Last = @at WHERE Name = 'reminders' AND Last < @at";                                    // one row: it's mine. None: somebody else has it
        if (way == "one of us, AddWithValue" && await Db.RunAsync(cs, Take, ("@at", at.UtcDateTime)) == 0) return;
        if (way == "one of us" && await Db.RunAsync(cs, Take.Replace("@at", "CONVERT(datetime2, @at)"), ("@at", at.UtcDateTime.ToString("O"))) == 0) return;
        if (way == "ask first")
        {
            if (await Db.CountAsync(cs, "SELECT COUNT(*) FROM Mails") > 0) return;                                                  // looks fine, isn't
        }
        for (var id = 1; id <= 500; id += 50) await Db.RunAsync(cs, $"INSERT Mails (Customer) SELECT value FROM GENERATE_SERIES({id}, {id + 49})");
    }

    public static async Task RunAsync()
    {
        var cs = await Db.FreshAsync("BackgroundReminders");
        await Db.RunAsync(cs, "CREATE TABLE Mails (Id int IDENTITY PRIMARY KEY, Customer int NOT NULL); CREATE TABLE Runs (Name varchar(50) PRIMARY KEY, Last datetime2 NOT NULL)");
        foreach (var (way, ending) in new[] { ("both", 0), ("ask first", 0), ("one of us, AddWithValue", 0), ("one of us, AddWithValue", 3), ("one of us, AddWithValue", 7), ("one of us", 0), ("one of us", 3), ("one of us", 7) })
            {
                await Db.RunAsync(cs, "TRUNCATE TABLE Mails; DELETE Runs; INSERT Runs VALUES ('reminders', '2000-01-01')");
                var at = (DateTimeOffset.UtcNow.AddSeconds(1.2).ToUnixTimeMilliseconds() / 10 * 10 + ending).ToString();
                var servers = Enumerable.Range(0, 2).Select(_ => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["reminders", way, at, cs]))!).ToList();
                foreach (var s in servers) { await s.WaitForExitAsync(); s.Dispose(); }
                Console.WriteLine($"  {way}, at a time that ends in {ending} ms: {await Db.CountAsync(cs, "SELECT COUNT(*) FROM Mails")} mails to {await Db.CountAsync(cs, "SELECT COUNT(DISTINCT Customer) FROM Mails")} customers");
            }
    }

    /// <summary>The same UPDATE twice, for each millisecond of a second. The second one must not find anything.</summary>
    public static async Task TimesAsync()
    {
        var cs = await Db.FreshAsync("BackgroundTimes"); await Db.RunAsync(cs, "CREATE TABLE Runs (Last datetime2 NOT NULL); INSERT Runs VALUES ('2000-01-01')");
        await using var c = new SqlConnection(cs); await c.OpenAsync();
        foreach (var typed in new[] { false, true })
        {
            var again = 0;
            for (var ms = 0; ms < 1000; ms++)
            {
                await using var k = new SqlCommand("UPDATE Runs SET Last = '2000-01-01'; UPDATE Runs SET Last = @at WHERE Last < @at; UPDATE Runs SET Last = @at WHERE Last < @at; SELECT @@ROWCOUNT", c);
                var at = new DateTime(2026, 12, 25, 3, 0, 0, ms, DateTimeKind.Utc);
                if (typed) k.Parameters.Add("@at", SqlDbType.DateTime2).Value = at; else k.Parameters.AddWithValue("@at", at);
                again += (int)(await k.ExecuteScalarAsync())!;
            }
            Console.WriteLine($"  {(typed ? "SqlDbType.DateTime2" : "AddWithValue")}: the second UPDATE also found the row for {again} of 1,000 milliseconds");
        }
    }
}
