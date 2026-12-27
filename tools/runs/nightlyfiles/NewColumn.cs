using System.Globalization;
using CsvHelper;

/// <summary>
/// The other side has added a column for dangerous goods. The old program over there leaves out what's empty at the end of a line, so only
/// batteries and spray cans have six fields. Our import skips every line that hasn't got five, and says "success".
/// </summary>
static class NewColumn
{
    static readonly (string Name, decimal Price, string Un)[] dangerous = [("Batterie 74 Ah", 89.90m, "UN 2794"), ("Bremsenreiniger 500 ml", 3.95m, "UN 1950"), ("Zinkspray 400 ml", 7.80m, "UN 1950"), ("Kettenspray 300 ml", 6.45m, "UN 1950")];

    static List<(Article A, string Un)> Goods()
    {
        var r = new Random(7); var which = Enumerable.Range(0, Articles.All.Count).OrderBy(_ => r.Next()).Take(3112).ToHashSet();
        return [.. Articles.All.Select((a, i) => which.Contains(i) ? dangerous[r.Next(dangerous.Length)] is var d ? (a with { Name = d.Name, Price = d.Price }, d.Un) : default : (a, ""))];
    }
    static string File(List<(Article A, string Un)> all, bool column) =>
        $"{Articles.Head}{(column ? ";UNNr" : "")}\r\n{string.Concat(all.Select(x => Articles.Row(x.A) + (column && x.Un != "" ? $";{x.Un}" : "") + "\r\n"))}ENDE;{all.Count}\r\n";

    public static void Run()
    {
        var all = Goods(); var before = File(all, false); var now = File(all, true); var shop = new Dictionary<string, Article>();
        Console.WriteLine("three lines of the new file:"); foreach (var l in now.Split("\r\n").Take(400).Where((l, i) => i == 0 || l.Contains("UN ") || i == 3).Take(4)) { Console.WriteLine($"  {l}"); }

        Console.WriteLine("\nthe old import"); Old(before, shop, "last week's file"); var missing = all.Select(x => x.A).Where(a => !shop.ContainsKey(a.No)).ToList();
        Console.WriteLine($"      but the file has {all.Count:N0}. {missing.Count} have never been in the shop: {string.Join(", ", missing.GroupBy(a => a.Name.Contains(';') ? "a semicolon in the name" : a.Name.Contains('\n') ? "a line break in the name" : "?").Select(g => $"{g.Count()} have {g.Key}"))}");
        var names = all.ToDictionary(x => x.A.No, x => x.A.Name); var wrong = shop.Values.Where(a => names[a.No] != a.Name).ToList();
        Console.WriteLine($"      and {wrong.Count} are there with a wrong name: {names[wrong[0].No]} became {wrong[0].Name}");
        Old(now, shop, "tonight's file");

        Console.WriteLine("\nthe new import"); shop.Clear();
        New(before, shop, "last week's file"); New(now, shop, "tonight's file");
        var lines = now.Split("\r\n"); for (var i = 0; i < 12; i++) { lines[100 + i * 50] = lines[100 + i * 50].Replace(";STK;", ";STK;;").Replace(";SET;", ";SET;;"); } New(string.Join("\r\n", lines), shop, "with 12 broken lines");
        New(string.Join("\r\n", now.Split("\r\n").Where((_, i) => i is < 5000 or > 5200)), shop, "with a hole in it");
        New(now.Replace("ArtNr;Bezeichnung;Einheit;Preis;", "ArtNr;Bezeichnung;Einheit;Nettopreis;"), shop, "a column renamed");
    }

    // As it was written two years ago. The check was meant for the last line.
    static void Old(string file, Dictionary<string, Article> shop, string what)
    {
        var seen = new HashSet<string>();
        foreach (var line in file.Split("\r\n").Skip(1))
        {
            var f = line.Split(';');
            if (f.Length != 5) { continue; }
            shop[f[0]] = new(f[0], f[1].Trim('"'), f[2], decimal.Parse(f[3], Articles.House), int.Parse(f[4])); seen.Add(f[0]);
        }
        var gone = shop.Keys.Where(k => !seen.Contains(k)).ToList(); foreach (var k in gone) { shop.Remove(k); }
        Console.WriteLine($"  {what,-22} success: {seen.Count:N0} articles imported, {gone.Count:N0} removed");
    }

    static readonly string[] needed = ["ArtNr", "Bezeichnung", "Einheit", "Preis", "Bestand"];
    static readonly CsvReaderOptions strict = new() { Separator = ';', FormatProvider = Articles.House, FieldCountMismatch = CsvFieldCountHandling.Allow, MissingField = CsvMissingFieldHandling.Throw, MalformedData = CsvMalformedDataHandling.Throw };
    static Article Read(CsvReader csv) => new(csv.GetString("ArtNr"), csv.GetString("Bezeichnung"), csv.GetString("Einheit"), csv["Preis"].Parse<decimal>(), csv["Bestand"].Parse<int>());
    static void New(string file, Dictionary<string, Article> shop, string what)
    {
        int added = 0, changed = 0, same = 0; var refused = new List<string>(); var next = new Dictionary<string, Article>(); int? promised = null;
        using var csv = CsvReader.Create(new StringReader(file), strict); csv.ReadHeader();
        var lacking = needed.Except(csv.Headers).ToList(); var unknown = csv.Headers.Except(needed).ToList();
        if (lacking.Count > 0) { Console.WriteLine($"  {what,-22} STOPPED: no column {string.Join(", ", lacking)}. The shop stays as it is"); return; }
        while (csv.Read())
        {
            var no = csv.GetString("ArtNr"); if (no == "ENDE") { promised = int.Parse(csv.GetString(1)); continue; }
            shop.TryGetValue(no, out var was); Article a;
            try { a = Read(csv); } catch (FormatException) { refused.Add(no); if (was is not null) { next[no] = was; } continue; }
            if (was is null) { added++; } else if (was == a) { same++; } else { changed++; }
            next[no] = a;
        }
        var sum = added + changed + same + refused.Count; var gone = shop.Keys.Count(k => !next.ContainsKey(k));
        var stop = promised != sum ? $"the file promises {promised:N0} and has {sum:N0}" : refused.Count > sum / 100 ? $"{refused.Count:N0} refused" : gone > Math.Max(50, shop.Count / 100) ? $"{gone:N0} would disappear" : null;
        if (stop is null) { shop.Clear(); foreach (var (k, a) in next) { shop[k] = a; } }
        Console.WriteLine($"  {what,-22} {(stop is null ? "" : $"STOPPED: {stop}. The shop stays as it is.  ")}{sum:N0} lines = {added:N0} new + {changed:N0} changed + {same:N0} the same + {refused.Count} refused{(refused.Count > 0 ? $" ({string.Join(", ", refused.Take(2))}, …)" : "")}{(unknown.Count > 0 ? $"; a column that we don't know: {string.Join(", ", unknown)}" : "")}");
    }
}
