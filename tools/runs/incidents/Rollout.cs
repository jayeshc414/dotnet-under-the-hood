using Microsoft.Data.SqlClient;

// Four instances behind a round-robin load balancer. Version 2 calls the customer's name DisplayName instead of FullName. Instances are replaced one at a time, from 10 s, every 5 s.
// In the last two plans version 2 writes both columns and still reads the old one; the release after it reads the new one.
static class Rollout
{
    public static async Task Run()
    {
        var plans = new[]
        {
            ("rename the column, then roll out", 5460), ("the same, rolled back at 17 s", 5470), ("add the new column first, drop the old one in a later release", 5480), ("the same, but the new column is filled straight away", 5490),
        };
        foreach (var text in await Task.WhenAll(plans.Select((p, i) => One(p.Item1, p.Item2, i)))) { Console.Write(text); }
    }

    static async Task<string> One(string plan, int port, int index)
    {
        var cs = await Db.Create($"IncidentRollout{index}"); const int Seconds = 40;
        await using var con = new SqlConnection(cs); await con.OpenAsync();
        await Db.Exec(con, "CREATE TABLE dbo.Customers (Id int PRIMARY KEY, FullName nvarchar(80) NULL); INSERT dbo.Customers SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY (SELECT 1)), 'Ana' FROM sys.all_columns");
        var expand = index >= 2; var version = new int[] { 1, 1, 1, 1 }; var errors = new Dictionary<string, int>(); var log = "";

        string Read(int v) => v == 1 ? "SELECT FullName FROM dbo.Customers WHERE Id = @id" : expand ? "SELECT FullName FROM dbo.Customers WHERE Id = @id" : "SELECT DisplayName FROM dbo.Customers WHERE Id = @id";
        string Write(int v) => v == 1 ? "UPDATE dbo.Customers SET FullName = @n WHERE Id = @id" : expand ? "UPDATE dbo.Customers SET FullName = @n, DisplayName = @n WHERE Id = @id" : "UPDATE dbo.Customers SET DisplayName = @n WHERE Id = @id";
        var apps = await Task.WhenAll(Enumerable.Range(0, 4).Select(n => Web.Start(port + n, app =>
        {
            async Task<IResult> Go(int v, string sql, int id, string? name)
            {
                try
                {
                    await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand(sql, c); cmd.Parameters.AddWithValue("@id", id); if (name is not null) { cmd.Parameters.AddWithValue("@n", name); }
                    await cmd.ExecuteScalarAsync(); return Results.Ok();
                }
                catch (SqlException e) { lock (errors) { var key = $"v{v}: SqlException {e.Number}: {e.Message}"; errors[key] = errors.GetValueOrDefault(key) + 1; } return Results.StatusCode(500); }
            }
            app.MapGet("/customers/{id:int}", (int id) => { var v = version[n]; return Go(v, Read(v), id, null); }); app.MapPut("/customers/{id:int}", (int id, string name) => { var v = version[n]; return Go(v, Write(v), id, name); });
        })));
        var http = Enumerable.Range(0, 4).Select(n => Web.Client(port + n)).ToArray(); foreach (var h in http) { await h.GetAsync("/customers/1"); }

        var clock = System.Diagnostics.Stopwatch.StartNew(); var results = new List<(int Second, int Version, bool Failed)>();
        var deploy = Task.Run(async () =>
        {
            async Task At(double s, string what, Func<Task> go) { await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, s - clock.Elapsed.TotalSeconds))); await go(); log += $"  {s,4:F0} s  {what}\n"; }
            Func<Task> Switch(int n, int v) => () => { version[n] = v; return Task.CompletedTask; };
            await At(10, expand ? "migration: ALTER TABLE dbo.Customers ADD DisplayName nvarchar(80) NULL" : "migration: EXEC sp_rename 'dbo.Customers.FullName', 'DisplayName', 'COLUMN'",
                () => Db.Exec(con, expand ? "ALTER TABLE dbo.Customers ADD DisplayName nvarchar(80) NULL" : "EXEC sp_rename 'dbo.Customers.FullName', 'DisplayName', 'COLUMN'"));
            const string Fill = "UPDATE dbo.Customers SET DisplayName = FullName WHERE DisplayName IS NULL OR DisplayName <> FullName";
            async Task Check(string when) => log += $"        {when}: {await Db.One<int>(con, "SELECT COUNT(*) FROM dbo.Customers WHERE DisplayName <> FullName")} customers have an old name in DisplayName, {await Db.One<int>(con, "SELECT COUNT(*) FROM dbo.Customers WHERE DisplayName IS NULL")} have none\n";
            if (index == 3) { await At(10, "backfill: " + Fill, () => Db.Exec(con, Fill)); }
            await At(10, "instance 1 runs version 2", Switch(0, 2)); await At(15, "instance 2 runs version 2", Switch(1, 2));
            if (index == 1) { await At(17, "rolled back: every instance runs version 1", () => { Array.Fill(version, 1); return Task.CompletedTask; }); return; }
            await At(20, "instance 3 runs version 2", Switch(2, 2)); await At(25, "instance 4 runs version 2", Switch(3, 2));
            if (expand) { await Task.Delay(500); await Check("the last old instance is gone"); }
            if (index == 2) { await At(30, "backfill: " + Fill, () => Db.Exec(con, Fill)); await Check("after the backfill"); }
        });
        await Task.WhenAll(Enumerable.Range(0, Seconds * 100).Select(async i =>
        {
            await Task.Delay(i * 10); var n = i % 4; var v = version[n];
            var r = i % 5 == 0 ? await http[n].PutAsync($"/customers/{i % 1000 + 1}?name=Ana{i}", null) : await http[n].GetAsync($"/customers/{i % 1000 + 1}");
            lock (results) { results.Add((i / 100, v, !r.IsSuccessStatusCode)); }
        }).Append(deploy));
        foreach (var a in apps) { await a.StopAsync(); }
        return $"{plan}: {results.Count(r => r.Failed)} of {results.Count:N0} requests failed; by version: v1 {results.Count(r => r.Failed && r.Version == 1)} of {results.Count(r => r.Version == 1)}, v2 {results.Count(r => r.Failed && r.Version == 2)} of {results.Count(r => r.Version == 2)}\n{log}"
            + string.Concat(errors.OrderByDescending(e => e.Value).Select(e => $"  {e.Value} x {e.Key}\n"))
            + "second failed% (100 requests a second)\n" + string.Join(" ", results.GroupBy(r => r.Second).OrderBy(g => g.Key).Select(g => $"{100.0 * g.Count(r => r.Failed) / g.Count():F0}")) + "\n";
    }
}
