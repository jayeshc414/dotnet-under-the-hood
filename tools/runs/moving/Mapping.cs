using System.Diagnostics;
using System.Globalization;
using System.Text;

/// <summary>From the old fields to the new ones. What the customer has decided is data, and what nobody has decided goes aside, with a reason.</summary>
static class Mapping
{
    public sealed record Customer(int OldNo, string Name, string Street, string Zip, string City, string Country, string? Phone, List<string> Emails, DateOnly? Since, string Status, bool Blocked, int PaymentDays, bool Prepayment, string? Remark);
    public sealed record Aside(int OldNo, string Field, string? Says, string Why);

    public static readonly Dictionary<string, string> Countries = new() { ["D"] = "DE", ["DE"] = "DE", ["GER"] = "DE", ["Deu"] = "DE", ["BRD"] = "DE", ["A"] = "AT", ["AT"] = "AT", ["CH"] = "CH", ["NL"] = "NL" };
    public static readonly Dictionary<short, string> States = new() { [1] = "active", [2] = "on hold", [9] = "closed" };
    static readonly HashSet<string> nothing = new(StringComparer.OrdinalIgnoreCase) { "keine", "x@x.de", "-" };

    public static (Customer? Ok, Aside? Aside) Map(Cust c, Action<string>? count = null)
    {
        void Hit(string rule) => count?.Invoke(rule); Aside No(string field, string? says, string why) => new(c.No, field, says, why);
        var zip = c.Zip; if (zip.StartsWith("D-")) { zip = zip[2..]; Hit("ZIP: D- taken off"); }
        string country; if (c.Ctry != "") { if (!Countries.TryGetValue(c.Ctry, out country!)) { return (null, No("CTRY", c.Ctry, "unknown country")); } if (country != c.Ctry) { Hit("CTRY: D, GER, BRD … become DE, A becomes AT"); } } else { country = "DE"; Hit("CTRY: empty means DE"); }
        if (country == "DE" && zip.Length == 4) { zip = "0" + zip; Hit("ZIP: the lost zero put back"); }
        DateOnly? since = null;
        if (c.Created is null or "" or "00.00.0000") { Hit("CREATED: 00.00.0000 and empty mean unknown"); }
        else if (DateOnly.TryParseExact(c.Created, ["dd.MM.yyyy", "dd.MM.yy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d <= DateOnly.FromDateTime(OldSystem.Today)) { since = d; if (c.Created.Length == 8) { Hit("CREATED: a year with two digits"); } }
        else { return (null, No("CREATED", c.Created, "no such day, or in the future")); }
        if (c.Stat is not { } stat || !States.TryGetValue(stat, out var status)) { return (null, No("STAT", c.Stat?.ToString(), "nobody knows what it means")); }
        var blocked = c.Block is "X" or "x" or "J"; if (c.Block is "x" or "J") { Hit("BLOCK: X, x and J mean blocked"); }
        var pre = c.Terms == 999; if (pre) { Hit("TERMS: 999 means prepayment"); } if (c.Remark?.Contains("VORKASSE") == true) { if (!pre) { Hit("REMARK: 'only prepayment' becomes a field"); } pre = true; }
        var mails = (c.Email ?? "").Split([';', ' '], StringSplitOptions.RemoveEmptyEntries).Where(m => !nothing.Contains(m)).ToList(); if (c.Email is not null && mails.Count != 1) { Hit(mails.Count == 0 ? "EMAIL: 'keine' and x@x.de mean none" : "EMAIL: two addresses, two contacts"); }
        return (new(c.No, string.Join(' ', c.Name1.Split(' ', StringSplitOptions.RemoveEmptyEntries)), c.Street, zip, c.City, country, c.Phone, mails, since, status, blocked, pre ? 0 : c.Terms, pre, c.Remark), null);
    }
    public static List<Cust> Load() => [.. Db.Rows(Db.Old, "SELECT CNO, NAME1, STREET, ZIP, CITY, CTRY, PHONE, EMAIL, CREATED, STAT, BLOCK, TERMS, REMARK, CHANGED FROM CUST ORDER BY CNO").Select(r => new Cust((int)r[0]!, 0, (string)r[1]!, null, (string)r[2]!, (string)r[3]!, (string)r[4]!, (string?)r[5] ?? "", (string?)r[6], (string?)r[7], (string?)r[8], (short?)r[9], (string?)r[10], (short)r[11]!, (string?)r[12], (DateTime)r[13]!))];

    public static Task Run()
    {
        var all = Load(); var rules = new Dictionary<string, int>(); var aside = new List<Aside>(); var good = new List<Customer>(); var tests = 0; var w = Stopwatch.StartNew();
        foreach (var c in all) { if (c.City == "Testhausen") { tests++; continue; } var (ok, no) = Map(c, r => rules[r] = rules.GetValueOrDefault(r) + 1); if (ok is not null) { good.Add(ok); } else { aside.Add(no!); } }
        Console.WriteLine($"{all.Count:N0} rows = {good.Count:N0} taken over + {aside.Count} put aside + {tests} tests left out   ({w.ElapsedMilliseconds} ms)");
        foreach (var (r, n) in rules.OrderByDescending(p => p.Value)) { Console.WriteLine($"  {n,6:N0}  {r}"); }
        Console.WriteLine("put aside:"); foreach (var g in aside.GroupBy(a => (a.Field, a.Why)).OrderByDescending(g => g.Count())) { Console.WriteLine($"  {g.Count(),6:N0}  {g.Key.Field}: {g.Key.Why}, for example {string.Join(", ", g.Take(2).Select(a => $"{a.OldNo} says {a.Says ?? "nothing"}"))}"); }
        var guessed = all.Count(c => c.Stat is null or 3); var active = all.Where(c => c.Stat is null or 3).Select(c => c.No).ToHashSet(); var orders = Db.Rows(Db.Old, "SELECT CNO, count(*) FROM ORDH GROUP BY CNO").Where(r => active.Contains((int)r[0]!)).Sum(r => (int)r[1]!);
        Console.WriteLine($"with 'default: active' instead: {guessed} customers would be active without anybody having said so, with {orders:N0} orders");
        Console.WriteLine($"without looking at REMARK: {all.Count(c => c.Remark?.Contains("VORKASSE") == true && c.Terms != 999)} customers who may only pay in advance get an invoice again; 999 read as days: {all.Count(c => c.Terms == 999)} may pay after {OldSystem.Today.AddDays(999):MMMM yyyy}");
        Console.WriteLine($"names that are exactly 40 long, so probably cut off: {all.Count(c => c.Name1.Length == 40)}, for example {all.First(c => c.Name1.Length == 40).Name1}");
        return Task.CompletedTask;
    }

    /// <summary>"Price per 100 pieces": what if the new system only has a price for one, with two decimals?</summary>
    public static Task Price()
    {
        foreach (var digits in new[] { 2, 3, 4 })
        {
            decimal old = 0, now = 0; int lines = 0, wrong = 0; (decimal Off, string Text) worst = default;
            foreach (var r in Db.Rows(Db.Old, "SELECT QTY, PRICE, PER, DISC, AMOUNT FROM ORDP WHERE PER = 100"))
            {
                var (qty, price, disc, amount) = ((decimal)r[0]!, (decimal)r[1]!, (decimal)r[3]!, (decimal)r[4]!); var one = Math.Round(price / 100, digits, MidpointRounding.AwayFromZero); var again = Math.Round(qty * one * (1 - disc / 100), 2, MidpointRounding.AwayFromZero);
                lines++; old += amount; now += again; if (again != amount) { wrong++; } if (Math.Abs(again - amount) > worst.Off) { worst = (Math.Abs(again - amount), $"{qty:0} pieces at {price:0.00} for 100: {amount:N2} becomes {again:N2}"); }
            }
            Console.WriteLine($"price for one with {digits} decimals: {wrong,7:N0} of {lines:N0} lines have a new amount; altogether {old:N2} becomes {now:N2}{(wrong > 0 ? $"; the worst: {worst.Text}" : "")}");
        }
        return Task.CompletedTask;
    }

    /// <summary>The move is rehearsed, again and again. Does a customer keep their number in the new system?</summary>
    public static Task Again()
    {
        var all = Load(); static Guid Named(string s) { var h = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)); return new Guid(h.AsSpan(0, 16)); }
        foreach (var (how, make) in new (string, Func<int, int, Guid>)[] { ("a new Guid each time", (_, _) => Guid.NewGuid()), ("made out of the old number", (no, _) => Named($"customer/{no}")) })
        {
            var first = all.Select((c, i) => (c.No, Id: make(c.No, i))).ToDictionary(x => x.No, x => x.Id); var second = all.Select((c, i) => (c.No, Id: make(c.No, i))).ToDictionary(x => x.No, x => x.Id);
            Console.WriteLine($"{how,-28} rehearsal 1 and 2: {first.Count(p => second[p.Key] != p.Value):N0} of {first.Count:N0} customers have got another id. Customer 10000: {first.First().Value} and {second.First().Value}");
        }
        return Task.CompletedTask;
    }
}

/// <summary>The same company twice: which rule finds how many, and which one throws two different companies together? We know the truth, because we've made them up.</summary>
static class Twins
{
    static readonly string[] forms = [" gmbh & co. kg", " gmbh & co kg", " gmbh", " kg", " ohg", " e.k."];
    public static string Plain(string s)
    {
        s = " " + string.Join(' ', s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " "; s = s.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss").Replace(" & ", " und ").Replace(" gmbh und co. kg", ""); if (s.StartsWith(" fa. ")) { s = s[4..]; }
        s = s.TrimEnd(); foreach (var f in forms) { if (s.EndsWith(f)) { s = s[..^f.Length]; break; } } return new string([.. s.Where(char.IsLetterOrDigit)]);
    }
    static string Digits(string? s) => new([.. (s ?? "").Where(char.IsDigit)]);
    static int Distance(string a, string b) { if (Math.Abs(a.Length - b.Length) > 2) { return 9; } var d = new int[b.Length + 1]; for (var j = 0; j <= b.Length; j++) { d[j] = j; } for (var i = 1; i <= a.Length; i++) { var before = d[0]; d[0] = i; for (var j = 1; j <= b.Length; j++) { var t = d[j]; d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), before + (a[i - 1] == b[j - 1] ? 0 : 1)); before = t; } } return d[^1]; }

