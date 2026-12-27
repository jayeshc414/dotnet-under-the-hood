using System.Text;

/// <summary>No separators, only places: 10 for the number, 24 for the name, 8 for the price in cents, 5 for the stock.</summary>
static class Fixed
{
    public static void Run()
    {
        var some = Articles.All.Where(a => a.Name.AsSpan().IndexOfAny(";\"\n") < 0).ToList();
        static string Row(Article a) => $"{a.No,-10}{a.Name,-24}{(int)(a.Price * 100):00000000}{a.Stock:00000}";
        var k = some.First(a => a.Name.StartsWith("Kühler")); var s = some.First(a => a.Name.StartsWith("Stoß")); var plain = some.First(a => a.Name.StartsWith("Lager"));
        foreach (var a in new[] { plain, k, s })
        {
            var utf8 = Encoding.UTF8.GetBytes(Row(a)); string Cut(int from, int n) => Encoding.UTF8.GetString(utf8, from, n);
            Console.WriteLine($"[{Row(a)}]  price {a.Price}   cut in bytes: name [{Cut(10, 24)}] price [{Cut(34, 8)}] = {(int.TryParse(Cut(34, 8), out var c) ? (c / 100m).ToString("0.00") : "an error")}");
        }
        int right = 0, wrong = 0, error = 0;
        foreach (var a in some) { var b = Encoding.UTF8.GetBytes(Row(a)); if (!int.TryParse(Encoding.UTF8.GetString(b, 34, 8), out var c)) { error++; } else if (c / 100m == a.Price) { right++; } else { wrong++; } }
        Console.WriteLine($"{some.Count:N0} rows, cut in bytes although they were padded in letters: {right:N0} right, {wrong:N0} with a wrong price and no error, {error} with an error");
        Console.WriteLine($"cut in letters: {some.Count(a => decimal.Parse(Row(a).AsSpan(34, 8)) / 100 == a.Price):N0} right");
    }
}
