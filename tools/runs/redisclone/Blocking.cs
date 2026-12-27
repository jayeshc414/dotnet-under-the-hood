using System.Diagnostics;

static class Blocking
{
    /// <summary>How much a waiting client costs, and whether the others notice.</summary>
    public static async Task Park()
    {
        await using var server = await Server.Start();
        using var c = await server.Connect();
        async Task<double> Ping()
        {
            var times = new List<double>();
            for (var i = 0; i < 5_000; i++)
            {
                var start = Stopwatch.GetTimestamp();
                await c.Send("PING");
                times.Add(Stopwatch.GetElapsedTime(start).TotalMicroseconds);
            }
            return times.Order().ElementAt(times.Count / 2);
        }
        await Ping();
        var waiting = new List<Client>();
        foreach (var count in new[] { 0, 100, 1_000, 5_000 })
        {
            while (waiting.Count < count) { var w = await server.Connect(); await w.Post("BLPOP", "jobs", "0"); waiting.Add(w); }
            await Task.Delay(1_500);
            Console.WriteLine($"{await c.Info("blocked_clients")} waiting: {server.Status("Threads")} threads, {server.Status("VmRSS")}, PING {await Ping():0} us");
        }
        var first = Stopwatch.GetTimestamp();
        await c.Send("RPUSH", "jobs", "hello");
        Console.WriteLine($"the first in line gets {await waiting[0].Receive()} after {Stopwatch.GetElapsedTime(first).TotalMilliseconds:0.0} ms, still waiting: {await c.Info("blocked_clients")}");
        foreach (var w in waiting) { w.Dispose(); }
    }

    /// <summary>A worker that asks again and again against one that waits.</summary>
    public static async Task Poll()
    {
        await using var server = await Server.Start();
        using var producer = await server.Connect();
        await producer.Send("PING");
        foreach (var every in new[] { 100, 10, 0 })
        {
            using var worker = await server.Connect();
            var asked = 0;
            var got = new TaskCompletionSource<long>[50];
            for (var i = 0; i < got.Length; i++) { got[i] = new(TaskCreationOptions.RunContinuationsAsynchronously); }
            var working = Task.Run(async () =>
            {
                for (var n = 0; n < got.Length;)
                {
                    asked++;
                    var reply = every == 0 ? await worker.Send("BLPOP", "q", "0") : await worker.Send("LPOP", "q");
                    if (reply != "(nil)") { got[n++].SetResult(Stopwatch.GetTimestamp()); }
                    else { await Task.Delay(every); }
                }
            });
            var random = new Random(1);
            var late = new List<double>();
            for (var i = 0; i < got.Length; i++)
            {
                await Task.Delay(random.Next(50, 250));
                var sent = Stopwatch.GetTimestamp();
                await producer.Send("RPUSH", "q", $"job{i}");
                late.Add(Stopwatch.GetElapsedTime(sent, await got[i].Task).TotalMilliseconds);
            }
            await working;
            Console.WriteLine($"{(every == 0 ? "BLPOP" : $"LPOP every {every} ms")}: {asked:N0} questions for {got.Length} jobs, a job waits {late.Average():0.0} ms on average, {late.Max():0.0} at worst");
        }
    }

