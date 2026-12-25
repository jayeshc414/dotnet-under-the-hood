namespace NoSqlLab;

/// <summary>Models, nothing is measured here. The limits come from the documentation of Azure Cosmos DB: at most 10,000 request units a second for each physical partition, 1 RU for reading 1 KB by its key, about 5 to 7 for writing it, at least about 2.5 for each partition a question has to look into.</summary>
static class Partitions
{
    const double Limit = 10_000, WriteCost = 7;
    static uint Hash(string s) { var h = 2166136261; foreach (var c in s) { h = (h ^ c) * 16777619; } h ^= h >> 15; h *= 2246822507; h ^= h >> 13; h *= 3266489909; return h ^ (h >> 16); }

    public static void Run()
    {
        const int partitions = 4, perSecond = 4_000, seconds = 10; var random = new Random(7);
        Console.WriteLine($"{partitions} physical partitions with {Limit:N0} RU/s each, {perSecond:N0} orders a second at {WriteCost} RU = {perSecond * WriteCost:N0} RU/s of {partitions * Limit:N0} paid for");
        (string Name, Func<int, string> Key)[] keys =
        [
            ("the day", _ => "2026-12-25"), ("the status", i => "open"), ("the country", i => random.NextDouble() switch { < .5 => "DE", < .75 => "FR", < .9 => "AT", _ => "CH" }),
            ("the shop (one has 60 %)", i => random.NextDouble() < .6 ? "shop-1" : "shop-" + random.Next(2, 2_000)), ("the shop and the customer", i => (random.NextDouble() < .6 ? "shop-1" : "shop-" + random.Next(2, 2_000)) + "/" + random.Next(100_000)), ("the order number", i => "order-" + i),
        ];
        foreach (var (name, key) in keys)
        {
            double saved = 0, refused = 0; var peak = new double[partitions]; var no = 0;
            for (var s = 0; s < seconds; s++)
            {
                var used = new double[partitions];
                for (var i = 0; i < perSecond; i++) { var p = Hash(key(no++)) % partitions; if (used[p] + WriteCost <= Limit) { used[p] += WriteCost; saved++; } else { refused++; } }
                for (var p = 0; p < partitions; p++) { peak[p] += used[p] / seconds; }
            }
            Console.WriteLine($"  {name,-28} saved {saved / seconds,6:N0} a second, {refused / (saved + refused):P0} get 429; load of the partitions: {string.Join(" ", peak.Select(p => $"{p / Limit,4:P0}"))}");
        }
        Console.WriteLine("one order of 1 KB, asked for in three ways, by the number of partitions:");
        foreach (var n in new[] { 1, 4, 20, 100 }) { Console.WriteLine($"  {n,3} partitions: read with id and key 1 RU; question with the key about 3 RU; question without the key at least {2.5 * n:0} RU"); }
    }

    /// <summary>A write in Europe is in Asia after 80 to 160 ms. How often does a user who's sent there see the old state?</summary>
    public static void Stale()
    {
        var random = new Random(7); const int n = 100_000;
        foreach (var after in new[] { 0, 50, 100, 150, 200 }) { var old = Enumerable.Range(0, n).Count(_ => after < 80 + random.NextDouble() * 80); Console.WriteLine($"  read {after,3} ms after the write, in the other region: {old * 100.0 / n,5:0.0} % see the old state; with the session token 0 %, because the answer has to be at least as new"); }
        // Strong over two regions: the write is only confirmed when the other side has it. 2 x round trip + 10 ms at p99, says the documentation.
        foreach (var rtt in new[] { 20, 90, 160 }) { Console.WriteLine($"  strong, regions {rtt} ms apart: a write takes up to {2 * rtt + 10} ms (p99), with session about 10"); }
    }
}
