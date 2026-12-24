using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;

switch (args[0])
{
    case "jit": Jit.Run(); break;
    case "dict": Dict.Run(); break;
    case "deferred": Deferred.Run(); break;
    case "closures": Closures.Run(); break;
    case "boxing": Boxing.Run(); break;
}

static class Jit
{
    static double Median(IEnumerable<double> xs) { var a = xs.OrderBy(x => x).ToArray(); return a[a.Length / 2]; }
    public static void Run()
    {
        using var l = new JitListener();
        Thread.Sleep(500);
        var start = DateTime.UtcNow;
        var callTimes = new List<DateTime>();
        var callTicks = new List<double>();
        long total = 0;
        var sw = Stopwatch.StartNew();
        for (var call = 1; call <= 1000; call++)
        {
            callTimes.Add(DateTime.UtcNow);
            var t0 = sw.Elapsed.TotalMicroseconds;
            total += Work.Sum(call);
            callTicks.Add(sw.Elapsed.TotalMicroseconds - t0);
            if (call % 5 == 0) Thread.Sleep(1); // calls spread out over time, like requests
        }
        var osr = Stopwatch.StartNew();
        var r = Work.LongLoop(200_000_000);  // one call, one long loop
        Console.WriteLine($"LongLoop(200M) took {osr.ElapsedMilliseconds} ms, result {r}");
        for (var call = 1001; call <= 3000; call++)
        {
            callTimes.Add(DateTime.UtcNow);
            var t0 = sw.Elapsed.TotalMicroseconds;
            total += Work.Sum(call);
            callTicks.Add(sw.Elapsed.TotalMicroseconds - t0);
            if (call % 5 == 0) Thread.Sleep(1);
        }
        Thread.Sleep(1500);
        Console.WriteLine($"total {total}, runtime {Environment.Version}, pid {Environment.ProcessId}");
        foreach (var (ts, name, tier) in l.Events)
        {
            var calls = callTimes.Count(t => t <= ts);
            Console.WriteLine($"{(ts - start).TotalMilliseconds,8:F1} ms  after call {calls,3}  {name} {tier}");
        }
        // time per call: first, typical early (tier 0), typical late (tier 1)
        Console.WriteLine($"call 1 took {callTicks[0]:F1} us (includes jitting)");
        Console.WriteLine($"calls 2-30 median {Median(callTicks.Skip(1).Take(29)):F2} us; calls 951-1000 median {Median(callTicks.Skip(950)):F2} us");
    }
}

static class Work
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Sum(int n) => (long)n * n + 3 * n + 7;   // no loop: tiering by call count only
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long LongLoop(int n) { long s = 0; for (var i = 0; i < n; i++) s += i % 7; return s; }
}

sealed class JitListener : EventListener
{
    public List<(DateTime, string, string)> Events { get; } = [];
    protected override void OnEventSourceCreated(EventSource s)
    {
        if (s.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(s, EventLevel.Verbose, (EventKeywords)(0x10 | 0x8)); // JIT | Loader
    }
    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName is null || e.Payload is null) return;
        var names = e.PayloadNames ?? new System.Collections.ObjectModel.ReadOnlyCollection<string>(new List<string>());
        var d = names.Zip(e.Payload).ToDictionary(p => p.First, p => p.Second);
        var method = d.TryGetValue("MethodName", out var mn) ? mn?.ToString() : null;
        if (method is not ("Sum" or "LongLoop")) return;
        var tier = "";
        if (d.TryGetValue("MethodFlags", out var f) && f is not null)
        {
            var bits = (Convert.ToInt64(f) >> 7) & 0xF;
            tier = $"[{bits}] " + (bits switch { 1 => "MinOpt", 2 => "Optimized", 3 => "Tier0", 4 => "Tier1", 5 => "Tier1 OSR", 6 => "Tier0 instrumented", 7 => "Tier1 instrumented", _ => "?" });
        }
        lock (Events) Events.Add((e.TimeStamp.ToUniversalTime(), method + " " + e.EventName, tier));
    }
}

