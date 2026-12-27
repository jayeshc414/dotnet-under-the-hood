using Microsoft.Data.Sqlite;

/// <summary>A year of a made-up wholesaler for spare parts, and what people said about it in the first meeting.</summary>
static class Claims
{
    static readonly DateTime First = new(2025, 12, 1);
    static readonly HashSet<DateTime> Holidays = [new(2025, 12, 25), new(2025, 12, 26), new(2026, 1, 1), new(2026, 4, 3), new(2026, 4, 6), new(2026, 5, 1), new(2026, 5, 25)];
    // The share of a day's orders per hour. On Mondays the weekend has piled up.
    static readonly double[] Normal = [0, 0, 0, 0, 0, 0, 2, 11, 15, 13, 11, 8, 5, 9, 9, 8, 6, 3, 0, 0, 0, 0, 0, 0];
    static readonly double[] Monday = [0, 0, 0, 0, 0, 0, 4, 19, 22, 14, 10, 7, 4, 6, 5, 4, 3, 2, 0, 0, 0, 0, 0, 0];
    // The branch in India works from 9 to 18 on its own clock; that is from 4:30 on the clock of the server.
    static readonly double[] India = [0, 0, 0, 0, 10, 15, 14, 13, 11, 10, 8, 7, 7, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=:memory:"); db.Open();
        Do(db, "create table orders(no integer primary key, customer text, entered text, lines int, warehouse int)");
        Do(db, "create table articles(no text primary key, name text)");
        var r = new Random(7); var no = 700_000;
        using var tx = db.BeginTransaction();
        using var ins = db.CreateCommand(); ins.Transaction = tx;
        ins.CommandText = "insert into orders values ($n,$c,$e,$l,$w)";
        var p = new[] { "$n", "$c", "$e", "$l", "$w" }.Select(x => { var q = ins.CreateParameter(); q.ParameterName = x; ins.Parameters.Add(q); return q; }).ToArray();
        var closed = 0;   // working days lost just before today
        for (var d = First; d < First.AddYears(1); d = d.AddDays(1))
        {
            var weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (weekend) { continue; }
            if (Holidays.Contains(d)) { closed++; continue; }
            var day = d.DayOfWeek switch { DayOfWeek.Monday => 1.45, DayOfWeek.Tuesday => 1.05, DayOfWeek.Wednesday => 0.95, DayOfWeek.Thursday => 0.9, _ => 0.75 };
            var season = d.Month switch { 4 or 5 => 1.2, 7 or 8 => 1.5, 12 or 1 or 2 => 0.65, _ => 0.95 };
            var orders = (int)(295 * day * season * (1 + 0.45 * closed) * Math.Exp(0.08 * Normally(r)));
            var hours = d.DayOfWeek == DayOfWeek.Monday || closed > 0 ? Monday : Normal; closed = 0;
            for (var i = 0; i < orders; i++)
            {
                var abroad = r.NextDouble() < 0.09;
                var at = d.AddHours(Pick(r, abroad ? India : hours)).AddSeconds(r.Next(3600));
                if (abroad && at.Hour == 4 && at.Minute < 30) { at = at.AddMinutes(30); }
                p[0].Value = ++no;
                p[1].Value = r.NextDouble() switch { < 0.006 => "", < 0.118 => "99999", _ => (10_000 + (int)(1900 * Math.Pow(r.NextDouble(), 2.2))).ToString() };
                p[2].Value = at.ToString("yyyy-MM-dd HH:mm:ss");
                p[3].Value = r.NextDouble() < 0.004 ? r.Next(300, 2000) : Math.Max(1, (int)Math.Round(Math.Exp(1.1 + 0.95 * Normally(r))));
                p[4].Value = abroad ? 4 : r.Next(1, 4);
                ins.ExecuteNonQuery();
            }
        }
        using var art = db.CreateCommand(); art.Transaction = tx; art.CommandText = "insert or ignore into articles values ($n,$t)";
        var an = art.CreateParameter(); an.ParameterName = "$n"; art.Parameters.Add(an); var at2 = art.CreateParameter(); at2.ParameterName = "$t"; art.Parameters.Add(at2);
        string[] pre = ["AB", "HY", "KL", "MF", "PX", "RT", "SW", "TZ"];
        for (var i = 0; i < 47_689; i++) { an.Value = $"{pre[i % 8]}-{1000 + i}"; at2.Value = "part " + i; art.ExecuteNonQuery(); }
        for (var k = 0; k < 311; k++) { var i = r.Next(47_689); an.Value = k % 3 == 0 ? $"{pre[i % 8]} {1000 + i}" : k % 3 == 1 ? $"{pre[i % 8]}{1000 + i}" : $"{pre[i % 8].ToLower()}-{1000 + i}"; at2.Value = "part " + i; art.ExecuteNonQuery(); }
        tx.Commit();
        return db;
    }

    public static void Run()
    {
        using var db = Open();
        Console.WriteLine($"{One(db, "select count(*) from orders"):N0} orders in a year, {One(db, "select count(*) from articles"):N0} articles");
        Show(db, "\"About 300 orders a day.\"", "select round(avg(n)) as mean, max(n) as most, sum(n > 450) as days_over_450, count(*) as working_days from (select date(entered) d, count(*) n from orders group by d)");
        Show(db, "\"Every order has a customer number.\"", "select round(100.0 * sum(customer = '') / count(*), 1) as empty_pct, round(100.0 * sum(customer = '99999') / count(*), 1) as on_99999_pct, sum(customer = '99999') as on_99999 from orders");
        Show(db, "\"An order has three or four lines.\"", "select (select lines from orders order by lines limit 1 offset (select count(*) / 2 from orders)) as middle, (select lines from orders order by lines limit 1 offset (select count(*) * 99 / 100 from orders)) as p99, max(lines) as most, sum(lines > 300) as over_300 from orders");
        Show(db, "\"The article number is unique.\"", "select (select count(*) from (select no from articles group by no having count(*) > 1)) as same_text, (select count(*) from (select upper(replace(replace(no, '-', ''), ' ', '')) k from articles group by k having count(*) > 1)) as same_number from articles limit 1");
        Show(db, "\"From two to six at night, nobody works.\"", "select sum(strftime('%H', entered) between '02' and '05') as orders, count(distinct case when strftime('%H', entered) between '02' and '05' then date(entered) end) as nights, group_concat(distinct case when strftime('%H', entered) between '02' and '05' then warehouse end) as warehouse from orders");
    }

