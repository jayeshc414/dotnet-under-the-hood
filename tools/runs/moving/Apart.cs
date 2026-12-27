using System.Globalization;
using O = Checks.Order;

/// <summary>A difference has to be taken apart until each part of it has a name.</summary>
static class Apart
{
    static readonly CultureInfo inv = CultureInfo.InvariantCulture;
    static string M(decimal d) => d.ToString("+#,0;-#,0;0", inv);
    static void Table<TKey>(string by, List<O> old, List<O> now, Func<O, TKey> key, Func<TKey, bool>? show = null) where TKey : notnull
    {
        var (a, b) = (old.GroupBy(key).ToDictionary(g => g.Key, g => (N: g.Count(), S: g.Sum(o => o.Total))), now.GroupBy(key).ToDictionary(g => g.Key, g => (N: g.Count(), S: g.Sum(o => o.Total))));
        Console.WriteLine($"  {by,-10} {"orders old",11} {"new",11} {"sum old",18} {"new",18} {"difference",13}");
        foreach (var k in a.Keys.Union(b.Keys).OrderBy(k => k)) { var (x, y) = (a.GetValueOrDefault(k), b.GetValueOrDefault(k)); if (show?.Invoke(k) ?? true) { Console.WriteLine($"  {k,-10} {x.N,11:N0} {y.N,11:N0} {x.S,18:N2} {y.S,18:N2} {M(y.S - x.S),13} {(x.S == 0 ? 0 : 100 * (y.S - x.S) / x.S),7:+0.00;-0.00;0.00}%"); } }
    }

    /// <summary>The scenario: orders without a customer were put aside, and credit notes have lost their minus. Nobody calculated any totals again.</summary>
    public static Task Run()
    {
        var old = Checks.Old; var known = Db.Rows(Db.Old, "SELECT CNO FROM CUST").Select(r => (int)r[0]!).ToHashSet(); var who = Db.Rows(Db.Old, "SELECT ONO, TAKENBY FROM ORDH").ToDictionary(r => (int)r[0]!, r => (string)r[1]!); var all = old.Sum(o => o.Total);
        var now = old.Where(o => known.Contains(o.Customer)).Select(o => o with { Total = Math.Abs(o.Total) }).ToList(); var off = now.Sum(o => o.Total) - all;
        Console.WriteLine($"old {old.Count:N0} orders, {all:N2}\nnew {now.Count:N0} orders, {now.Sum(o => o.Total):N2}\noff by {M(off)}, {100 * off / all:+0.000;-0.000}%");
        Table("status", old, now, o => o.Status);
        Table("year", old, now, o => o.At.Year);
        Table("taken by", old, now, o => who[o.Id] is "HK" or "MB" ? who[o.Id] : "the others");
        var gone = old.Where(o => !known.Contains(o.Customer)).ToList(); var minus = old.Where(o => known.Contains(o.Customer) && o.Total < 0).ToList();
        Console.WriteLine($"put aside, no such customer: {gone.Count:N0} orders of {gone.Select(o => o.Customer).Distinct().Count()} customers, {M(-gone.Sum(o => o.Total))}, the last one on {gone.Max(o => o.At):yyyy-MM-dd}\ncredit notes without their minus: {minus.Count:N0}, {M(-2 * minus.Sum(o => o.Total))}, all with status {string.Join(", ", minus.Select(o => o.Status).Distinct())}\ntogether {M(-gone.Sum(o => o.Total) - 2 * minus.Sum(o => o.Total))}");
        var fixedNow = old.ToList(); Console.WriteLine($"with a customer for them, and with the minus: {fixedNow.Count:N0} orders, off by {M(fixedNow.Sum(o => o.Total) - all)}");
        return Task.CompletedTask;
    }

    /// <summary>The sum is right, and each month is wrong: the days have gone through UTC.</summary>
    public static Task Months()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); var old = Checks.Old; var now = old.Select(o => o with { At = TimeZoneInfo.ConvertTimeToUtc(o.At, berlin) }).ToList();
        Console.WriteLine($"sum old {old.Sum(o => o.Total):N2}, new {now.Sum(o => o.Total):N2}"); Table("month", old, now, o => o.At.ToString("yyyy-MM", inv), k => string.CompareOrdinal(k, "2025-10") >= 0);
        var night = old.Where(o => o.At.TimeOfDay < TimeSpan.FromHours(2)).ToList(); Console.WriteLine($"orders between 0:00 and 2:00: {night.Count:N0}, the most frequent minute {night.GroupBy(o => o.At.ToString("HH:mm")).MaxBy(g => g.Count())!.Key}"); foreach (var o in old.Where(o => o.At.Date == new DateTime(2026, 2, 1)).Take(1).Concat(old.Where(o => o.At.Date == new DateTime(2026, 4, 1)).Take(1))) { Console.WriteLine($"  order {o.Id}: {o.At:yyyy-MM-dd HH:mm} becomes {TimeZoneInfo.ConvertTimeToUtc(o.At, berlin):yyyy-MM-dd HH:mm}, {o.Total:N2}"); }
        return Task.CompletedTask;
    }

    /// <summary>One wrong row in 1.3 million: with a fingerprint for each block of 1,000 you need two questions.</summary>
    public static async Task Blocks()
    {
        await Load.NewAsync(); await Crash.BookmarkAsync(); const int bad = 1_437_212; await Db.RunAsync(Db.New, $"UPDATE Orders SET Total = Total + 0.01 WHERE Id = {bad}");
        const string print = "SUM(CONVERT(decimal(38,0), CONVERT(bigint, SUBSTRING(HASHBYTES('SHA2_256', {0}), 1, 8))))"; string Old(string by, string where) => $"SELECT {by.Replace("Id", "ONO")}, {string.Format(print, "CONCAT_WS('|', ONO, CNO, CONVERT(char(19), CAST(ODATE AS datetime2(0)), 126), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END)")} FROM ORDH {where.Replace("Id", "ONO")} GROUP BY {by.Replace("Id", "ONO")}"; string New(string by, string where) => $"SELECT {by}, {string.Format(print, "CONCAT_WS('|', Id, CustomerId, CONVERT(char(19), OrderedAt, 126), Status, Total, Currency)")} FROM Orders {where} GROUP BY {by}";
        List<int> Differ(string by, string where) { var (a, b) = (Db.Rows(Db.Old, Old(by, where)).ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!), Db.Rows(Db.New, New(by, where)).ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!)); Console.WriteLine($"  {a.Count:N0} fingerprints on each side, {a.Count(x => b[x.Key] != x.Value)} different"); foreach (var k in a.Keys.Where(k => b[k] != a[k]).SelectMany(k => new[] { k - 1, k, k + 1 })) { Console.WriteLine($"    {k}: …{Math.Abs(a[k]) % 1_000_000:000000} and …{Math.Abs(b[k]) % 1_000_000:000000}"); } return [.. a.Where(x => b[x.Key] != x.Value).Select(x => x.Key)]; }
        var w = System.Diagnostics.Stopwatch.StartNew(); var block = Differ("Id / 1000", "").Single(); var one = w.Elapsed.TotalSeconds; w.Restart(); var id = Differ("Id", $"WHERE Id / 1000 = {block}").Single(); Console.WriteLine($"one cent too much in one of 1,300,000 orders. Block {block}: {one:0.0} s, then order {id}: {w.Elapsed.TotalSeconds:0.00} s. Right: {id == bad}");
        await Db.RunAsync(Db.New, $"UPDATE Orders SET Total = Total - 0.01 WHERE Id = {bad}");
    }
}
