using System.Diagnostics;
using System.Globalization;

/// <summary>What's really in a column: how full it is, how many different values, which shapes. Reads each row once.</summary>
sealed class Column(string name)
{
    public string Name => name; public long Rows, Filled; public readonly Dictionary<string, int> Values = []; public readonly Dictionary<string, int> Shapes = []; public int Longest;
    public string? Min, Max;
    public void See(object? value)
    {
        Rows++; var s = value switch { null => null, DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => value.ToString() };
        if (string.IsNullOrWhiteSpace(s)) { return; }
        Filled++; Longest = Math.Max(Longest, s.Length); if (Min is null || string.CompareOrdinal(s, Min) < 0) { Min = s; } if (Max is null || string.CompareOrdinal(s, Max) > 0) { Max = s; }
        if (Values.Count < 50_000) { Values[s] = Values.GetValueOrDefault(s) + 1; }
        var shape = Shape(s); if (Shapes.Count < 5_000) { Shapes[shape] = Shapes.GetValueOrDefault(shape) + 1; }
    }
    /// <summary>Each digit is a 9, each letter an A: "7511 AB" becomes "9999 AA".</summary>
    public static string Shape(string s) => string.Create(s.Length, s, (to, from) => { for (var i = 0; i < from.Length; i++) { to[i] = char.IsDigit(from[i]) ? '9' : char.IsLetter(from[i]) ? 'A' : from[i]; } });
}

static class Profile
{
    static Column[] Read(string sql, string names) { var columns = names.Split(' ').Select(n => new Column(n)).ToArray(); foreach (var row in Db.Rows(Db.Old, sql)) { for (var i = 0; i < columns.Length; i++) { columns[i].See(row[i]); } } return columns; }
    static string Top(Dictionary<string, int> d, int n) => string.Join("  ", d.OrderByDescending(p => p.Value).Take(n).Select(p => $"{p.Key}: {p.Value:N0}"));

