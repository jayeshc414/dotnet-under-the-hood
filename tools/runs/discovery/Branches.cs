using System.Diagnostics;

/// <summary>Seven customers, seven copies of the code, one mistake. Real git in a throwaway folder.</summary>
static class Branches
{
    const string Main = """
        static class Price
        {
            public static decimal Line(decimal price, int quantity, decimal discount)
            {
                var sum = price * quantity;
                sum -= sum * discount / 100;
                return Math.Round(sum, 2);
            }

            public static decimal Order(IEnumerable<(decimal Price, int Quantity, decimal Discount)> lines, decimal freight)
            {
                var sum = lines.Sum(l => Line(l.Price, l.Quantity, l.Discount));
                return sum + freight;
            }
        }
        """;
    // What each customer wanted, as somebody in a hurry would do it: straight into their copy.
    static readonly (string Name, Func<string, string> Change)[] Customers =
    [
        ("c1", s => s.Replace("return sum + freight;", "return sum >= 500 ? sum : sum + freight;")),
        ("c2", s => s.Replace("sum -= sum * discount / 100;", "sum -= sum * Math.Min(discount, 30) / 100;")),
        ("c3", s => s.Replace("return Math.Round(sum, 2);", "return Math.Round(sum * 20, 0) / 20;")),
        ("c4", s => s.Replace("return sum + freight;", "return sum + freight + 2.50m;")),
        ("c5", s => s.Replace("var sum = lines.Sum(l => Line(l.Price, l.Quantity, l.Discount));", "var sum = lines.Sum(l => Math.Round(l.Price * l.Quantity * (100 - l.Discount) / 100, 2));")),
        ("c6", s => s.Replace("sum -= sum * discount / 100;", "sum -= sum * discount / 100;\n        if (quantity >= 100) { sum *= 0.98m; }")),
        ("c7", s => s),
    ];
    const string Check = """

        // Half of 0.25 is 0.125: the books round that up to 0.13, C# rounds it to the even number.
        Console.WriteLine(Price.Order([(0.25m, 1, 50m)], 0m));

        """;
    // What has to come out for whom: c2 allows 30 % at most, c3 rounds to five cents, c4 charges 2.50 for each order.
    static readonly Dictionary<string, decimal> Expected = new() { ["main"] = 0.13m, ["c1"] = 0.13m, ["c2"] = 0.18m, ["c3"] = 0.15m, ["c4"] = 2.63m, ["c5"] = 0.13m, ["c6"] = 0.13m, ["c7"] = 0.13m };

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("uth-branches-").FullName;
        try
        {
            string Git(string args) { var p = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true })!; var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0 ? o : "!" + o; }
            var file = Path.Combine(dir, "shop.cs");
            Git("init -q -b main"); Git("config user.name run"); Git("config user.email run@example.invalid");
            File.WriteAllText(file, Check + Main + "\n"); Git("add ."); Git("commit -qm start");
            foreach (var (name, change) in Customers) { Git($"checkout -qb {name} main"); File.WriteAllText(file, Check + change(Main) + "\n"); Git("commit -qam wish --allow-empty"); }
            // The mistake: half a cent is rounded to the even number, and the customers' books round it up.
            Git("checkout -q main"); File.WriteAllText(file, Check + Main.Replace("return Math.Round(sum, 2);", "return Math.Round(sum, 2, MidpointRounding.AwayFromZero);") + "\n"); Git("commit -qam fix");
            Console.WriteLine("main, with the mistake corrected: " + Try(file, "main"));
            foreach (var (name, _) in Customers)
            {
                Git($"checkout -q {name}"); var merged = Git("merge -q --no-edit main"); var conflict = merged.StartsWith('!');
                Console.WriteLine($"{name}: {(conflict ? "conflict, somebody has to look at it" : "merged by itself, " + Try(file, name))}");
                if (conflict) { Git("merge --abort"); }
            }
        }
        finally { Directory.Delete(dir, true); }
        Console.WriteLine("one code for all, the wishes as settings:");
        foreach (var (name, rules) in Rules) { Console.WriteLine($"{name}: {Judge(Order([(0.25m, 1, 50m)], 0m, rules), name)}"); }
    }

    // The same wishes, once more: what a customer wants is data, and the code has one place for each kind of rule.
    record PriceRules(decimal? FreeFreightFrom = null, decimal? MaxDiscount = null, decimal? RoundTo = null, decimal Fee = 0, decimal? BulkFrom = null, decimal BulkDiscount = 0);
    static readonly (string Name, PriceRules Rules)[] Rules = [("c1", new(FreeFreightFrom: 500)), ("c2", new(MaxDiscount: 30)), ("c3", new(RoundTo: 0.05m)), ("c4", new(Fee: 2.50m)), ("c5", new()), ("c6", new(BulkFrom: 100, BulkDiscount: 2)), ("c7", new())];
    static decimal Line(decimal price, int quantity, decimal discount, PriceRules rules)
    {
        if (rules.MaxDiscount is { } most) { discount = Math.Min(discount, most); }
        var sum = price * quantity * (100 - discount) / 100;
        if (quantity >= rules.BulkFrom) { sum *= (100 - rules.BulkDiscount) / 100; }
        return rules.RoundTo is { } step ? Math.Round(sum / step, 0, MidpointRounding.AwayFromZero) * step : Math.Round(sum, 2, MidpointRounding.AwayFromZero);
    }
    static decimal Order(IEnumerable<(decimal Price, int Quantity, decimal Discount)> lines, decimal freight, PriceRules rules)
    {
        var sum = lines.Sum(l => Line(l.Price, l.Quantity, l.Discount, rules));
        return sum + (sum >= rules.FreeFreightFrom ? 0 : freight) + rules.Fee;
    }
    static string Judge(decimal answer, string name) => answer == Expected[name] ? $"right: {answer}" : $"wrong: {answer} instead of {Expected[name]}";
    static string Try(string file, string name)
    {
        var p = Process.Start(new ProcessStartInfo("dotnet", $"run {file}") { WorkingDirectory = Path.GetDirectoryName(file)!, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var o = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit();
        return decimal.TryParse(o, out var answer) ? Judge(answer, name) : o;
    }
}