    /// <summary>What a too simple rule would do: the same plain name and postcode, so it's the same company. Here are the ones it gets wrong.</summary>
    public static Dictionary<int, int> Wrong()
    {
        var there = Mapping.Load().Select(c => c.No).ToHashSet(); var all = OldSystem.Customers.Where(c => there.Contains(c.No) && c.City != "Testhausen"); var d = new Dictionary<int, int>();
        foreach (var g in all.GroupBy(c => $"{Plain(c.Name1)}|{c.Zip.Replace("D-", "").PadLeft(5, '0')}").Where(g => g.Select(c => c.Real).Distinct().Count() > 1)) { var keep = g.First(); foreach (var c in g.Where(c => c.Real != keep.Real)) { d[c.No] = keep.No; } }
        return d;
    }

    public static Task Run()
    {
        var there = Mapping.Load().Select(c => c.No).ToHashSet(); var all = OldSystem.Customers.Where(c => there.Contains(c.No) && c.City != "Testhausen").ToList(); static string Zip(Cust c) => c.Zip.Replace("D-", "").PadLeft(5, '0');
        var truth = all.GroupBy(c => c.Real).Sum(g => g.Count() * (g.Count() - 1) / 2); Console.WriteLine($"{all.Count:N0} customers, {all.Select(c => c.Real).Distinct().Count():N0} different companies. {truth} pairs are the same company");
        var plain = all.ToDictionary(c => c.No, c => Plain(c.Name1)); var ways = new (string Name, Func<Cust, IEnumerable<string>> Keys, bool Near)[]
        {
            ("the same name and postcode, letter by letter", c => [$"{c.Name1}|{c.Zip}"], false),
            ("name without GmbH, Fa., ü and ue; postcode", c => [$"{plain[c.No]}|{Zip(c)}"], false),
            ("only the name, without GmbH, Fa., ü and ue", c => [plain[c.No]], false),
            ("the same e-mail address", c => c.Email is null or "keine" ? [] : [c.Email.ToLowerInvariant()], false),
            ("the same e-mail address, but not x@x.de", c => c.Email is null or "keine" or "x@x.de" ? [] : [c.Email.ToLowerInvariant()], false),
            ("name and postcode, or e-mail, or phone", c => Three(c), false),
            ("and up to two typing errors in the name", c => Three(c), true),
        };
        IEnumerable<string> Three(Cust c) { yield return $"n|{plain[c.No]}|{Zip(c)}"; if (c.Email is not (null or "keine" or "x@x.de")) { yield return $"e|{c.Email.ToLowerInvariant()}"; } if (Digits(c.Phone).Length > 6) { yield return $"p|{Digits(c.Phone)}"; } }
        HashSet<(int, int)> before = [];
        foreach (var (name, keys, near) in ways)
        {
            var pairs = new HashSet<(int, int)>(); foreach (var g in all.SelectMany(c => keys(c).Select(k => (k, c))).GroupBy(x => x.k, x => x.c)) { var l = g.ToList(); for (var i = 0; i < l.Count; i++) { for (var j = i + 1; j < l.Count; j++) { pairs.Add((Math.Min(l[i].No, l[j].No), Math.Max(l[i].No, l[j].No))); } } }
            if (near) { foreach (var g in all.GroupBy(Zip)) { var l = g.OrderBy(c => plain[c.No], StringComparer.Ordinal).ToList(); for (var i = 0; i < l.Count; i++) { for (var j = i + 1; j < l.Count; j++) { if (Distance(plain[l[i].No], plain[l[j].No]) <= 2) { pairs.Add((Math.Min(l[i].No, l[j].No), Math.Max(l[i].No, l[j].No))); } } } } }
            var real = all.ToDictionary(c => c.No, c => c.Real); var right = pairs.Count(p => real[p.Item1] == real[p.Item2]); var names = all.ToDictionary(c => c.No, c => $"{c.Name1}, {c.City}");
            Console.WriteLine($"{name,-46} finds {right,4} of {truth} ({100.0 * right / truth,3:0}%), and {pairs.Count - right,6:N0} wrong ones{(pairs.Count - right > 0 && pairs.FirstOrDefault(p => real[p.Item1] != real[p.Item2] && !before.Contains(p)) is { Item1: > 0 } w ? $", like {names[w.Item1]} = {names[w.Item2]}" : "")}"); before = pairs;
        }
        return Task.CompletedTask;
    }
}