    public static Task Run()
    {
        var w = Stopwatch.StartNew(); var all = Read("SELECT CNO, NAME1, NAME2, STREET, ZIP, CITY, CTRY, PHONE, EMAIL, CREATED, STAT, BLOCK, TERMS, REMARK FROM CUST", "CNO NAME1 NAME2 STREET ZIP CITY CTRY PHONE EMAIL CREATED STAT BLOCK TERMS REMARK");
        Console.WriteLine($"CUST, {all[0].Rows:N0} rows, {all.Length} columns in {w.Elapsed.TotalSeconds:0.0} s");
        foreach (var c in all) { Console.WriteLine($"  {c.Name,-8} filled {100.0 * c.Filled / c.Rows,5:0.0}%  different {c.Values.Count,6:N0}  longest {c.Longest,3}  {(c.Values.Count <= 20 ? Top(c.Values, 14) : $"{c.Shapes.Count} shapes: {Top(c.Shapes, 5)}")}"); }
        var created = all.First(c => c.Name == "CREATED"); Console.WriteLine($"\nCREATED, the handbook says: a date, always filled\n  {string.Join("\n  ", created.Shapes.OrderByDescending(p => p.Value).Select(p => $"{p.Key,-12} {p.Value,6:N0}"))}\n  empty        {created.Rows - created.Filled,6:N0}");
        var bad = created.Values.Where(p => p.Key.Length == 10 && (!DateTime.TryParseExact(p.Key, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d > OldSystem.Today)).OrderByDescending(p => p.Value).ToList();
        Console.WriteLine($"  of those with ten letters: {string.Join(", ", bad.Take(12).Select(p => $"{p.Key} ({p.Value})"))}; in the future: {bad.Count(p => DateTime.TryParseExact(p.Key, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))}");
        var zip = all.First(c => c.Name == "ZIP"); Console.WriteLine($"\nZIP: {Top(zip.Shapes, 12)}"); var four = Db.Rows(Db.Old, "SELECT CITY, count(*) FROM CUST WHERE ZIP LIKE '[0-9][0-9][0-9][0-9]' GROUP BY CITY ORDER BY count(*) DESC").Select(r => $"{r[0]} {r[1]}"); Console.WriteLine($"  four digits, by city: {string.Join(", ", four)}");
        var land = all.First(c => c.Name == "CTRY"); Console.WriteLine($"CTRY: {Top(land.Values, 20)}; empty {land.Rows - land.Filled:N0}");
        Console.WriteLine($"REMARK, most common: {Top(all.First(c => c.Name == "REMARK").Values, 4)}");
        Console.WriteLine($"EMAIL, more than twice: {string.Join(", ", all.First(c => c.Name == "EMAIL").Values.Where(p => p.Value > 3).Select(p => $"{p.Key} ({p.Value})"))}; with a semicolon: {all.First(c => c.Name == "EMAIL").Values.Count(p => p.Key.Contains(';'))}; without an @: {all.First(c => c.Name == "EMAIL").Values.Where(p => !p.Key.Contains('@')).Sum(p => p.Value)}");
        w.Restart(); var orders = Read("SELECT ONO, CNO, ODATE, STAT, TOTAL, CUR, TAKENBY FROM ORDH", "ONO CNO ODATE STAT TOTAL CUR TAKENBY"); Console.WriteLine($"\nORDH, {orders[0].Rows:N0} rows in {w.Elapsed.TotalSeconds:0.0} s");
        foreach (var c in orders.Skip(1)) { Console.WriteLine($"  {c.Name,-8} filled {100.0 * c.Filled / c.Rows,5:0.0}%  {(c.Values.Count <= 20 ? Top(c.Values, 14) : $"from {c.Min} to {c.Max}")}"); }
        w.Restart(); Console.WriteLine($"  most orders on one day: {string.Join(", ", Db.Rows(Db.Old, "SELECT TOP 3 CAST(ODATE AS date), count(*) FROM ORDH GROUP BY CAST(ODATE AS date) ORDER BY count(*) DESC").Select(r => $"{r[0]:yyyy-MM-dd}: {r[1]:N0}"))}");
        Console.WriteLine($"  March 2015: {string.Join("  ", Db.Rows(Db.Old, "SELECT day(ODATE), count(*) FROM ORDH WHERE ODATE >= '20150302' AND ODATE < '20150322' GROUP BY day(ODATE) ORDER BY 1").Select(r => $"{r[0]}.: {r[1]}"))}");
        Console.WriteLine($"  at five past midnight: {Db.Rows(Db.Old, "SELECT count(*) FROM ORDH WHERE DATEPART(hour, ODATE) = 0 AND DATEPART(minute, ODATE) = 5").First()[0]:N0}");
        Console.WriteLine($"  orders without a customer: {Db.Rows(Db.Old, "SELECT count(*), count(DISTINCT CNO) FROM ORDH o WHERE NOT EXISTS (SELECT * FROM CUST c WHERE c.CNO = o.CNO)").Select(r => $"{r[0]:N0} of {r[1]} customers").First()}");
        Console.WriteLine($"  lines with an article that's not in the list of 48,000: {Db.Rows(Db.Old, "SELECT count(*) FROM ORDP WHERE CAST(SUBSTRING(ANO, 4, 9) AS int) >= 58000").First()[0]:N0}; priced per 100: {Db.Rows(Db.Old, "SELECT count(*) FROM ORDP WHERE PER = 100").First()[0]:N0}");
        Console.WriteLine($"  the total isn't the sum of the lines: {Db.Rows(Db.Old, "SELECT TAKENBY, count(*), sum(s.a - abs(o.TOTAL)) FROM ORDH o JOIN (SELECT ONO, sum(AMOUNT) a FROM ORDP GROUP BY ONO) s ON s.ONO = o.ONO WHERE s.a <> abs(o.TOTAL) GROUP BY TAKENBY ORDER BY 2 DESC").Select(r => $"{r[0]}: {r[1]:N0} orders, {r[2]:N0} less").Aggregate((a, b) => a + "; " + b)}");
        Console.WriteLine($"  a minus in front of it: {Db.Rows(Db.Old, "SELECT STAT, count(*) FROM ORDH WHERE TOTAL < 0 GROUP BY STAT").Select(r => $"status {r[0]}: {r[1]:N0}").Aggregate((a, b) => a + "; " + b)}; all status 9: {Db.Rows(Db.Old, "SELECT count(*) FROM ORDH WHERE STAT = 9").First()[0]:N0}   ({w.Elapsed.TotalSeconds:0.0} s for these questions)");
        return Task.CompletedTask;
    }

    /// <summary>The other way: just begin, stop at the first thing that doesn't fit, repair that kind of thing, begin again.</summary>
    public static Task Stops()
    {
        var customers = Db.Rows(Db.Old, "SELECT CNO, NAME1, ZIP, CTRY, EMAIL, CREATED, STAT, BLOCK, TERMS FROM CUST ORDER BY CNO").ToList(); var orders = Db.Rows(Db.Old, "SELECT ONO, CNO, CUR, TOTAL, STAT FROM ORDH ORDER BY ONO").ToList();
        var repaired = new HashSet<string>(); long read = 0; var n = 0; var known = customers.Select(c => (int)c[0]!).ToHashSet();
        while (true)
        {
            string? stop = null; var at = ""; var mails = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var i = 0;
            foreach (var c in customers)
            {
                i++; var created = (string?)c[5] ?? ""; var mail = (string?)c[4];
                stop = Check(
                    ("CREATED is empty", created == ""), ("CREATED is 00.00.0000", created == "00.00.0000"), ("CREATED has a year with two digits", created.Length == 8), ("CREATED is a day that doesn't exist: 31.02.2010", created == "31.02.2010"),
                    ("CREATED is in the future", created.Length == 10 && DateTime.TryParseExact(created, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d > OldSystem.Today),
                    ("CTRY isn't a code with two letters", (string?)c[3] is not ("DE" or "AT" or "CH" or "NL")), ("ZIP has only four digits, in Germany", ((string)c[2]!).Length == 4 && (string?)c[3] is not ("A" or "AT" or "CH")), ("ZIP begins with D-", ((string)c[2]!).StartsWith("D-")),
                    ("EMAIL without an @", mail is not null && !mail.Contains('@')), ("EMAIL with two addresses", mail?.Contains(';') == true), ("EMAIL there twice", mail is not null && !mails.Add(mail)),
                    ("STAT is empty", c[6] is null), ("STAT 3: unknown", c[6] is short and 3), ("BLOCK is J", (string?)c[7] == "J"), ("TERMS 999", c[8] is short and 999));
                if (stop is not null) { at = $"customer {i:N0}"; break; }
            }
            read += i;
            if (stop is null)
            {
                i = 0; foreach (var o in orders) { i++; stop = Check(("an order without a customer", !known.Contains((int)o[1]!)), ("CUR is empty", string.IsNullOrWhiteSpace((string?)o[2])), ("TOTAL below zero", (decimal)o[3]! < 0), ("STAT 7: unknown", (short)o[4]! == 7)); if (stop is not null) { at = $"order {i:N0}"; break; } }
                read += i;
            }
            n++; if (stop is null) { Console.WriteLine($"run {n,2}: goes through. {n - 1} times stopped, {read:N0} rows read altogether"); break; }
            Console.WriteLine($"run {n,2}: stops at {at,-18} {stop}"); repaired.Add(stop);
        }
        string? Check(params (string What, bool Bad)[] rules) { foreach (var (what, bad) in rules) { if (bad && !repaired.Contains(what)) { return what; } } return null; }
        return Task.CompletedTask;
    }
}
