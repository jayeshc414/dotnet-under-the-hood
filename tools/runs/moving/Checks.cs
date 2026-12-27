using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

/// <summary>Eight mistakes that a data migration can really make, and seven checks. Which check sees which mistake?</summary>
static class Checks
{
    public record struct Order(int Id, int Customer, DateTime At, short Status, decimal Total, string Currency);
    static readonly TimeZoneInfo berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    static List<Order>? orders;
    public static List<Order> Old => orders ??= [.. Db.Rows(Db.Old, "SELECT ONO, CNO, CAST(ODATE AS datetime2(0)), STAT, TOTAL, CASE WHEN CUR = '' THEN 'EUR' ELSE CUR END FROM ORDH ORDER BY ONO").Select(r => new Order((int)r[0]!, (int)r[1]!, (DateTime)r[2]!, (short)r[3]!, (decimal)r[4]!, string.Intern((string)r[5]!)))];

    static List<(string Name, Func<List<Order>, IEnumerable<Order>> Make)> Mistakes()
    {
        var sums = Db.Rows(Db.Old, "SELECT ONO, sum(AMOUNT) FROM ORDP GROUP BY ONO").ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!);
        var wrong = Twins.Wrong();     // customers that a too simple rule has thrown together
        return
        [
            ("a portion of 1,000 is missing", o => o.Where(x => x.Id / 1000 != 1400)),
            ("one portion missing, another twice", o => o.Where(x => x.Id / 1000 != 1400).Concat(o.Where(x => x.Id / 1000 == 1401))),
            ("the days have gone through UTC", o => o.Select(x => x with { At = TimeZoneInfo.ConvertTimeToUtc(x.At, berlin) })),
            ("totals worked out again from the lines", o => o.Select(x => x.Total < 0 ? x with { Total = -sums[x.Id] } : x with { Total = sums[x.Id] })),
            ("credit notes without their minus", o => o.Select(x => x with { Total = Math.Abs(x.Total) })),
            ("different customers thrown together", o => o.Select(x => wrong.TryGetValue(x.Customer, out var to) ? x with { Customer = to } : x)),
            ("francs have become euros", o => o.Select(x => x with { Currency = "EUR" })),
            ("status 7 has become 5", o => o.Select(x => x.Status == 7 ? x with { Status = 5 } : x)),
        ];
    }
    static string Money(decimal d) => d.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture);
    static Dictionary<TKey, (int, decimal)> By<TKey>(IEnumerable<Order> all, Func<Order, TKey> key) where TKey : notnull { var d = new Dictionary<TKey, (int, decimal)>(); foreach (var x in all) { ref var v = ref CollectionsMarshal.GetValueRefOrAddDefault(d, key(x), out _); v = (v.Item1 + 1, v.Item2 + x.Total); } return d; }
    static int Differ<TKey>(List<Order> a, List<Order> b, Func<Order, TKey> key) where TKey : notnull { var (x, y) = (By(a, key), By(b, key)); return x.Keys.Union(y.Keys).Count(k => x.GetValueOrDefault(k) != y.GetValueOrDefault(k)); }

    public static Task Run()
    {
        var old = Old; Console.WriteLine($"{old.Count:N0} orders, {old.Sum(o => o.Total):N2} altogether, {By(old, o => o.At.ToString("yyyy-MM")).Count} months, {By(old, o => o.Customer).Count:N0} customers");
        foreach (var (name, make) in Mistakes().Prepend(("nothing wrong", o => o)))
        {
            var now = make(old).ToList(); var byId = now.ToLookup(x => x.Id); var bad = old.Count(o => { var n = byId[o.Id]; return n.Count() != 1 || Text(n.First()) != Text(o); });
            var r = new Random(7); var seen = 0; const int draws = 2_000; for (var d = 0; d < draws; d++) { for (var i = 0; i < 100; i++) { var o = old[r.Next(old.Count)]; var n = byId[o.Id]; if (n.Count() != 1 || Text(n.First()) != Text(o)) { seen++; break; } } }
            var sum = now.Sum(o => o.Total) - old.Sum(o => o.Total);
            Console.WriteLine($"{name,-40} wrong {bad,7:N0} | number {now.Count - old.Count,6:+#,0;-#,0;same} | sum {(sum == 0 ? "same" : $"{Money(sum)} ({100 * sum / old.Sum(o => o.Total):+0.000;-0.000}%)"),-22} | months {Differ(old, now, o => o.At.Year * 12 + o.At.Month),4} | status+currency {Differ(old, now, o => (o.Status, o.Currency)),2} | customers {Differ(old, now, o => o.Customer),6:N0} | 100 picked: seen in {100.0 * seen / draws,5:0.0}% (formula {100 * (1 - Math.Pow(1 - (double)bad / old.Count, 100)):0.0}%) | each row {bad:N0}");
        }
        // The one with UTC, looked at closely: who's affected?
        var utc = old.Where(o => TimeZoneInfo.ConvertTimeToUtc(o.At, berlin).Date != o.At.Date).ToList(); Console.WriteLine($"UTC: {utc.Count:N0} orders have got another day, {utc.Count(o => TimeZoneInfo.ConvertTimeToUtc(o.At, berlin).Month != o.At.Month):N0} another month. January 2026: {old.Where(o => o.At is { Year: 2026, Month: 1 }).Sum(o => o.Total):N2} becomes {old.Where(o => TimeZoneInfo.ConvertTimeToUtc(o.At, berlin) is { Year: 2026, Month: 1 }).Sum(o => o.Total):N2}");
        return Task.CompletedTask;
    }
    static string Text(Order o) => string.Create(CultureInfo.InvariantCulture, $"{o.Id}|{o.Customer}|{o.At:s}|{o.Status}|{o.Total}|{o.Currency}");

    /// <summary>One number for a whole table: CHECKSUM_AGG. 10,000 orders get the customer of another order. Does the number change?</summary>
    public static async Task Xor()
    {
        await Load.NewAsync(); await Crash.BookmarkAsync();
        const string all = "Id, CustomerId, OrderedAt, Status, Total, Currency", text = "CONCAT_WS('|', Id, CustomerId, CONVERT(char(19), OrderedAt, 126), Status, Total, Currency)";
        async Task<(int, decimal, decimal)> Look() => (await Db.OneAsync<int>(Db.New, $"SELECT CHECKSUM_AGG(BINARY_CHECKSUM({all})) FROM Orders"), await Db.OneAsync<decimal>(Db.New, $"SELECT SUM(CONVERT(decimal(38,0), BINARY_CHECKSUM({all}))) FROM Orders"), await Db.OneAsync<decimal>(Db.New, $"SELECT SUM(CONVERT(decimal(38,0), CONVERT(bigint, SUBSTRING(HASHBYTES('SHA2_256', {text}), 1, 8)))) FROM Orders"));
        var a = await Look(); await Db.RunAsync(Db.New, "WITH t AS (SELECT Id, CustomerId, ROW_NUMBER() OVER (ORDER BY Id) n FROM Orders WHERE Id BETWEEN 1500000 AND 1509999) UPDATE o SET CustomerId = b.CustomerId FROM Orders o JOIN t ON t.Id = o.Id JOIN t b ON b.n = (t.n % 10000) + 1");
        var b = await Look(); var moved = await Db.OneAsync<int>(Db.New, "SELECT count(*) FROM Orders n JOIN old.dbo.ORDH o ON o.ONO = n.Id WHERE o.CNO <> n.CustomerId");
        Console.WriteLine($"{moved:N0} orders belong to somebody else now\n  CHECKSUM_AGG(BINARY_CHECKSUM(...)):  {a.Item1} and {b.Item1}: {(a.Item1 == b.Item1 ? "the same, nothing noticed" : "different")}\n  sum of the BINARY_CHECKSUMs:         {a.Item2} and {b.Item2}: {(a.Item2 == b.Item2 ? "the same, nothing noticed" : "different")}\n  sum over SHA-256:                    {a.Item3} and {b.Item3}: {(a.Item3 == b.Item3 ? "the same, nothing noticed" : "different")}");
        await Db.RunAsync(Db.New, "INSERT Bookmark VALUES('x', 0, 0)");
    }

    /// <summary>Two sums, each right by itself, and what's between them.</summary>
    public static Task Net()
    {
        var old = Old; var sums = Db.Rows(Db.Old, "SELECT ONO, sum(AMOUNT) FROM ORDP GROUP BY ONO").ToDictionary(r => (int)r[0]!, r => (decimal)r[1]!); var known = Db.Rows(Db.Old, "SELECT CNO FROM CUST").Select(r => (int)r[0]!).ToHashSet(); decimal all = old.Sum(o => o.Total);
        void Line(string what, decimal d) => Console.WriteLine($"  {what,-60} {Money(d),14}  {100 * d / all:+0.00;-0.00}%");
        var gone = -old.Where(o => !known.Contains(o.Customer)).Sum(o => o.Total); var typed = old.Where(o => known.Contains(o.Customer)).Sum(o => (o.Total < 0 ? -1 : 1) * sums[o.Id] - o.Total); var minus = old.Where(o => known.Contains(o.Customer) && o.Total < 0).Sum(o => 2 * sums[o.Id]);
        Console.WriteLine($"old: {all:N2}"); Line("orders without a customer aren't there", gone); Line("totals worked out again from the lines", typed); Line("credit notes without their minus", minus); Line("altogether", gone + typed + minus); Line("without the credit notes", gone + typed); return Task.CompletedTask;
    }
}
