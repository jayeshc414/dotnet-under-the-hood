// Runs behind the memory and async animations. Pick one: loh, frag, finalizer, lostupdate, deadlock, valuetask, channel, starve <requests per second> <ms of waiting> [await].
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

switch (args[0])
{
    case "loh": Loh(); break;
    case "frag": Frag(); break;
    case "finalizer": Finalizer(); break;
    case "lostupdate": LostUpdate(); break;
    case "deadlock": Deadlock(); break;
    case "valuetask": await ValueTasks(); break;
    case "channel": await Channels(); break;
    case "starve": Starve(int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 && args[3] == "await"); break;
}

static void Loh()
{
    // An array's size includes a 24-byte header on 64-bit; the LOH takes objects of 85,000 bytes or more.
    foreach (var n in new[] { 1_000, 84_975, 84_976, 85_000, 1_000_000 })
    {
        var a = new byte[n];
        Console.WriteLine($"new byte[{n:N0}]: generation {GC.GetGeneration(a)}");
    }
    var before = GC.CollectionCount(2);
    long total = 0;
    for (var i = 0; i < 2_000; i++) { var a = new byte[100_000]; total += a.Length; }
    Console.WriteLine($"2,000 x byte[100,000] (200 MB in all, each dropped at once): {GC.CollectionCount(2) - before} gen 2 GCs");
    before = GC.CollectionCount(2);
    for (var i = 0; i < 2_000; i++) { var a = new byte[80_000]; total += a.Length; }
    Console.WriteLine($"2,000 x byte[80,000]: {GC.CollectionCount(2) - before} gen 2 GCs, {GC.CollectionCount(0)} gen 0 GCs so far");
}

static void Frag()
{
    // Ten 1 MB buffers on the LOH; drop every other one; then ask for a 2 MB buffer.
    var keep = new byte[10][];
    for (var i = 0; i < 10; i++) keep[i] = new byte[1_000_000];
    GC.Collect();
    Report("10 x 1 MB allocated, full GC");
    for (var i = 0; i < 10; i += 2) keep[i] = null!;
    GC.Collect();
    Report("every other buffer dropped, full GC");
    var big = new byte[2_000_000];
    GC.Collect();
    Report("a 2 MB buffer allocated, full GC");
    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
    GC.Collect();
    Report("full GC with CompactOnce");
    GC.KeepAlive(keep); GC.KeepAlive(big);

    static void Report(string what)
    {
        var info = GC.GetGCMemoryInfo(GCKind.Any);
        var loh = info.GenerationInfo[3];
        Console.WriteLine($"{what}: LOH size {loh.SizeAfterBytes / 1000:N0} KB, free space inside it {loh.FragmentationAfterBytes / 1000:N0} KB");
    }
}

static void Finalizer()
{
    var (plain, withFinalizer) = Make();
    Console.WriteLine($"both allocated in gen {GC.GetGeneration(plain.Target!)}; finalizers run so far: {Tracked.Finalized}");
    for (var gc = 1; gc <= 3; gc++)
    {
        GC.Collect(0);   // gen 0 only, as an allocation-triggered GC would be
        var ranBefore = Tracked.Finalized;
        GC.WaitForPendingFinalizers();
        Console.WriteLine($"after gen 0 GC {gc}: plain alive={plain.IsAlive}; finalizable memory alive={withFinalizer.IsAlive}" +
                          (withFinalizer.IsAlive ? $" (gen {GC.GetGeneration(withFinalizer.Target!)})" : "") +
                          $"; finalizer had run before waiting: {ranBefore}, after: {Tracked.Finalized}");
        if (!withFinalizer.IsAlive) break;
        GC.Collect(GC.GetGeneration(withFinalizer.Target!)); // collect the generation it now lives in
        GC.WaitForPendingFinalizers();
        Console.WriteLine($"after collecting gen {(withFinalizer.IsAlive ? GC.GetGeneration(withFinalizer.Target!) : -1)}: finalizable memory alive={withFinalizer.IsAlive}");
        if (!withFinalizer.IsAlive) break;
    }
    var sw = Stopwatch.StartNew();
    long a0 = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 1_000_000; i++) _ = new Plain();
    var tPlain = sw.Elapsed.TotalMilliseconds; sw.Restart();
    for (var i = 0; i < 1_000_000; i++) _ = new Tracked();
    var tFin = sw.Elapsed.TotalMilliseconds;
    Console.WriteLine($"1,000,000 allocations: plain {tPlain:F0} ms, with a finalizer {tFin:F0} ms");

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, WeakReference) Make() =>
        (new WeakReference(new Plain()), new WeakReference(new Tracked(), trackResurrection: true));
}

