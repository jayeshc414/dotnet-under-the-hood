using System.Diagnostics;

// A product page built from other services. Version 2 calls them one after the other and adds a new one, without a timeout.
static class SlowDeploy
{
    record Span(string Name, double Start, double Ms);

    public static async Task Run()
    {
        var rng = new Random(7);
        await using var services = await Web.Start(5401, app =>
        {
            void Service(string name, int ms, int slowEvery = 0)
            {
                var calls = 0;
                app.MapGet("/" + name, async () =>
                {
                    int n; double jitter; lock (rng) { n = ++calls; jitter = 0.8 + rng.NextDouble() * 0.6; }
                    await Task.Delay(slowEvery > 0 && n % slowEvery == 0 ? 4000 : (int)(ms * jitter));
                    return name;
                });
            }
            Service("price", 60); Service("stock", 80); Service("reviews", 90);
            Service("recommendations", 70, slowEvery: 40);           // now and then it hangs for 4 seconds
        });
        using var http = Web.Client(5401);

        async Task<List<Span>> Page(int version)
        {
            var clock = Stopwatch.StartNew(); var spans = new List<Span>();
            async Task Call(string name, int timeoutMs = 0)
            {
                var start = clock.Elapsed.TotalMilliseconds;
                using var cts = new CancellationTokenSource();
                if (timeoutMs > 0) { cts.CancelAfter(timeoutMs); }
                try { await http.GetStringAsync("/" + name, cts.Token); } catch (OperationCanceledException) { name += " (gave up)"; }
                lock (spans) { spans.Add(new(name, start, clock.Elapsed.TotalMilliseconds - start)); }
            }
            switch (version)
            {
                case 1: await Task.WhenAll(Call("price"), Call("stock"), Call("reviews")); break;
                case 2: await Call("price"); await Call("stock"); await Call("reviews"); await Call("recommendations"); break;
                case 3: await Task.WhenAll(Call("price"), Call("stock"), Call("reviews"), Call("recommendations", timeoutMs: 150)); break;
            }
            return spans;
        }

        for (var i = 0; i < 20; i++) { await Page(1); }             // warm up before measuring
        const int PerSecond = 60, Seconds = 45;                      // version 1, then 2 at 15 s, then 3 at 30 s
        var results = new List<(int Second, int Version, double Ms, List<Span> Spans)>();
        var clock = Stopwatch.StartNew();
        var all = Enumerable.Range(0, PerSecond * Seconds).Select(async i =>
        {
            var due = i * 1000.0 / PerSecond;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, due - clock.Elapsed.TotalMilliseconds)));
            var version = due < 15_000 ? 1 : due < 30_000 ? 2 : 3;
            var sw = Stopwatch.StartNew(); var spans = await Page(version);
            lock (results) { results.Add(((int)(due / 1000), version, sw.Elapsed.TotalMilliseconds, spans)); }
        });
        await Task.WhenAll(all);

        Console.WriteLine("second version p50 p99");
        foreach (var g in results.GroupBy(r => r.Second).OrderBy(g => g.Key))
        {
            var ms = g.Select(r => r.Ms).ToList();
            Console.WriteLine($"{g.Key,2} v{g.First().Version} {Web.Percentile(ms, 50):F0} {Web.Percentile(ms, 99):F0}");
        }
        foreach (var g in results.GroupBy(r => r.Version).OrderBy(g => g.Key))
        {
            var sorted = g.OrderBy(r => r.Ms).ToList(); var ms = sorted.Select(r => r.Ms).ToList();
            Console.WriteLine($"version {g.Key}: p50 {Web.Percentile(ms, 50):F0} ms, p99 {Web.Percentile(ms, 99):F0} ms");
            Print("typical", sorted[sorted.Count / 2]); Print("slowest", sorted[^1]);
        }
        static void Print(string which, (int, int, double Ms, List<Span> Spans) r) =>
            Console.WriteLine($"  {which} {r.Ms:F0} ms: " + string.Join(", ", r.Spans.OrderBy(s => s.Start).Select(s => $"{s.Name} {s.Start:F0}+{s.Ms:F0}")));
    }
}