    /// <summary>The average hour, and the hour that counts.</summary>
    public static void Peak()
    {
        using var db = Open();
        var top = Text(db, "select date(entered) from orders group by 1 order by count(*) desc limit 1");
        Console.WriteLine($"the busiest day: {DateTime.Parse(top):dddd, d MMMM yyyy}, {One(db, $"select count(*) from orders where date(entered) = '{top}'")} orders");
        Console.WriteLine("hour   mean of all days   the busiest day");
        for (var h = 4; h < 18; h++)
        {
            var mean = One(db, $"select count(*) from orders where strftime('%H', entered) = '{h:00}'") / (double)One(db, "select count(distinct date(entered)) from orders");
            Console.WriteLine($"{h,4}   {mean,10:0}   {One(db, $"select count(*) from orders where date(entered) = '{top}' and strftime('%H', entered) = '{h:00}'"),14}");
        }
        var perDay = One(db, "select count(*) from orders") / (double)One(db, "select count(distinct date(entered)) from orders");
        Console.WriteLine($"mean per working day {perDay:0}, spread over 24 hours {perDay / 24:0.0} an hour, over 10 hours {perDay / 10:0} an hour");
        Console.WriteLine($"busiest hour of the year {One(db, "select max(n) from (select count(*) n from orders group by strftime('%Y-%m-%d %H', entered))")} orders, busiest minute {One(db, "select max(n) from (select count(*) n from orders group by strftime('%Y-%m-%d %H:%M', entered))")}");
        Console.WriteLine("orders per weekday (mean): " + Text(db, "select group_concat(w || ' ' || n, ', ') from (select strftime('%w', d) w, round(avg(n)) n from (select date(entered) d, count(*) n from orders group by d) group by w)"));
    }

    public static double Normally(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
    static int Pick(Random r, double[] w) { var x = r.NextDouble() * w.Sum(); for (var i = 0; i < w.Length; i++) { x -= w[i]; if (x < 0) { return i; } } return w.Length - 1; }
    static void Do(SqliteConnection db, string sql) { using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
    static long One(SqliteConnection db, string sql) { using var c = db.CreateCommand(); c.CommandText = sql; return Convert.ToInt64(c.ExecuteScalar()); }
    static string Text(SqliteConnection db, string sql) { using var c = db.CreateCommand(); c.CommandText = sql; return Convert.ToString(c.ExecuteScalar())!; }
    static void Show(SqliteConnection db, string claim, string sql)
    {
        using var c = db.CreateCommand(); c.CommandText = sql; using var r = c.ExecuteReader(); r.Read();
        Console.WriteLine($"{claim,-46} {string.Join("   ", Enumerable.Range(0, r.FieldCount).Select(i => $"{r.GetName(i)} {r.GetValue(i)}"))}");
    }
}

record Order(int No, string Customer, DateTime Entered, int Lines);

/// <summary>The same first look, in C#: works for a list from any source.</summary>
static class FirstLook
{
    public static IEnumerable<string> At(IReadOnlyList<Order> orders)
    {
        var days = orders.GroupBy(o => o.Entered.Date).Select(d => d.Count()).Order().ToList();
        yield return $"orders a day: {days[days.Count / 2]} in the middle, {days[^1]} on the busiest day";

        var hour = orders.CountBy(o => (Day: o.Entered.Date, o.Entered.Hour)).MaxBy(h => h.Value);
        yield return $"the busiest hour: {hour.Value} orders, on {hour.Key.Day:dddd d MMMM}, from {hour.Key.Hour} o'clock";

        // One value on very many rows is often a stand-in: 99999, "various", 1 January 1900.
        var (customer, count) = orders.CountBy(o => o.Customer).MaxBy(c => c.Value);
        yield return $"most orders on one customer: {count} on '{customer}'";

        var sizes = orders.Select(o => o.Lines).Order().ToList();
        yield return $"lines in an order: {sizes[sizes.Count / 2]} in the middle, {sizes[^1]} in the biggest one";

        var quiet = Enumerable.Range(0, 24).Except(orders.Select(o => o.Entered.Hour));
        yield return $"hours in which nobody has ever ordered: {string.Join(", ", quiet)}";
    }

    public static void Run()
    {
        using var db = Claims.Open(); using var c = db.CreateCommand(); c.CommandText = "select no, customer, entered, lines from orders"; using var r = c.ExecuteReader();
        var orders = new List<Order>(); while (r.Read()) { orders.Add(new(r.GetInt32(0), r.GetString(1), DateTime.Parse(r.GetString(2)), r.GetInt32(3))); }
        foreach (var line in At(orders)) { Console.WriteLine(line); }
        r.Close(); c.CommandText = "select group_concat(no, ' | ') from articles group by upper(replace(replace(no, '-', ''), ' ', '')) having count(*) > 1 limit 6"; using var twice = c.ExecuteReader(); while (twice.Read()) { Console.WriteLine("twice: " + twice.GetString(0)); }
    }
}