static void LostUpdate()
{
    const int N = 1_000_000;
    // Both threads are released together by a barrier, so their loops really overlap.
    static (int value, long ms) Race(Action<Action> body)
    {
        using var go = new Barrier(2);
        var sw = new Stopwatch();
        var t1 = new Thread(() => body(() => go.SignalAndWait()));
        var t2 = new Thread(() => body(() => go.SignalAndWait()));
        sw.Start(); t1.Start(); t2.Start(); t1.Join(); t2.Join();
        return (0, sw.ElapsedMilliseconds);
    }
    for (var run = 1; run <= 5; run++)
    {
        var box = new int[1];
        Race(start => { start(); for (var i = 0; i < N; i++) box[0]++; });
        var ib = new int[1];
        var (_, ti) = Race(start => { start(); for (var i = 0; i < N; i++) Interlocked.Increment(ref ib[0]); });
        var lb = new int[1]; var gate = new Lock();
        var (_, tl) = Race(start => { start(); for (var i = 0; i < N; i++) lock (gate) lb[0]++; });
        Console.WriteLine($"run {run}: count++ gave {box[0]:N0} of {2 * N:N0} (lost {2 * N - box[0]:N0}); Interlocked {ib[0]:N0} in {ti} ms; lock {lb[0]:N0} in {tl} ms");
    }
}

static void Deadlock()
{
    // A single-threaded context, like a UI thread: continuations posted to it run only on that thread.
    var ctx = new UiContext();
    var log = new List<string>();
    var sw = Stopwatch.StartNew();
    void Log(string s) { lock (log) log.Add($"{sw.ElapsedMilliseconds,5} ms  thread {Environment.CurrentManagedThreadId}: {s}"); }
    ctx.Post(_ =>
    {
        Log("button click handler starts on the UI thread");
        var task = LoadAsync(Log);
        Log("calls task.Result: the UI thread blocks");
        var done = task.Wait(TimeSpan.FromSeconds(2));
        Log(done ? "got the result" : "still blocked after 2 s: deadlock (gave up waiting, for the demo)");
    }, null);
    ctx.RunFor(TimeSpan.FromSeconds(3));
    Log($"queue for the UI thread still holds {ctx.Pending} item(s) that never ran while it was blocked");
    foreach (var l in log) Console.WriteLine(l);

    static async Task<string> LoadAsync(Action<string> log)
    {
        log("LoadAsync starts, awaits a 100 ms delay");
        await Task.Delay(100);
        log("continuation after await runs");
        return "data";
    }
}

static async Task ValueTasks()
{
    var cache = new Dictionary<int, int> { [1] = 42 };
    for (var w = 0; w < 1000; w++) { await GetTask(cache, 1); await GetValueTask(cache, 1); }
    var a0 = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 10_000; i++) await GetTask(cache, 1);
    var a1 = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 10_000; i++) await GetValueTask(cache, 1);
    var a2 = GC.GetAllocatedBytesForCurrentThread();
    Console.WriteLine($"10,000 cache hits: async Task<int> allocated {a1 - a0:N0} bytes ({(a1 - a0) / 10_000.0:F0} per call); async ValueTask<int> {a2 - a1:N0} bytes");
    var small = new Dictionary<int, int> { [1] = 5 };
    var b0 = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 10_000; i++) await GetTask(small, 1);
    Console.WriteLine($"returning 5 instead of 42: Task<int> allocated {GC.GetAllocatedBytesForCurrentThread() - b0:N0} bytes (small values come from a cache)");

    static async Task<int> GetTask(Dictionary<int, int> c, int k) { if (c.TryGetValue(k, out var v)) return v; await Task.Delay(1); return 0; }
    static async ValueTask<int> GetValueTask(Dictionary<int, int> c, int k) { if (c.TryGetValue(k, out var v)) return v; await Task.Delay(1); return 0; }
}

