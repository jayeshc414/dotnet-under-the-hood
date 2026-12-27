using System.Diagnostics;
using System.Text;
using RedisClone.DataStructures;

static class Skipping
{
    static byte[] Name(string s) => Encoding.UTF8.GetBytes(s);

    static readonly (string Name, double Score)[] Players =
        [("Ada", 120), ("Ben", 180), ("Cleo", 240), ("Dan", 310), ("Eve", 370), ("Finn", 450), ("Gus", 520), ("Hana", 610)];

    static void Print(SkipList list)
    {
        for (var level = list.Level - 1; level >= 0; level--)
        {
            // The header isn't public, so each level starts with the first node that is high enough.
            var line = new List<string>();
            var at = 0;
            var last = 0;
            for (var n = list.First; n is not null; n = n.Next)
            {
                at++;
                if (n.Levels.Length > level) { line.Add($"--{at - last}--> {Encoding.UTF8.GetString(n.Member)} {n.Score}"); last = at; }
            }
            Console.WriteLine($"level {level + 1}: {string.Join(" ", line)}");
        }
    }

    /// <summary>A leaderboard small enough to draw, with the steps to one player.</summary>
    public static Task Picture()
    {
        for (var seed = 0; ; seed++)
        {
            var list = Build(seed);
            var heights = new List<int>();
            for (var n = list.First; n is not null; n = n.Next) { heights.Add(n.Levels.Length); }
            // One tall node, two of middle height: enough to see the lanes.
            if (!(list.Level == 3 && heights[3] == 3 && heights[1] == 2 && heights[5] == 2 && heights.Count(h => h > 1) == 3)) { continue; }
            list.Insert(280, Name("Zoe"));
            if (list.GetByRank(4)!.Levels.Length != 2) { continue; }
            list.Delete(280, Name("Zoe"));
            Console.WriteLine($"seed {seed}, heights {string.Join(", ", heights)}");
            Print(list);
            Console.WriteLine($"rank of Gus: {list.GetRank(520, Name("Gus"))}, number 6: {Encoding.UTF8.GetString(list.GetByRank(6)!.Member)}");
            list = Build(seed);
            list.Insert(280, Name("Zoe"));
            Console.WriteLine("after Zoe 280:");
            Print(list);
            Console.WriteLine($"rank of Gus: {list.GetRank(520, Name("Gus"))}");
            return Task.CompletedTask;
        }
    }

    static SkipList Build(int seed)
    {
        var list = new SkipList(new Random(seed));
        foreach (var (name, score) in Players) { list.Insert(score, Name(name)); }
        return list;
    }

    static (SkipList List, (byte[] Member, double Score)[] Items) Fill(int count)
    {
        var random = new Random(1);
        var items = Enumerable.Range(0, count).Select(i => (Name($"player:{i}"), (double)random.Next(0, 1_000_000))).ToArray();
        var list = new SkipList(new Random(2));
        foreach (var (m, s) in items) { list.Insert(s, m); }
        return (list, items);
    }

    /// <summary>The steps of GetRank, counted on the real nodes.</summary>
    static int Steps(SkipList list, SkipList.Node[] firsts, double score, byte[] member)
    {
        static bool Before(SkipList.Node a, double s, byte[] m) => a.Score < s || (a.Score == s && a.Member.AsSpan().SequenceCompareTo(m) <= 0);
        var steps = 0;
        SkipList.Node? at = null;
        for (var level = list.Level - 1; level >= 0; level--)
        {
            while (true)
            {
                var next = at is null ? firsts[level] : at.Levels[level].Forward;
                if (next is null) { break; }
                steps++;                                       // one look at a neighbour
                if (!Before(next, score, member)) { break; }
                at = next;
            }
            if (at is not null && at.Score == score && at.Member.AsSpan().SequenceEqual(member)) { break; }
        }
        return steps;
    }