    /// <summary>Who gets what, and what is written to the log.</summary>
    public static async Task Order()
    {
        await using var server = await Server.Start("--appendonly", "yes");
        using var c = await server.Connect();
        var workers = new List<Client>();
        async Task Waiting(int count) { while (await c.Info("blocked_clients") != $"{count}") { await Task.Delay(5); } }
        for (var i = 1; i <= 3; i++) { var w = await server.Connect(); await w.Post("BLPOP", "q", "0"); workers.Add(w); await Waiting(i); }
        Console.WriteLine($"RPUSH q a b -> {await c.Send("RPUSH", "q", "a", "b")}, LLEN q -> {await c.Send("LLEN", "q")}");
        Console.WriteLine($"worker 1: {await workers[0].Receive()}, worker 2: {await workers[1].Receive()}, waiting: {await c.Info("blocked_clients")}");
        await c.Send("MULTI");
        await c.Send("RPUSH", "q", "x");
        await c.Send("LPOP", "q");
        await c.Send("RPUSH", "q", "y");
        Console.WriteLine($"MULTI RPUSH x, LPOP, RPUSH y -> {await c.Send("EXEC")}, worker 3: {await workers[2].Receive()}");
        await c.Send("MULTI");
        await c.Send("BLPOP", "q", "0");
        Console.WriteLine($"BLPOP inside MULTI -> {await c.Send("EXEC")}");
        // A chain: BLMOVE a b wakes the one who waits on b.
        using var one = await server.Connect();
        using var two = await server.Connect();
        await one.Post("BLMOVE", "a", "b", "LEFT", "RIGHT", "0"); await Waiting(1);
        await two.Post("BLPOP", "b", "0"); await Waiting(2);
        await c.Send("RPUSH", "a", "parcel");
        Console.WriteLine($"chain: {await one.Receive()}, then {await two.Receive()}");
        var text = await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(server.Dir, "appendonlydir"), "*.incr.aof").Single());
        Console.WriteLine("log: " + string.Join(' ', text.Split("\r\n").Where(l => l.Length > 0 && l[0] is not '$').Select(l => l[0] == '*' ? "|" : l)));
        foreach (var w in workers) { w.Dispose(); }
    }

    /// <summary>A push at the very moment the waiting ends. Exactly one of the two may win.</summary>
    public static async Task Race()
    {
        await using var server = await Server.Start();
        const int rounds = 2_000, side = 20;
        int served = 0, empty = 0, lost = 0, twice = 0;
        await Task.WhenAll(Enumerable.Range(0, side).Select(async n =>
        {
            using var waiter = await server.Connect();
            using var pusher = await server.Connect();
            var random = new Random(n);
            for (var i = 0; i < rounds / side; i++)
            {
                var (key, job) = ($"q{n}", $"job{i}");
                await waiter.Post("BLPOP", key, "0.02");
                await Task.Delay(TimeSpan.FromMilliseconds(18 + random.Next(0, 5)));
                await pusher.Send("RPUSH", key, job);
                var reply = await waiter.Receive();
                // Whatever the waiter didn't get must still be in the list.
                var left = await pusher.Send("LPOP", key);
                if (reply == "(nil)") { Interlocked.Increment(ref empty); if (left != job) { Interlocked.Increment(ref lost); } }
                else { Interlocked.Increment(ref served); if (left != "(nil)") { Interlocked.Increment(ref twice); } }
                if (await waiter.Send("PING") != "PONG") { throw new InvalidOperationException("an answer too many"); }
            }
        }));
        Console.WriteLine($"{rounds:N0} rounds: served {served:N0}, timed out {empty:N0}, lost {lost}, delivered twice {twice}, one answer too many: 0");
    }

    /// <summary>A worker dies with a job in its hands.</summary>
    public static async Task Lost()
    {
        await using var server = await Server.Start();
        using var c = await server.Connect();
        const int jobs = 100;
        async Task Fill(Func<int, Task> add) { for (var i = 0; i < jobs; i++) { await add(i); } }
        // Each worker dies after its tenth job, before that one is done.
        async Task<int> Work(Func<Client, int, Task<string?>> take, Func<Client, string, Task> finish)
        {
            var done = 0;
            for (var worker = 0; worker < 50; worker++)
            {
                using var w = await server.Connect();
                for (var n = 1; ; n++)
                {
                    if (await take(w, worker) is not { } job) { return done; }
                    if (n == 10) { w.Crash(); break; }
                    await finish(w, job);
                    done++;
                }
            }
            return done;
        }
        static string? Second(string reply) => reply == "(nil)" ? null : reply[1..^1].Split(", ")[1];

        await Fill(i => c.Send("RPUSH", "q1", $"job{i}"));
        var plain = await Work(async (w, _) => Second(await w.Send("BLPOP", "q1", "0.05")), (_, _) => Task.CompletedTask);
        Console.WriteLine($"BLPOP: {plain} of {jobs} done, {jobs - plain} gone for ever, left in the list {await c.Send("LLEN", "q1")}");

        await Fill(i => c.Send("RPUSH", "q2", $"job{i}"));
        var moved = await Work(async (w, _) => await w.Send("BLMOVE", "q2", "doing", "LEFT", "RIGHT", "0.05") is var r && r != "(nil)" ? r : null, async (w, job) => await w.Send("LREM", "doing", "1", job));
        Console.WriteLine($"BLMOVE: {moved} of {jobs} done, {await c.Send("LLEN", "doing")} still in 'doing': {await c.Send("LRANGE", "doing", "0", "2")}...");

        await c.Send("XGROUP", "CREATE", "s", "workers", "0", "MKSTREAM");
        await Fill(i => c.Send("XADD", "s", "*", "job", $"job{i}"));
        // [[s, [[id, [job, jobN]]]]]
        static string? Id(string reply) => reply == "(nil)" ? null : reply.TrimStart('[')["s, [[".Length..].Split(',')[0];
        var streamed = await Work(async (w, n) => Id(await w.Send("XREADGROUP", "GROUP", "workers", $"w{n}", "COUNT", "1", "BLOCK", "50", "STREAMS", "s", ">")), async (w, id) => await w.Send("XACK", "s", "workers", id));
        Console.WriteLine($"stream: {streamed} of {jobs} done, XPENDING {await c.Send("XPENDING", "s", "workers")}");
        await Task.Delay(200);
        var claimed = await c.Send("XAUTOCLAIM", "s", "workers", "helper", "100", "0", "JUSTID");
        Console.WriteLine($"XAUTOCLAIM for whoever was idle for 100 ms: {claimed}");
        Console.WriteLine($"XPENDING 1st: {await c.Send("XPENDING", "s", "workers", "-", "+", "1")}");
    }
}