static class Dict
{
    public static void Run()
    {
        var f = typeof(Dictionary<int, string>).GetField("_buckets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var d = new Dictionary<int, string>(5);
        Console.WriteLine($"new Dictionary(5): buckets {((int[])f.GetValue(d)!).Length}");
        var last = ((int[])f.GetValue(d)!).Length;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 1; i <= 100; i++)
        {
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            d[i] = "v";
            var a1 = GC.GetAllocatedBytesForCurrentThread();
            var len = ((int[])f.GetValue(d)!).Length;
            if (len != last) { Console.WriteLine($"add #{i}: resized {last} -> {len}, allocated {a1 - a0} bytes during this add"); last = len; }
        }
        var sized = new Dictionary<int, string>(100);
        Console.WriteLine($"new Dictionary(100): buckets {((int[])f.GetValue(sized)!).Length}");
        // collisions with int keys: hash = value, bucket = hash % 7
        var c = new Dictionary<int, string>(5);
        foreach (var k in new[] { 6, 13, 20 }) c[k] = "x";
        Console.WriteLine($"keys 6, 13, 20 in 7 buckets: buckets {string.Join(",", ((int[])f.GetValue(c)!))} (1-based entry index, 0 = empty)");
        var e = typeof(Dictionary<int, string>).GetField("_entries", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c) as Array;
        for (var i = 0; i < 3; i++)
        {
            var en = e!.GetValue(i)!; var t = en.GetType();
            Console.WriteLine($"entry[{i}] key {t.GetField("key")!.GetValue(en)} next {t.GetField("next")!.GetValue(en)} hash {t.GetField("hashCode")!.GetValue(en)}");
        }
    }
}

static class Deferred
{
    public static void Run()
    {
        var calls = 0;
        var source = new[] { 3, 8, 1, 9, 4, 7 };
        var q = source.Where(n => { calls++; Console.WriteLine($"  Where({n})"); return n > 4; }).Select(n => n * 10);
        Console.WriteLine($"query built: {calls} predicate calls");
        Console.WriteLine($"Count() = {q.Count()}, predicate calls so far {calls}");
        foreach (var x in q) Console.WriteLine($"  got {x}");
        Console.WriteLine($"after foreach: predicate calls {calls}");
        calls = 0;
        var list = q.ToList();
        var c1 = calls;
        _ = list.Count; foreach (var x in list) { }
        Console.WriteLine($"ToList(): {c1} calls; Count and foreach on the list: {calls - c1} more");
    }
}

static class Closures
{
    public static void Run()
    {
        var a = new List<Func<int>>();
        for (int i = 0; i < 3; i++) a.Add(() => i);
        Console.WriteLine("for:     " + string.Join(", ", a.Select(f => f())));
        var b = new List<Func<int>>();
        foreach (var n in new[] { 0, 1, 2 }) b.Add(() => n);
        Console.WriteLine("foreach: " + string.Join(", ", b.Select(f => f())));
        var c = new List<Func<int>>();
        for (int i = 0; i < 3; i++) { int copy = i; c.Add(() => copy); }
        Console.WriteLine("copy:    " + string.Join(", ", c.Select(f => f())));
        // how many closure objects
        Console.WriteLine($"for: targets distinct {a.Select(f => f.Target).Distinct().Count()}; foreach: {b.Select(f => f.Target).Distinct().Count()}; copy: {c.Select(f => f.Target).Distinct().Count()}");
        Console.WriteLine($"closure class: {a[0].Target!.GetType().Name}");
    }
}

static class Boxing
{
    public static void Run()
    {
        foreach (var n in new[] { 1, 1000, 100_000 })
        {
            var arr = new System.Collections.ArrayList(n);
            var gen = new List<int>(n);
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < n; i++) arr.Add(i);
            var a1 = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < n; i++) gen.Add(i);
            var a2 = GC.GetAllocatedBytesForCurrentThread();
            Console.WriteLine($"{n} adds: ArrayList {a1 - a0} bytes, List<int> {a2 - a1} bytes");
        }
        var g0 = GC.CollectionCount(0);
        var big = new System.Collections.ArrayList();
        for (var round = 0; round < 50; round++) { big.Clear(); for (var i = 0; i < 100_000; i++) big.Add(i); }
        Console.WriteLine($"5M boxed adds caused {GC.CollectionCount(0) - g0} gen 0 GCs");
        var g1 = GC.CollectionCount(0);
        var lst = new List<int>();
        for (var round = 0; round < 50; round++) { lst.Clear(); for (var i = 0; i < 100_000; i++) lst.Add(i); }
        Console.WriteLine($"5M List<int> adds caused {GC.CollectionCount(0) - g1} gen 0 GCs");
    }
}
