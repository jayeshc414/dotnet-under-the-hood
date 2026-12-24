// Two staff press "Take ticket" at the same moment, 1000 times. Three ways to record who owns it.
using Microsoft.Data.Sqlite;

var file = Path.Combine(Path.GetTempPath(), $"claim-{Guid.NewGuid():N}.db");
var cs = $"Data Source={file};Pooling=False;Default Timeout=5";
Exec(cs, "PRAGMA journal_mode=WAL;");
Exec(cs, "CREATE TABLE assignments(id INTEGER PRIMARY KEY, ticket_id INTEGER NOT NULL, staff TEXT NOT NULL);");
Exec(cs, "CREATE TABLE tickets(id INTEGER PRIMARY KEY, owner TEXT NULL);");
Exec(cs, "CREATE TABLE assignments_unique(id INTEGER PRIMARY KEY, ticket_id INTEGER NOT NULL, staff TEXT NOT NULL);");
Exec(cs, "CREATE UNIQUE INDEX ux_ticket ON assignments_unique(ticket_id);");

var Trials = int.Parse(args.FirstOrDefault() ?? "1000");
Console.WriteLine($"A check-then-insert: {await Run("A")}");
Console.WriteLine($"B unique index:      {await Run("B")}");
Console.WriteLine($"C conditional update:{await Run("C")}");
File.Delete(file);

async Task<string> Run(string mode)
{
    int doubles = 0, clean = 0, rejected = 0;
    for (var t = 1; t <= Trials; t++)
    {
        if (mode == "C") Exec(cs, $"INSERT INTO tickets(id, owner) VALUES ({t}, NULL);");
        using var barrier = new Barrier(2);
        var results = await Task.WhenAll(Claim(mode, t, "ana", barrier), Claim(mode, t, "ben", barrier));
        var winners = results.Count(r => r);
        if (winners == 2) doubles++; else if (winners == 1) clean++;
        rejected += results.Count(r => !r);
    }
    return $"{doubles} tickets with two owners, {clean} with one, {rejected} claims told 'already taken'";
}

Task<bool> Claim(string mode, int ticket, string staff, Barrier barrier) => Task.Run(() =>
{
    using var c = new SqliteConnection(cs);
    c.Open();
    switch (mode)
    {
        case "A":
        {
            barrier.SignalAndWait();             // both press the button together
            var taken = Scalar(c, $"SELECT COUNT(*) FROM assignments WHERE ticket_id = {ticket}") > 0;
            Thread.Sleep(2);                     // ordinary work between the check and the write: a permission lookup
            if (taken) return false;
            Exec(c, $"INSERT INTO assignments(ticket_id, staff) VALUES ({ticket}, '{staff}')");
            return true;
        }
        case "B":
        {
            barrier.SignalAndWait();
            try { Exec(c, $"INSERT INTO assignments_unique(ticket_id, staff) VALUES ({ticket}, '{staff}')"); return true; }
            catch (SqliteException e) when (e.SqliteErrorCode == 19) { return false; } // UNIQUE constraint failed
        }
        default:
        {
            barrier.SignalAndWait();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"UPDATE tickets SET owner = '{staff}' WHERE id = {ticket} AND owner IS NULL";
            return cmd.ExecuteNonQuery() == 1;   // 0 rows: someone else got there first
        }
    }
});

static void Exec(object target, string sql)
{
    if (target is string s) { using var c = new SqliteConnection(s); c.Open(); Exec(c, sql); return; }
    using var cmd = ((SqliteConnection)target).CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
}
static long Scalar(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return (long)cmd.ExecuteScalar()!; }
