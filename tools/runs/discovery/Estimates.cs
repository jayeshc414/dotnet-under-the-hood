/// <summary>Estimates as ranges: play the project through many times and look at the whole picture.</summary>
static class Estimates
{
    static readonly (string Name, double Best, double Likely, double Worst)[] Pieces =
    [
        ("list and search", 3, 4, 7), ("basket and order form", 4, 5, 9), ("sign-in with their accounts", 2, 3, 10), ("orders into the old system", 4, 7, 20),
        ("prices and stock", 3, 5, 14), ("installation in their data centre", 2, 4, 12), ("test with the order desk", 4, 6, 10),
    ];

    public static double Triangle(Random r, double a, double m, double b) => Triangle(r.NextDouble(), a, m, b);
    static double Triangle(double u, double a, double m, double b)
    {
        var cut = (m - a) / (b - a);
        return u < cut ? a + Math.Sqrt(u * (b - a) * (m - a)) : b - Math.Sqrt((1 - u) * (b - a) * (b - m));
    }

    public static void Run()
    {
        const int runs = 100_000; var r = new Random(1); var sums = new double[runs];
        for (var i = 0; i < runs; i++)
        {
            var days = Pieces.Select(p => Triangle(r, p.Best, p.Likely, p.Worst)).ToArray(); sums[i] = days.Sum();
            if (i < 4) { Console.WriteLine($"project {i + 1}: {string.Join(" + ", days.Select(d => $"{d:0}"))} = {sums[i]:0.0}"); }
        }
        Array.Sort(sums);
        Console.WriteLine($"added up: best {Pieces.Sum(p => p.Best)}, most likely {Pieces.Sum(p => p.Likely)}, worst {Pieces.Sum(p => p.Worst)} days");
        Console.WriteLine($"{runs:N0} projects: done within 34 days: {100.0 * sums.Count(s => s <= 34) / runs:0.0} %");
        foreach (var q in new[] { 5, 10, 25, 50, 75, 85, 95, 99 }) { Console.WriteLine($"  {q,2} of 100 within {sums[runs * q / 100],5:0.0} days"); }
        Console.WriteLine($"shortest {sums[0]:0.0}, longest {sums[^1]:0.0}");
        // The same pieces, but bad luck rarely comes alone: if the old system is worse than thought, everything that touches it takes longer.
        var linked = new double[runs]; const double rho = 0.6;
        for (var i = 0; i < runs; i++) { var shared = Claims.Normally(r); linked[i] = Pieces.Sum(p => Triangle(Below(Math.Sqrt(rho) * shared + Math.Sqrt(1 - rho) * Claims.Normally(r)), p.Best, p.Likely, p.Worst)); }
        Array.Sort(linked);
        Console.WriteLine($"with bad luck that comes together: middle {linked[runs / 2]:0.0}, 85 of 100 within {linked[runs * 85 / 100]:0.0}, 95 within {linked[runs * 95 / 100]:0.0}, done within 34 days {100.0 * linked.Count(s => s <= 34) / runs:0.0} %");
        Console.WriteLine("days     of 100 projects, each piece for itself | with bad luck that comes together");
        for (var d = 24; d < 80; d += 2) { double Of(double[] all) => 100.0 * all.Count(s => s >= d && s < d + 2) / runs; Console.WriteLine($"{d,2}-{d + 2,-3} {Of(sums),6:0.0} {Of(linked),6:0.0}"); }
    }

