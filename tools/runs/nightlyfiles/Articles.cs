using System.Globalization;
using System.Text;

record Article(string No, string Name, string Unit, decimal Price, int Stock);

/// <summary>48,000 made-up articles, and the file that the old system writes about them every night.</summary>
static class Articles
{
    static readonly string[] Names = ["Ölfilter", "Kühler", "Stoßdämpfer", "Schraube", "Dichtung", "Keilriemen", "Lager", "Bolzen", "Zündkerze", "Kupplung", "Blinker", "Hydraulikschlauch", "Zahnrad", "Federring", "Spiegel", "Gummimatte", "Sitz", "Scheibenwischer"];
    public static readonly List<Article> All = Make();
    static List<Article> Make()
    {
        var r = new Random(2026); var all = new List<Article>();
        for (var i = 0; i < 48_000; i++)
        {
            var name = $"{Names[r.Next(Names.Length)]} {r.Next(10, 900)}";
            var dice = r.NextDouble();
            if (dice < .008) { name += "; lang"; } else if (dice < .014) { name += $" {r.Next(1, 5)}/{r.Next(2, 9)}\""; } else if (dice < .015) { name += "\nAuslauf"; }
            all.Add(new($"AB-{10000 + i}", name, r.Next(5) == 0 ? "SET" : "STK", Math.Round((decimal)(r.NextDouble() * r.NextDouble() * 400 + .2), 2), r.Next(0, 400)));
        }
        return all;
    }

    public static readonly CultureInfo House = CultureInfo.GetCultureInfo("de-DE");
    static string Quote(string s) => s.AsSpan().IndexOfAny(";\"\n") < 0 ? s : '"' + s.Replace("\"", "\"\"") + '"';
    public static string Row(Article a) => string.Create(House, $"{a.No};{Quote(a.Name)};{a.Unit};{a.Price:0.00};{a.Stock}");
    public const string Head = "ArtNr;Bezeichnung;Einheit;Preis;Bestand";
    public static string Csv(IReadOnlyCollection<Article>? some = null, bool end = true)
    {
        some ??= All; var b = new StringBuilder(Head).Append("\r\n");
        foreach (var a in some) { b.Append(Row(a)).Append("\r\n"); }
        if (end) { b.Append($"ENDE;{some.Count}\r\n"); }
        return b.ToString();
    }
}
