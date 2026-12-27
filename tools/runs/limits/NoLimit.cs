using System.Collections.Concurrent;
using System.Diagnostics;

/// <summary>
/// An old system that has a limit and doesn't say so: ten connections to its database, 200 ms for each call. That's 50 calls a second. Nobody gets a 429,
/// it only gets slower. Who gives up after ten seconds has still got their call standing in the queue, and it's worked on all the same.
/// Everything runs ten times as fast, and the numbers are written down as they'd be at the real speed.
/// </summary>
static class NoLimit
{
    const int Fast = 10, Work = 200 / Fast, GiveUp = 10_000 / Fast;

    sealed class Theirs : IAsyncDisposable
    {
        readonly WebApplication app; readonly SemaphoreSlim connections = new(10); public int Worked, Waiting; public readonly HttpClient Http;
        public Theirs(int port)
        {
            ThreadPool.SetMinThreads(64, 64);     // Thread.Sleep is more exact than Task.Delay, and it needs a thread
            var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls($"http://127.0.0.1:{port}"); app = b.Build();
            app.MapGet("/stock", async () =>      // doesn't notice when somebody has left
            {
                Interlocked.Increment(ref Waiting); await connections.WaitAsync(); Interlocked.Decrement(ref Waiting);
                try { await Task.Run(() => Thread.Sleep(Work)); Interlocked.Increment(ref Worked); return "17"; } finally { connections.Release(); }
            });
            app.StartAsync().GetAwaiter().GetResult();
            Http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 5000 }) { BaseAddress = new($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromMilliseconds(GiveUp) };
        }
        /// <summary>One call: how long it took in seconds, or nothing if we've given up.</summary>
        public async Task<double?> Ask() { var w = Stopwatch.StartNew(); try { await Http.GetStringAsync("/stock"); return w.Elapsed.TotalSeconds * Fast; } catch (Exception e) when (e is TaskCanceledException or HttpRequestException) { return null; } }
        public async ValueTask DisposeAsync() { Http.Dispose(); using var now = new CancellationTokenSource(0); try { await app.StopAsync(now.Token); } catch (OperationCanceledException) { } await app.DisposeAsync(); }
    }
    static int port = 18_400;
    static string S(double? s) => s is null ? "gave up" : $"{s:0.0} s";
    static double? At(List<double?> all, double part) => all.Count == 0 ? null : all.OrderBy(x => x ?? 99).ElementAt((int)(part * (all.Count - 1)));

    /// <summary>So many at the same time, for a minute of the real time.</summary>
    public static async Task Knee()
    {
        Console.WriteLine("at the same time   answered in a second   half of them within   given up   worked on by them, for nobody");
        foreach (var many in new[] { 1, 5, 10, 20, 50, 100, 300, 600 })
        {
            await using var their = new Theirs(port++); await their.Ask(); their.Worked = 0; var took = new ConcurrentBag<double?>(); var end = Stopwatch.StartNew(); var length = TimeSpan.FromSeconds(60.0 / Fast);
            await Task.WhenAll(Enumerable.Range(0, many).Select(async _ => { while (end.Elapsed < length) { took.Add(await their.Ask()); } }));
            var seconds = end.Elapsed.TotalSeconds * Fast; var good = took.Count(t => t is not null); var list = took.ToList();
            Console.WriteLine($"{many,16} {good / seconds,22:0.0} {S(At(list, 0.5)),21} {took.Count - good,10:N0} {their.Worked - good,20:N0}");
        }
    }

    /// <summary>Somebody in the warehouse scans a parcel every two seconds, and next to it, our job is running. In the morning, their own people take nine of the ten connections.</summary>
    public static async Task Scanner()
    {
        foreach (var people in new[] { 0, 9 })
        {
            Console.WriteLine(people == 0 ? "at night" : "in the morning, with their own people");
            var all = new (string What, int Many, bool Feel)[] { ("without us", 0, false), ("100 at a time", 100, false), ("600 at a time", 600, false), ("10 at a time", 10, false), ("1 at a time", 1, false), ("it feels its way", 0, true) };
            var lines = await Task.WhenAll(all.Select(async x =>
            {
                await using var their = new Theirs(Interlocked.Increment(ref port)); await their.Ask(); using var stop = new CancellationTokenSource(); var ours = 0; var way = new Careful(); int low = 99, high = 0;
                var crew = Task.WhenAll(Enumerable.Range(0, people).Select(async _ => { while (!stop.IsCancellationRequested) { await their.Ask(); } }));
                var job = x.Feel
                    ? Task.WhenAll(Enumerable.Range(0, 40).Select(async _ => { while (!stop.IsCancellationRequested) { await way.Enter(); var w = await their.Ask(); way.Leave(w ?? 10); if (w is not null) { Interlocked.Increment(ref ours); } } }))
                    : Task.WhenAll(Enumerable.Range(0, x.Many).Select(async _ => { while (!stop.IsCancellationRequested) { if (await their.Ask() is not null) { Interlocked.Increment(ref ours); } } }));
                await Task.Delay(3000); ours = 0; var from = Stopwatch.StartNew(); var open = new List<Task<double?>>();
                for (var i = 0; i < 60; i++) { open.Add(their.Ask()); await Task.Delay(2000 / Fast); (low, high) = (Math.Min(low, way.Limit), Math.Max(high, way.Limit)); }
                var rate = ours / (from.Elapsed.TotalSeconds * Fast); stop.Cancel(); var scans = (await Task.WhenAll(open)).ToList(); await Task.WhenAll(job, crew);
                return $"  {x.What,-18} half of the scans within {S2(At(scans, 0.5)),-8} the slowest {S2(At(scans, 1)),-8} given up {scans.Count(s => s is null),2} of {scans.Count};   our job: {rate,5:0.0} a second{(x.Feel ? $", {low} to {high} at a time" : "")}";
            }));
            foreach (var l in lines) { Console.WriteLine(l); }
        }
    }
    static string S2(double? s) => s is null ? "gave up" : $"{s:0.00} s";

    /// <summary>The first shift comes in: from the 40th second to the 100th, six of the ten connections are taken by their own people.</summary>
    public static async Task Feel()
    {
        await using var their = new Theirs(port++); await their.Ask(); using var stop = new CancellationTokenSource(); var way = new Careful(); var ours = 0;
        var job = Task.WhenAll(Enumerable.Range(0, 40).Select(async _ => { while (!stop.IsCancellationRequested) { await way.Enter(); var w = await their.Ask(); way.Leave(w ?? 10); Interlocked.Increment(ref ours); } }));
        var people = Task.CompletedTask; using var gone = new CancellationTokenSource(); Console.Write("seconds: at a time/ours a second  ");
        for (var s = 5; s <= 140; s += 5)
        {
            if (s == 45) { people = Task.WhenAll(Enumerable.Range(0, 6).Select(async _ => { while (!gone.IsCancellationRequested) { await their.Ask(); } })); }
            if (s == 105) { gone.Cancel(); }
            var before = ours; await Task.Delay(5000 / Fast); Console.Write($" {s}: {way.Limit}/{(ours - before) / 5.0:0}");
        }
        stop.Cancel(); await Task.WhenAll(job, people); Console.WriteLine();
    }

    /// <summary>Our job has been running for so many minutes with 600 at a time, and then somebody stops it. When does a scan work again?</summary>
    public static async Task After()
    {
        foreach (var line in await Task.WhenAll(new[] { 1, 5, 20 }.Select(async minutes =>
        {
            await using var their = new Theirs(Interlocked.Increment(ref port)); await their.Ask(); var end = Stopwatch.StartNew(); var length = TimeSpan.FromMinutes((double)minutes / Fast); using var stop = new CancellationTokenSource();
            var job = Task.WhenAll(Enumerable.Range(0, 600).Select(async _ => { while (!stop.IsCancellationRequested) { await their.Ask(); } }));
            await Task.Delay(length); stop.Cancel(); var queue = their.Waiting; var since = Stopwatch.StartNew(); double? scan;
            do { scan = await their.Ask(); if (scan is > 1) { scan = null; } } while (scan is null);
            var quick = since.Elapsed.TotalSeconds * Fast; await job; return $"600 at a time for {minutes,2} minutes, then stopped: {queue,6:N0} calls still in their queue, a scan is quick again after {quick:0} s";
        }))) { Console.WriteLine(line); }
    }

    public static void Sum()
    {
        foreach (var rate in new[] { 500.0, 50, 40, 5 }) { Console.WriteLine($"144,000 calls at {rate,3} a second: {TimeSpan.FromSeconds(144_000 / rate):h\\:mm\\:ss}"); }
        Console.WriteLine($"144,000 calls in a night of 8 hours: {144_000 / 8.0 / 3600:0.0} a second");
    }
}

/// <summary>How many calls at the same time? Nobody has told us, so we go by the time that an answer takes.</summary>
sealed class Careful
{
    readonly Lock gate = new(); readonly Queue<TaskCompletionSource> waiting = new(); readonly List<double> took = [];
    double normal = double.MaxValue; int inside; public int Limit { get; private set; } = 1;

    public Task Enter()
    {
        lock (gate)
        {
            if (inside < Limit) { inside++; return Task.CompletedTask; }
            var place = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Enqueue(place); return place.Task;
        }
    }

    public void Leave(double seconds)
    {
        lock (gate)
        {
            inside--; took.Add(seconds);
            if (took.Count >= 20)
            {
                took.Sort(); var middle = took[10]; took.Clear();         // never go by a single answer: it can be a lucky one
                normal = Math.Min(normal * 1.01, middle);
                Limit = middle > normal * 1.25 ? Math.Max(1, Limit * 3 / 4) : Limit + 1;     // slower: step back. If not: one more
            }
            while (inside < Limit && waiting.TryDequeue(out var next)) { inside++; next.SetResult(); }
        }
    }
}
