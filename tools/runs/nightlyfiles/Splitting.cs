using CsvHelper;

/// <summary>Cutting at each semicolon, or reading like somebody who knows quotation marks.</summary>
static class Splitting
{
    public static void Run()
    {
        var text = Articles.Csv(end: false); var truth = Articles.All.ToDictionary(a => a.No);
        foreach (var a in Articles.All.Where(a => a.Name.AsSpan().IndexOfAny(";\"\n") >= 0).OrderBy(a => a.Name.Length).DistinctBy(a => a.Name.Contains(';') ? 1 : a.Name.Contains('"') ? 2 : 3)) { Console.WriteLine($"  {Articles.Row(a).Replace("\n", "⏎")}"); }
        int good = 0, thrown = 0, silent = 0, lines = 0;
        foreach (var line in text.Split("\r\n").Skip(1).Where(l => l != ""))
        {
            foreach (var one in line.Split('\n'))
            {
                lines++; var f = one.Split(';');
                try { var a = new Article(f[0], f[1], f[2], decimal.Parse(f[3], Articles.House), int.Parse(f[4])); if (truth.TryGetValue(a.No, out var t) && t == a) { good++; } else { silent++; } } catch (Exception) { thrown++; }
            }
        }
        Console.WriteLine($"Split(';'):  {good:N0} right, {thrown:N0} lines with an error, {silent:N0} wrong without an error");
        // Strict on purpose: the separator is given and not guessed, a missing or an extra field is an error.
        var strict = new CsvReaderOptions { Separator = ';', FormatProvider = Articles.House, FieldCountMismatch = CsvFieldCountHandling.Throw, MissingField = CsvMissingFieldHandling.Throw, MalformedData = CsvMalformedDataHandling.Throw };
        using var csv = CsvReader.Create(new StringReader(text), strict); int ok = 0, bad = 0;
        while (csv.Read()) { var a = new Article(csv.GetString("ArtNr"), csv.GetString("Bezeichnung"), csv.GetString("Einheit"), csv["Preis"].Parse<decimal>(), csv["Bestand"].Parse<int>()); if (truth[a.No] == a) { ok++; } else { bad++; } }
        Console.WriteLine($"a CSV reader: {ok:N0} right, {bad} wrong");
    }
}