    public static Task Heights()
    {
        foreach (var count in new[] { 1_000, 100_000, 1_000_000 })
        {
            var (list, items) = Fill(count);
            var heights = new int[33];
            var firsts = new SkipList.Node[list.Level];
            for (var n = list.First; n is not null; n = n.Next)
            {
                heights[n.Levels.Length]++;
                for (var l = 0; l < n.Levels.Length; l++) { firsts[l] ??= n; }
            }
            var steps = items.Take(10_000).Average(i => Steps(list, firsts, i.Score, i.Member));
            Console.WriteLine($"{count:N0} members: {list.Level} levels, heights {string.Join(" ", heights.Skip(1).Take(list.Level).Select(h => $"{h:N0}"))}, {heights.Select((h, i) => (long)h * i).Sum() / (double)count:0.00} links per member, {steps:0} comparisons per rank");
        }
        return Task.CompletedTask;
    }

    sealed class ByScore : IComparer<(double Score, byte[] Member)>
    {
        public int Compare((double Score, byte[] Member) a, (double Score, byte[] Member) b) =>
            a.Score != b.Score ? a.Score.CompareTo(b.Score) : a.Member.AsSpan().SequenceCompareTo(b.Member);
    }

    public static Task Rank()
    {
        foreach (var count in new[] { 1_000, 10_000, 100_000, 1_000_000 })
        {
            var (list, items) = Fill(count);
            var tree = new SortedSet<(double Score, byte[] Member)>(items.Select(i => (i.Score, i.Member)), new ByScore());
            double Time(int calls, Action<(byte[] Member, double Score)> work)
            {
                var best = double.MaxValue;
                for (var round = 0; round < 7; round++)
                {
                    var start = Stopwatch.GetTimestamp();
                    for (var i = 0; i < calls; i++) { work(items[(i * 7919L + round) % count]); }
                    best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMicroseconds / calls);
                }
                return best;
            }
            long sum = 0;
            var span = Time(5_000, i => sum += list.GetRank(i.Score, i.Member));
            var view = Time(count > 100_000 ? 5 : 40, i => sum += tree.GetViewBetween(tree.Min, (i.Score, i.Member)).Count);
            var some = items[7];
            if (list.GetRank(some.Score, some.Member) != tree.GetViewBetween(tree.Min, (some.Score, some.Member)).Count) { throw new InvalidOperationException("ranks differ"); }
            var page = Time(2_000, i => { var n = list.GetByRank(count / 2); for (var k = 0; k < 10; k++) { n = n!.Next; } });
            Console.WriteLine($"{count:N0} members: rank by spans {span:0.00} us, SortedSet view and Count {view:N0} us, ten from the middle {page:0.00} us");
        }
        return Task.CompletedTask;
    }

    public static Task Insert()
    {
        const int count = 100_000;
        var random = new Random(1);
        var items = Enumerable.Range(0, count).Select(i => (Member: Name($"player:{i}"), Score: (double)random.Next(0, 1_000_000))).ToArray();
        (double Ms, double Mb) Measure(Action work)
        {
            var best = (Ms: double.MaxValue, Mb: 0.0);
            for (var i = 0; i < 9; i++)
            {
                GC.Collect();
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                work();
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (ms < best.Ms) { best = (ms, (GC.GetAllocatedBytesForCurrentThread() - before) / 1e6); }
            }
            return best;
        }
        Console.WriteLine($"skip list: {Measure(() => { var l = new SkipList(new Random(2)); foreach (var (m, s) in items) { l.Insert(s, m); } })}");
        Console.WriteLine($"SortedSet: {Measure(() => { var t = new SortedSet<(double, byte[])>(new ByScore()); foreach (var (m, s) in items) { t.Add((s, m)); } })}");
        return Task.CompletedTask;
    }

    /// <summary>How often a new score leaves the node where it is.</summary>
    public static Task Nudge()
    {
        foreach (var by in new[] { 1, 10, 1_000 })
        {
            var (list, items) = Fill(100_000);
            // Whole numbers would collide; spread the scores so that neighbours are about ten apart.
            var random = new Random(3);
            var stayed = 0;
            for (var i = 0; i < 20_000; i++)
            {
                var at = random.Next(items.Length);
                var (member, score) = items[at];
                SkipList.Node? node = list.GetByRank(list.GetRank(score, member));
                var after = list.UpdateScore(score, member, score + by);
                if (ReferenceEquals(node, after)) { stayed++; }
                items[at].Score = score + by;
            }
            Console.WriteLine($"+{by}: {stayed:N0} of 20,000 nodes stayed in place");
        }
        return Task.CompletedTask;
    }
}
