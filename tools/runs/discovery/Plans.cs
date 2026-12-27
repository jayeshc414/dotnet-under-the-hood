/// <summary>What to do first: simulated projects, and every possible order of five pieces.</summary>
static class Plans
{
    record Piece(string Name, int Days, double Stops);
    // How likely it is that a piece can't be built the way it was planned. Assumptions, written down so that one can argue about them.
    static readonly Piece[] Pieces =
    [
        new("list and search", 6, 0.02), new("basket and order form", 8, 0.02), new("the look", 4, 0.01), new("mails and history", 5, 0.02),
        new("sign-in with their accounts", 5, 0.15), new("runs in their data centre", 4, 0.20), new("prices and stock from the old system", 7, 0.25), new("orders into the old system", 10, 0.30),
    ];

    /// <summary>100,000 projects: after how many days does the first thing turn up that upsets the plan?</summary>
    public static void Risks()
    {
        var easy = Pieces; var hard = Pieces.OrderByDescending(p => p.Stops).ToArray();
        Console.WriteLine($"{Pieces.Sum(p => p.Days)} days of work; the chance that at least one piece doesn't work as planned: {1 - Pieces.Aggregate(1.0, (a, p) => a * (1 - p.Stops)):P0}");
        foreach (var (name, order, tries) in new[] { ("the easy things first", easy, false), ("the risky things first", hard, false), ("one day each for the four risky ones, then build", hard, true) })
        {
            var r = new Random(42); var days = new List<int>(); const int projects = 100_000;
            for (var i = 0; i < projects; i++)
            {
                var stops = Pieces.ToDictionary(p => p, p => r.NextDouble() < p.Stops); var day = 0;
                if (tries) { foreach (var p in order.Take(4)) { day++; if (stops[p]) { days.Add(day); goto next; } } }
                // While building, it shows on the last day of the piece: when it's put together with the rest.
                foreach (var p in order) { day += p.Days; if (stops[p]) { days.Add(day); break; } }
                next:;
            }
            days.Sort();
            Console.WriteLine($"{name,-50} found on day {days[days.Count / 2],3} (middle), {days[days.Count * 9 / 10],3} (9 of 10), mean {days.Average(),5:0.0}");
        }
        Console.WriteLine("one after the other, easy first: " + string.Join(", ", Running(easy)));
        Console.WriteLine("one after the other, risky first: " + string.Join(", ", Running(hard)));
    }
    static IEnumerable<string> Running(Piece[] p) { var d = 0; foreach (var x in p) { d += x.Days; yield return $"{x.Name} {d}"; } }

    record Part(string Name, int Weeks, int Hours);
    static readonly Part[] Parts = [new("returns", 4, 12), new("prices and stock", 3, 25), new("order again", 2, 30), new("upload a yearly order", 2, 8), new("where is my order?", 1, 14)];

    /// <summary>Five pieces, each saves hours from the week it's live. Which order saves most in the first twelve weeks?</summary>
    public static void Order()
    {
        var all = Orders(Parts).Select(o => (Order: o, Saved: Saved(o))).OrderByDescending(x => x.Saved).ToList();
        Console.WriteLine($"{all.Count} possible orders, {Parts.Sum(p => p.Weeks)} weeks of work each");
        foreach (var (name, o) in new[] { ("the best one", all[0].Order), ("the worst one", all[^1].Order), ("as on the wish list", Parts), ("the most hours first", Parts.OrderByDescending(p => p.Hours).ToArray()), ("the shortest first", Parts.OrderBy(p => p.Weeks).ToArray()), ("the most hours per week of work first", Parts.OrderByDescending(p => (double)p.Hours / p.Weeks).ToArray()) })
        {
            Console.WriteLine($"{name,-40} {Saved(o),5} hours   {string.Join(" > ", o.Select(p => p.Name))}");
        }
        foreach (var p in Parts) { Console.WriteLine($"  {p.Name,-24} {p.Weeks} weeks, saves {p.Hours} hours a week, that is {(double)p.Hours / p.Weeks:0.0} per week of work"); }
    }
    static int Saved(Part[] o) { var week = 0; var sum = 0; foreach (var p in o) { week += p.Weeks; sum += p.Hours * (12 - week); } return sum; }
    static IEnumerable<T[]> Orders<T>(T[] a) { if (a.Length <= 1) { yield return a; yield break; } for (var i = 0; i < a.Length; i++) { foreach (var rest in Orders(a.Where((_, k) => k != i).ToArray())) { yield return [a[i], .. rest]; } } }

    /// <summary>Fourteen wishes, "only half a day" each. Building is one part of it.</summary>
    public static void Wishes()
    {
        (string What, double Best, double Likely, double Worst)[] parts = [("build", 0.3, 0.5, 2.0), ("test, with everything around it", 0.1, 0.25, 1.0), ("handbook, installing, explaining", 0.1, 0.2, 0.6)];
        var r = new Random(11); const int runs = 100_000; var sums = new double[runs]; var one = new double[runs];
        for (var i = 0; i < runs; i++) { for (var w = 0; w < 14; w++) { var d = parts.Sum(p => Estimates.Triangle(r, p.Best, p.Likely, p.Worst)); sums[i] += d; if (w == 0) { one[i] = d; } } }
        Array.Sort(sums); Array.Sort(one);
        Console.WriteLine($"one wish: said 0.5 days, middle {one[runs / 2]:0.0}, 85 of 100 within {one[runs * 85 / 100]:0.0}");
        Console.WriteLine($"fourteen: said {14 * 0.5:0} days, middle {sums[runs / 2]:0.0}, 85 of 100 within {sums[runs * 85 / 100]:0.0}");
        for (var n = 2; n <= 14; n += 2) { Console.WriteLine($"  after {n,2} wishes: {n * one.Average():0.0} days"); }
    }
}
