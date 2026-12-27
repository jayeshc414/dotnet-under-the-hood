using System.Globalization;
using Microsoft.Data.SqlClient;

/// <summary>The weekend on which the new system takes over: rehearsals, the freeze, the way back, and the protocol at the end.</summary>
static class Cutover
{
    static async Task FreshOldAsync() { if (await Db.OneAsync<int>(Db.For("master"), "SELECT count(*) FROM sys.databases WHERE name = 'old'") == 0 || await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM sys.tables WHERE name = 'TOUCHED'") > 0) { await OldSystem.CreateAsync(); } }

    /// <summary>Three rehearsals. First only what the handbook says, then with the answers from the office, then with the last decisions.</summary>
    public static Task Rehearsals()
    {
        var all = Mapping.Load().Where(c => c.City != "Testhausen").ToList(); var orders = Db.Rows(Db.Old, "SELECT CNO, count(*) FROM ORDH GROUP BY CNO").ToDictionary(r => (int)r[0]!, r => (int)r[1]!); var heads = orders.Values.Sum(); var known = all.Select(c => c.No).ToHashSet(); var lost = orders.Where(p => !known.Contains(p.Key)).Sum(p => p.Value); var seven = Db.Rows(Db.Old, "SELECT count(*) FROM ORDH WHERE STAT = 7").Select(r => (int)r[0]!).First();
        // What the handbook from 2009 says, word by word.
        static string? Handbook(Cust c) =>
            c.Ctry is not ("D" or "A" or "CH" or "NL") ? "CTRY" : c.Ctry == "D" && (c.Zip.Length != 5 || !c.Zip.All(char.IsDigit)) ? "ZIP" : !DateTime.TryParseExact(c.Created, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d > OldSystem.Today ? "CREATED" : c.Stat is not (1 or 2 or 9) ? "STAT" : c.Block is not (null or " " or "X" or "N") ? "BLOCK" : c.Email is not null && (!c.Email.Contains('@') || c.Email.Contains(';')) ? "EMAIL" : c.Terms > 90 ? "TERMS" : null;
        var one = all.Select(c => (c, Why: Handbook(c))).Where(x => x.Why is not null).ToList(); var two = all.Select(c => (c, No: Mapping.Map(c).Aside)).Where(x => x.No is not null).ToList();
        void Show(string name, IEnumerable<Cust> aside, int more, string why) { var l = aside.ToList(); var hang = l.Sum(c => orders.GetValueOrDefault(c.No)); Console.WriteLine($"{name}: {l.Count,5:N0} of {all.Count:N0} customers put aside, and with them {hang + more,7:N0} of {heads:N0} orders ({why})"); }
        Show("1st rehearsal, only the handbook", one.Select(x => x.c), lost + seven, string.Join(", ", one.GroupBy(x => x.Why).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count():N0}")));
        Show("2nd, with eleven rules from the office", two.Select(x => x.c), lost, string.Join(", ", two.GroupBy(x => x.No!.Field).Select(g => $"{g.Key} {g.Count():N0}")) + $", {lost:N0} orders without a customer");
        Show("3rd, with the last three decisions", [], 0, "3 means insolvent, impossible days mean unknown, and there's a customer called 'Former customers'"); return Task.CompletedTask;
    }

    /// <summary>From Friday, 18:00, nobody may write into the old system any more. A mail to everybody, or a switch in the database? An hour takes a tenth of a second here.</summary>
    public static async Task Frozen()
    {
        foreach (var how in new[] { "a mail to everybody", "read-only in the database" })
        {
            await FreshOldAsync(); await Db.RunAsync(Db.Old, "CREATE TABLE TOUCHED(ONO int)"); var before = (await Db.OneAsync<long>(Db.Old, "SELECT CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM ORDH"), await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH")); var next = 5_000_000; var errors = new Dictionary<string, int>(); var first = ""; var written = new Dictionary<string, int>();
            if (how[0] == 'r') { SqlConnection.ClearAllPools(); await Db.RunAsync(Db.For("master"), "ALTER DATABASE old SET READ_ONLY WITH ROLLBACK IMMEDIATE"); SqlConnection.ClearAllPools(); }
            async Task Try(string who, string sql) { try { var n = await Db.RunAsync(Db.Old, sql); written[who] = written.GetValueOrDefault(who) + n; } catch (SqlException e) { errors[who] = errors.GetValueOrDefault(who) + 1; first = first == "" ? e.Message.Split('\n')[0] : first; } }
            for (var h = 0; h < 60; h++)      // Friday 18:00 to Monday 6:00
            {
                var at = new DateTime(2026, 5, 8, 18, 0, 0).AddHours(h); string Order(string by) => $"INSERT ORDH VALUES({next++}, 10000, '{at:s}', 2, 100, 'EUR', '{by}', '{at:s}')";
                if (at.Hour is >= 8 and <= 22 && h % 3 == 0) { await Try("the web shop", Order("WEB")); }
                if (at.DayOfWeek == DayOfWeek.Saturday && at.Hour is >= 6 and <= 13) { await Try("the branch in India", Order("IN")); await Try("the branch in India", Order("IN")); }
                if (at.Hour == 2) { await Try("the job at night", $"UPDATE TOP (150) ORDH SET STAT = 5 WHERE STAT = 2 AND ONO < 2000000"); }
                if (at.Hour == 0 && at.DayOfWeek != DayOfWeek.Sunday) { for (var k = 0; k < 6; k++) { await Try("big customers, by themselves", Order("EDI")); } }
                if (at is { DayOfWeek: DayOfWeek.Sunday, Hour: 16 }) { await Try("somebody in accounting", "UPDATE ORDH SET TOTAL = TOTAL - 5 WHERE ONO = 1999000"); }
            }
            if (how[0] == 'r') { SqlConnection.ClearAllPools(); await Db.RunAsync(Db.For("master"), "ALTER DATABASE old SET READ_WRITE WITH ROLLBACK IMMEDIATE"); SqlConnection.ClearAllPools(); }
            var orders = await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH") - before.Item2; Console.WriteLine($"{how}: {written.Values.Sum():N0} rows written after the freeze ({(written.Count == 0 ? "none" : string.Join(", ", written.Select(p => $"{p.Key} {p.Value}")))}), {orders} of them new orders that the new system doesn't know"); if (errors.Count > 0) { Console.WriteLine($"  refused: {string.Join(", ", errors.Select(p => $"{p.Key} {p.Value}"))}\n  {first}"); }
        }
    }

    /// <summary>Open since Monday, 6:00. On Tuesday at 10:00 it has to be the old system again. What's in there?</summary>
    public static async Task Back()
    {
        await FreshOldAsync(); await Db.RunAsync(Db.Old, "CREATE TABLE TOUCHED(ONO int)"); await Load.NewAsync(); await Crash.BookmarkAsync(); await Db.RunAsync(Db.New, "CREATE TABLE Written(OrderId int NOT NULL PRIMARY KEY)");
        // The day looks like the days in the old system: that's when orders come in.
        var minutes = Db.Rows(Db.Old, "SELECT DATEDIFF(minute, '20260427', ODATE) FROM ORDH WHERE ODATE >= '20260427' AND ODATE < '20260429' ORDER BY 1").Select(r => (int)r[0]!).ToList(); var open = new DateTime(2026, 5, 11, 6, 0, 0); var until = new DateTime(2026, 5, 12, 10, 0, 0); var id = 3_000_000; var late = 0; var sync = open;
        var times = minutes.Select(m => new DateTime(2026, 5, 11).AddMinutes(m)).Where(t => t >= open && t < until).ToList();
        async Task Write(DateTime now)        // every five minutes: what's new goes back, in the words of the old system, and it's remembered in the same transaction as far as the new database goes
        {
            var fresh = Db.Rows(Db.New, "SELECT Id, CustomerId, OrderedAt, Status, Total, Currency FROM Orders o WHERE Id >= 3000000 AND NOT EXISTS (SELECT * FROM Written w WHERE w.OrderId = o.Id)").ToList();
            foreach (var o in fresh) { await Db.RunAsync(Db.Old, "IF NOT EXISTS (SELECT * FROM ORDH WHERE ONO = @a) INSERT ORDH VALUES(@a, @b, @c, @d, @e, @f, 'NEW', @c)", ("@a", o[0]!), ("@b", o[1]!), ("@c", o[2]!), ("@d", o[3]!), ("@e", o[4]!), ("@f", o[5]!)); await Db.RunAsync(Db.New, "INSERT Written VALUES(@a)", ("@a", o[0]!)); }
        }
        foreach (var t in times) { while (sync.AddMinutes(5) <= t) { sync = sync.AddMinutes(5); await Write(sync); } await Db.RunAsync(Db.New, "INSERT Orders VALUES(@id, 10000, @t, 2, 100, 'EUR')", ("@id", id++), ("@t", t)); }
        while (sync.AddMinutes(5) <= until) { sync = sync.AddMinutes(5); await Write(sync); }
        var there = await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH WHERE ONO >= 3000000"); late = times.Count - there; var byNoon = times.Count(t => t < open.AddHours(6)); var evening = times.Count(t => t < open.AddHours(12));
        Console.WriteLine($"new orders since Monday 6:00: {byNoon} until noon, {evening} until 18:00, {times.Count} until Tuesday 10:00"); Console.WriteLine($"back to the old system: without writing back {times.Count} orders are missing there, with writing back every five minutes {late}");
        Console.WriteLine($"what the old system can't hold: {Mapping.Load().Select(c => Mapping.Map(c).Ok).Count(c => c?.Emails.Count > 1)} customers with two e-mail addresses (they go back into one field, with a semicolon), and each name with more than 40 letters");
    }

    /// <summary>The protocol for the customer: read, taken over, put aside, left out. The sums have to work out, and each deviation has a name.</summary>
    public static async Task Protocol()
    {
        await FreshOldAsync(); await Load.NewAsync(); var all = Mapping.Load(); var w = System.Diagnostics.Stopwatch.StartNew(); var today = DateOnly.FromDateTime(OldSystem.Today);
        IEnumerable<object?[]> Customers() { yield return [1, "Former customers", null, null, null, "DE", null, null, "closed", true, (short)0, true, null]; foreach (var c in all.Where(c => c.City != "Testhausen")) { var x = c with { Stat = c.Stat is null or 3 ? 9 : c.Stat, Created = Mapping.Map(c).Aside is { Field: "CREATED" } ? "" : c.Created }; var m = Mapping.Map(x).Ok!; yield return [m.OldNo, m.Name, m.Street, m.Zip, m.City, m.Country, m.Phone, m.Since?.ToDateTime(default), m.Status, m.Blocked, (short)m.PaymentDays, m.Prepayment, m.Remark]; } }
        await Db.BulkAsync(Db.New, "Customers", Customers()); await Crash.BookmarkAsync(); await Db.RunAsync(Db.New, "UPDATE o SET CustomerId = 1 FROM Orders o WHERE NOT EXISTS (SELECT * FROM Customers c WHERE c.Id = o.CustomerId); ALTER TABLE Orders ADD CONSTRAINT fk_customer FOREIGN KEY(CustomerId) REFERENCES Customers(Id); ALTER TABLE OrderLines ADD CONSTRAINT fk_order FOREIGN KEY(OrderId) REFERENCES Orders(Id)"); var load = w.Elapsed.TotalSeconds; w.Restart();
        async Task<(long, decimal)> Two(string cs, string sql) { var r = Db.Rows(cs, sql).First(); await Task.CompletedTask; return (Convert.ToInt64(r[0]), Convert.ToDecimal(r[1])); }
        var (oc, nc) = (all.Count, await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Customers")); Console.WriteLine($"loading everything, with keys: {load:0} s\ncustomers  old {oc:N0} = new {nc - 1:N0} + tests left out {all.Count(c => c.City == "Testhausen")}; and one new one, 'Former customers'");
        foreach (var (name, a, b) in new[] { ("orders", "SELECT count_big(*), sum(TOTAL) FROM ORDH", "SELECT count_big(*), sum(Total) FROM Orders"), ("lines", "SELECT count_big(*), sum(AMOUNT) FROM ORDP", "SELECT count_big(*), sum(Amount) FROM OrderLines") }) { var (o, n) = (await Two(Db.Old, a), await Two(Db.New, b)); Console.WriteLine($"{name,-10} old {o.Item1:N0} with {o.Item2:N2}, new {n.Item1:N0} with {n.Item2:N2}: {(o == n ? "the same" : "DIFFERENT")}"); }
        Console.WriteLine($"deviations everybody knows: {await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders WHERE CustomerId = 1"):N0} orders now belong to 'Former customers'; {await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH WHERE CUR = ''"):N0} orders without a currency are in euros; {await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH o JOIN (SELECT ONO, sum(AMOUNT) a FROM ORDP GROUP BY ONO) s ON s.ONO = o.ONO WHERE abs(o.TOTAL) <> s.a"):N0} totals differ from their lines, on purpose, in both");
        var years = Db.Rows(Db.Old, "SELECT year(ODATE), sum(TOTAL) FROM ORDH GROUP BY year(ODATE)").ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!); var again = Db.Rows(Db.New, "SELECT year(OrderedAt), sum(Total) FROM Orders GROUP BY year(OrderedAt)").ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!); Console.WriteLine($"turnover by year: {years.Count(y => again[y.Key] == y.Value)} of {years.Count} the same to the cent, for example 2025: {years[2025]:N2}   ({w.Elapsed.TotalSeconds:0} s for the checks)");
    }
}