    /// <summary>Ten working days until the fair: what fits in?</summary>
    public static void Fair()
    {
        foreach (var (name, pieces) in new (string, (double Best, double Likely, double Worst)[])[]
        {
            ("everything", [.. Pieces.Select(p => (p.Best, p.Likely, p.Worst))]),
            ("search, basket, prices", [(3, 4, 7), (4, 5, 9), (3, 5, 14)]),
            ("order again, 20 customers", [(2, 3, 5), (1, 2, 4), (0.5, 1, 2), (0.5, 1, 1.5)]),   // order again, their prices once a night, two tablets, a list for the order desk
        })
        {
            const int runs = 100_000; var r = new Random(4); var sums = new double[runs];
            for (var i = 0; i < runs; i++) { sums[i] = pieces.Sum(p => Triangle(r, p.Best, p.Likely, p.Worst)); }
            Array.Sort(sums);
            Console.WriteLine($"{name,-28} added up {pieces.Sum(p => p.Likely),3} days, 1 in 2 within {sums[runs / 2]:0.0}, 85 of 100 within {sums[runs * 85 / 100]:0.0}, done in 10 days: {100.0 * sums.Count(s => s <= 10) / runs:0} of 100");
        }
    }

    /// <summary>The numbers behind the sliders: equal pieces, most likely 5 days each, at best 4.</summary>
    public static void Dial()
    {
        Console.WriteLine("pieces  worst case   added up   1 in 2   85 of 100");
        foreach (var n in new[] { 1, 4, 7, 12 })
        {
            foreach (var f in new[] { 1.5, 3, 5 })
            {
                var r = new Random(5); const int runs = 200_000; var s = new double[runs];
                for (var i = 0; i < runs; i++) { for (var k = 0; k < n; k++) { s[i] += Triangle(r, 4, 5, 5 * f); } }
                Array.Sort(s); Console.WriteLine($"{n,6}  {f,6:0.0}x   {5 * n,8}   {s[runs / 2],6:0.0}   {s[runs * 85 / 100],6:0.0}");
            }
        }
    }

    /// <summary>The share of a normal distribution below z (Abramowitz and Stegun 7.1.26).</summary>
    static double Below(double z)
    {
        var x = Math.Abs(z) / Math.Sqrt(2); var t = 1 / (1 + 0.3275911 * x);
        var erf = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return Math.Clamp(0.5 * (1 + Math.Sign(z) * erf), 1e-9, 1 - 1e-9);
    }

    public static void Parallel()
    {
        var r = new Random(3); const int runs = 200_000;
        foreach (var teams in new[] { 1, 2, 3, 4, 5, 8 })
        {
            var ok = 0; for (var i = 0; i < runs; i++) { var all = true; for (var t = 0; t < teams; t++) { all &= r.NextDouble() < 0.8; } if (all) { ok++; } }
            Console.WriteLine($"{teams} pieces at the same time, each on time in 80 of 100 cases: all on time in {100.0 * ok / runs:0} of 100 (0.8^{teams} = {Math.Pow(0.8, teams):0.00})");
        }
    }

    /// <summary>How many pieces a week does this team really finish? Forecast from what happened so far.</summary>
    public static void Forecast()
    {
        const int total = 30; int[] week = [1, 3, 2, 0, 3, 2, 4, 1, 3, 2, 3, 2, 4]; var done = 0;
        Console.WriteLine($"{total} pieces. Finished per week: {string.Join(", ", week)}");
        for (var w = 0; w <= week.Length; w++)
        {
            if (w > 0) { done += week[w - 1]; }
            if (done >= total) { Console.WriteLine($"week {w,2}: done {done}"); break; }
            // Before the first week there's only a guess: anything from one to four a week.
            int[] known = w == 0 ? [1, 2, 3, 4] : week[..w];
            if (w is 1 or 2) { continue; }   // one or two numbers say nothing yet
            var r = new Random(9); const int runs = 50_000; var end = new int[runs];
            for (var i = 0; i < runs; i++)
            {
                var left = total - done; var x = w; var mean = w == 0 ? 1 + 3 * r.NextDouble() : 0;
                while (left > 0 && x < 200) { left -= w == 0 ? (r.NextDouble() < mean - Math.Floor(mean) ? (int)mean + 1 : (int)mean) : known[r.Next(known.Length)]; x++; }
                end[i] = x;
            }
            Array.Sort(end);
            Console.WriteLine($"week {w,2}: {done,2} done, end in week {end[runs * 10 / 100],2} to {end[runs * 90 / 100],2} (8 of 10 cases), middle {end[runs / 2],2}");
        }
    }
}
