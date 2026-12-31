using System.Globalization;

/// <summary>Lines of code that everybody has written, in every country and language that .NET knows. What they give depends on the ICU library of the system.</summary>
static class Cultures
{
    public static Task Run()
    {
        var all = CultureInfo.GetCultures(CultureTypes.SpecificCultures); var day = new DateTime(2026, 10, 6, 14, 5, 0); Console.WriteLine($"{all.Length} countries and languages; expected is what a file or another program wants");
        (string Code, string Expected, Func<string> Does)[] lines =
        [
            ("12.5m.ToString()", "12.5", () => 12.5m.ToString()), ("(-3).ToString()", "-3", () => (-3).ToString()), ("day.ToString(\"yyyy-MM-dd\")", "2026-10-06", () => day.ToString("yyyy-MM-dd")), ("day.ToString(\"HH:mm\")", "14:05", () => day.ToString("HH:mm")), ("day.ToString(\"MM/dd/yyyy\")", "10/06/2026", () => day.ToString("MM/dd/yyyy")),
            ("\"FILE\".ToLower()", "file", () => "FILE".ToLower()), ("decimal.Parse(\"12.5\")", "12.5", () => decimal.Parse("12.5").ToString(CultureInfo.InvariantCulture)), ("DateTime.Parse(\"05/06/2026\")", "2026-05-06", () => DateTime.Parse("05/06/2026").ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("1234.5m.ToString(\"N1\")", "1,234.5", () => 1234.5m.ToString("N1")), ("1234567.ToString()", "1234567", () => 1234567.ToString()),
        ];
        foreach (var (code, expected, does) in lines)
        {
            int other = 0, error = 0; var examples = new Dictionary<string, string>();
            foreach (var c in all) { CultureInfo.CurrentCulture = c; try { var got = does(); if (got != expected) { other++; examples.TryAdd(got, c.Name); } } catch (FormatException) { error++; examples.TryAdd("an error", c.Name); } }
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; Console.WriteLine($"   {code,-32} something else in {other,3}, an error in {error,3}   {string.Join("   ", examples.Take(5).Select(e => $"{e.Value}: {e.Key}"))}");
        }
        // which few of them find everything, in a test?
        var finds = all.ToDictionary(c => c.Name, c => { CultureInfo.CurrentCulture = c; return Enumerable.Range(0, lines.Length).Where(i => { try { return lines[i].Does() != lines[i].Expected; } catch (FormatException) { return true; } }).ToHashSet(); }); CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; var toFind = finds.Values.SelectMany(f => f).ToHashSet();
        foreach (var n in new[] { "en-US", "en-IN", "de-DE", "sv-SE", "da-DK", "fi-FI", "tr-TR", "th-TH", "ar-SA" }) { Console.WriteLine($"   {n} finds {finds[n].Count} of {toFind.Count}: {string.Concat(Enumerable.Range(0, lines.Length).Where(toFind.Contains).Select(i => finds[n].Contains(i) ? 'x' : '.'))}"); }
        var two = all.SelectMany(a => all.Where(b => string.CompareOrdinal(a.Name, b.Name) < 0 && finds[a.Name].Union(finds[b.Name]).Count() == toFind.Count).Select(b => $"{a.Name}+{b.Name}")).ToArray(); Console.WriteLine($"   two that find all of them: {two.Length} pairs {string.Join(", ", two.Take(4))}; fi-FI, tr-TR and th-TH together: {finds["fi-FI"].Union(finds["tr-TR"]).Union(finds["th-TH"]).Count()} of {toFind.Count}");
        foreach (var n in new[] { "th-TH", "ar-SA", "sv-SE", "tr-TR", "da-DK", "en-IN" }) { CultureInfo.CurrentCulture = new(n); Console.WriteLine($"   {n}: {day:yyyy-MM-dd}  {day:HH:mm}  {-3}  {"FILE".ToLower()}  {12.5m}  {1234567.5m:N1}   minus is U+{(int)CultureInfo.CurrentCulture.NumberFormat.NegativeSign[^1]:X4}"); }
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; var minus = all.GroupBy(c => c.NumberFormat.NegativeSign).ToDictionary(g => g.Key, g => g.Count()); Console.WriteLine($"   the minus sign: {string.Join(", ", minus.OrderByDescending(m => m.Value).Select(m => $"{string.Join('+', m.Key.Select(x => $"U+{(int)x:X4}"))} in {m.Value}"))}");
        CultureInfo.CurrentCulture = new("sv-SE"); var note = $"K-20418;{-3};{12.5m.ToString(CultureInfo.InvariantCulture)}"; CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; try { Console.WriteLine(int.Parse(note.Split(';')[1])); } catch (FormatException e) { Console.WriteLine($"   a credit note from Sweden, read here: {note}  ->  {e.Message}"); }
        return Task.CompletedTask;
    }
}
