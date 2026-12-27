using System.Collections.Concurrent;

/// <summary>1,000 orders, four messages each. One of twenty deliveries fails the first time and comes again a little later.</summary>
static class Reordered
{
    static readonly string[] path = ["placed", "packed", "released", "cancelled"];

    public static async Task Run()
    {
        foreach (var how in new[] { "the last one wins", "only what's newer", "ask for the state of now" })
        {
            var ours = new ConcurrentDictionary<int, (int Version, string State)>(); var theirs = new ConcurrentDictionary<int, (int Version, string State)>(); var gate = new object(); int asked = 0, late = 0;
            var rnd = new Random(3); var fail = Enumerable.Range(0, 4000).Select(_ => rnd.NextDouble() < 0.05).ToArray(); var first = new ConcurrentDictionary<int, bool>();
            var (app, url) = await Host.Start(a =>
            {
                a.MapGet("/order/{id:int}", (int id) => { Interlocked.Increment(ref asked); return $"{theirs[id].Version};{theirs[id].State}"; });   // their side
                a.MapPost("/{id:int}/{version:int}/{state}", async (int id, int version, string state) =>
                {
                    var key = id * 4 + version - 1; if (fail[key] && first.TryAdd(key, true)) { return Results.StatusCode(503); }
                    if (how == "ask for the state of now") { using var h = new HttpClient(); var now = (await h.GetStringAsync(new Uri($"http://{a.Urls.First()[7..]}/order/{id}"))).Split(';'); (version, state) = (int.Parse(now[0]), now[1]); }
                    lock (gate)
                    {
                        if (ours.TryGetValue(id, out var have) && have.Version > version) { late++; if (how != "the last one wins") { return Results.Ok("old news"); } }
                        ours[id] = (version, state);
                    }
                    return Results.Ok();
                });
            });
            await using var _ = app; using var http = new HttpClient(); var again = new ConcurrentBag<Task>();
            async Task Send(int id, int v) { using var r = await http.PostAsync(new Uri(url, $"{id}/{v}/{path[v - 1]}"), null); if (!r.IsSuccessStatusCode) { again.Add(Task.Run(async () => { await Task.Delay(60); await Send(id, v); })); } }
            await Parallel.ForAsync(0, 1000, new ParallelOptions { MaxDegreeOfParallelism = 50 }, async (id, _) =>
            {
                for (var v = 1; v <= 4; v++) { theirs[id] = (v, path[v - 1]); await Send(id, v); await Task.Delay(25); }
            });
            while (again.Any(t => !t.IsCompleted)) { await Task.WhenAll(again.ToArray()); }
            var wrong = ours.Where(o => o.Value.State != "cancelled").ToList();
            Console.WriteLine($"{how,-26} {ours.Count:N0} orders, all of them cancelled at the end. With us: {wrong.Count} aren't ({string.Join(", ", wrong.GroupBy(o => o.Value.State).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}"))}). Messages that came late: {late}{(asked > 0 ? $", calls to them: {asked:N0}" : "")}");
        }
    }
}