static async Task Channels()
{
    var ch = Channel.CreateBounded<int>(new BoundedChannelOptions(2) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true });
    var sw = Stopwatch.StartNew();
    var log = new List<string>();
    var waits = 0;
    var producer = Task.Run(async () =>
    {
        for (var i = 1; i <= 12; i++)
        {
            await Task.Delay(10);                        // produces one item every 10 ms
            var t0 = sw.ElapsedMilliseconds;
            var full = !ch.Writer.TryWrite(i);
            if (full) { waits++; await ch.Writer.WriteAsync(i); }
            lock (log) log.Add($"{sw.ElapsedMilliseconds,4} ms  wrote {i,2}{(full ? $" after waiting {sw.ElapsedMilliseconds - t0} ms (channel full)" : "")}  in channel: {ch.Reader.Count}");
        }
        ch.Writer.Complete();
    });
    var consumer = Task.Run(async () =>
    {
        await foreach (var item in ch.Reader.ReadAllAsync())
        {
            await Task.Delay(30);                        // handles one item every 30 ms
            lock (log) log.Add($"{sw.ElapsedMilliseconds,4} ms  handled {item,2}");
        }
    });
    await Task.WhenAll(producer, consumer);
    foreach (var l in log) Console.WriteLine(l);
    Console.WriteLine($"producer had to wait {waits} times; finished at {sw.ElapsedMilliseconds} ms; capacity 2");
}

// Requests arrive at a steady rate and each one waits blockMs for async work: blocking a pool thread (.Result), or awaiting.
static void Starve(int perSecond, int blockMs, bool awaiting)
{
    const int Seconds = 8;
    int started = 0, done = 0; long worst = 0;
    ThreadPool.GetMinThreads(out var min, out _);
    var sw = Stopwatch.StartNew(); var samples = new List<string>();
    var feeder = new Thread(() =>
    {
        for (var i = 0; i < perSecond * Seconds; i++)
        {
            var due = i * 1000.0 / perSecond; var wait = due - sw.Elapsed.TotalMilliseconds;
            if (wait > 1) { Thread.Sleep((int)wait); }
            var arrived = sw.ElapsedMilliseconds; Interlocked.Increment(ref started);
            ThreadPool.UnsafeQueueUserWorkItem(async void (_) =>
            {
                if (awaiting) { await Task.Delay(blockMs); } else { Task.Delay(blockMs).Wait(); }
                var took = sw.ElapsedMilliseconds - arrived; Interlocked.Increment(ref done);
                long w; while (took > (w = Volatile.Read(ref worst)) && Interlocked.CompareExchange(ref worst, took, w) != w) { }
            }, null);
        }
    });
    feeder.Start();
    for (var t = 1; t <= Seconds; t++)
    {
        while (sw.ElapsedMilliseconds < t * 1000) { Thread.Sleep(5); }
        samples.Add($"{t}s: {ThreadPool.ThreadCount} threads, {started - done} in flight, {done} finished, slowest so far {Volatile.Read(ref worst)} ms");
    }
    feeder.Join();
    Console.WriteLine($"{perSecond} req/s x {blockMs} ms {(awaiting ? "awaited" : "blocked")} = {perSecond * blockMs / 1000.0:F0} requests waiting at any moment; pool minimum {min}");
    foreach (var s in samples) { Console.WriteLine("  " + s); }
}

class Plain { }
class Tracked { public static int Finalized; ~Tracked() => Interlocked.Increment(ref Finalized); }

sealed class UiContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback, object?)> _q = new();
    private Thread? _ui;
    public int Pending { get { lock (_q) return _q.Count; } }
    public override void Post(SendOrPostCallback d, object? state) { lock (_q) { _q.Enqueue((d, state)); Monitor.Pulse(_q); } }
    public void RunFor(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        _ui = new Thread(() =>
        {
            SetSynchronizationContext(this);
            while (DateTime.UtcNow < until)
            {
                (SendOrPostCallback, object?) item;
                lock (_q) { if (_q.Count == 0) { Monitor.Wait(_q, 50); continue; } item = _q.Dequeue(); }
                item.Item1(item.Item2);
            }
        });
        _ui.Start(); _ui.Join();
    }
}
