/// <summary>Nine accidents, five questions before the import. Which question notices which accident?</summary>
static class Guards
{
    record Night(DateTime Written, string[] Lines);
    public static void Run()
    {
        var now = new DateTime(2026, 5, 4, 3, 0, 0); var r = new Random(5);
        // Yesterday's file, and what changes in a normal night: 1 % of the prices.
        var yesterday = Articles.All.Where(a => !a.Name.Contains('\n')).ToList();
        var today = yesterday.Select(a => r.Next(100) == 0 ? a with { Price = Math.Round(a.Price * 1.04m, 2) } : a).ToList();
        string[] File(IReadOnlyCollection<Article> all) => Articles.Csv(all).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var good = File(today); var before = yesterday.ToDictionary(a => a.No, a => a.Price);
        var nights = new (string Name, Night? File)[]
        {
            ("a normal night", new(now.AddMinutes(-40), good)),
            ("no file at all", null),
            ("yesterday's file again", new(now.AddMinutes(-40).AddDays(-1), File(yesterday))),
            ("broken off in the middle", new(now.AddMinutes(-40), good[..30_001])),
            ("only the head and the end", new(now.AddMinutes(-40), [good[0], "ENDE;0"])),
            ("one warehouse is missing", new(now.AddMinutes(-40), File([.. today.Where((_, i) => i % 3 != 0)]))),
            ("prices a hundred times too high", new(now.AddMinutes(-40), File([.. today.Select(a => a with { Price = a.Price * 100 })]))),
            ("price and stock swapped", new(now.AddMinutes(-40), [.. good.Select((l, i) => { if (i == 0 || l.StartsWith("ENDE")) { return l; } var f = l.Split(';'); (f[^1], f[^2]) = (f[^2], f[^1]); return string.Join(';', f); })])),
            ("the price column has a new name", new(now.AddMinutes(-40), [good[0].Replace("Preis", "Preis EUR"), .. good[1..]])),
            ("a new column in the middle", new(now.AddMinutes(-40), [.. good.Select((l, i) => { if (l.StartsWith("ENDE")) { return l; } var f = l.Split(';').ToList(); f.Insert(f.Count - 2, i == 0 ? "Zoll" : "0"); return string.Join(';', f); })])),
        };
        // By name, counted from the back: some names have a semicolon in them, and this isn't about that.
        static int Back(Night n, string name) { var h = n.Lines[0].Split(';'); var i = Array.IndexOf(h, name); return i < 0 ? 0 : h.Length - i; }
        static decimal? Price(Night n, string line) => Back(n, "Preis") is > 0 and var b && line.Split(';') is var f && f.Length >= b && decimal.TryParse(f[^b], System.Globalization.NumberStyles.AllowDecimalPoint, Articles.House, out var p) ? p : null;
        var questions = new (string Name, Func<Night?, bool> Ok)[]
        {
            ("is it from tonight?", n => n is not null && now - n.Written < TimeSpan.FromHours(20)),
            ("is the end there?", n => n is not null && n.Lines[^1].StartsWith("ENDE;") && int.Parse(n.Lines[^1].Split(';')[1]) == n.Lines.Length - 2),
            ("about as many as yesterday?", n => n is not null && Math.Abs(n.Lines.Length - 2 - yesterday.Count) < yesterday.Count * .1),
            ("all my columns?", n => n is not null && Articles.Head.Split(';').All(n.Lines[0].Split(';').Contains)),
            ("have most prices stayed?", n => n is not null && Share(n) > .8),
        };
        double Share(Night n) { int same = 0, all = 0; foreach (var l in n.Lines) { if (before.TryGetValue(l.Split(';')[0], out var old)) { all++; if (Price(n, l) is { } p && Math.Abs(p - old) < old * .2m) { same++; } } } return all == 0 ? 0 : (double)same / all; }
        Console.WriteLine($"{"",-32}{string.Join("  ", questions.Select(q => q.Name))}");
        foreach (var (name, night) in nights) { Console.WriteLine($"{name,-32}{string.Join("  ", questions.Select(q => (q.Ok(night) ? "ok" : "STOP").PadRight(q.Name.Length)))}"); }
    }
}
