using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace PerfLab;

/// <summary>Runs without a server: what allocates, what a shared buffer does, what percentiles hide, what noise looks like.</summary>
static class Local
{
    /// <summary>Bytes per call, once the compiler has optimised the method.</summary>
    static void Bytes(string name, Action action)
    {
        for (var r = 0; r < 4; r++) { for (var i = 0; i < 20_000; i++) { action(); } Thread.Sleep(120); }
        const int n = 100_000; var before = GC.GetAllocatedBytesForCurrentThread(); var w = Stopwatch.StartNew(); for (var i = 0; i < n; i++) { action(); } var time = w.Elapsed; Console.WriteLine($"  {name,-58} {(GC.GetAllocatedBytesForCurrentThread() - before) / (double)n,7:0} bytes {time.TotalNanoseconds / n,8:0} ns");
    }
    static object? _box; static long _sum; static string _text = ""; static readonly int[] Numbers = [.. Enumerable.Range(1, 100)]; static readonly List<int> List = [.. Numbers]; static readonly IEnumerable<int> Hidden = List;
    static readonly Dictionary<string, int> Prices = Enumerable.Range(0, 100).ToDictionary(i => "SKU-" + i, i => i); const string Line = "SKU-42;3;12.50";
    [MethodImpl(MethodImplOptions.NoInlining)] static int Sum(params int[] v) { var s = 0; foreach (var x in v) { s += x; } return s; }
    [MethodImpl(MethodImplOptions.NoInlining)] static int SumSpan(params ReadOnlySpan<int> v) { var s = 0; foreach (var x in v) { s += x; } return s; }
    static async ValueTask<int> CachedAsync(bool wait) { if (wait) { await Task.Yield(); } return 7; }
    static async Task<int> TaskAsync(bool wait) { if (wait) { await Task.Yield(); } return 1234; }

    public static void Allocs()
    {
        var limit = 50;
        Bytes("foreach over a List<int>", () => { foreach (var x in List) { _sum += x; } });
        Bytes("foreach over the same list as IEnumerable<int>", () => { foreach (var x in Hidden) { _sum += x; } });
        Bytes("LINQ: Where + Sum with a captured variable", () => { var l = limit; _sum += Numbers.Where(x => x > l).Sum(); });
        Bytes("the same as a loop", () => { foreach (var x in Numbers) { if (x > limit) { _sum += x; } } });
        Bytes("an int stored as object", () => _box = limit);
        Bytes("params int[] with 3 values", () => _sum += Sum(1, 2, limit));
        Bytes("params ReadOnlySpan<int> with 3 values", () => _sum += SumSpan(1, 2, limit));
        Bytes("Split(';') and look up", () => _sum += Prices[Line.Split(';')[0]]);
        Bytes("AsSpan and GetAlternateLookup", () => { var s = Line.AsSpan(); _sum += Prices.GetAlternateLookup<ReadOnlySpan<char>>()[s[..s.IndexOf(';')]]; });
        Bytes("$\"order {id}\"", () => _text = $"order {limit}");
        Bytes("async Task<int> that needn't wait", () => _sum += TaskAsync(false).Result);
        Bytes("async ValueTask<int> that needn't wait", () => _sum += CachedAsync(false).Result);
        Bytes("new byte[4096]", () => { var b = new byte[4096]; b[limit] = 1; _box = b; });
        Bytes("ArrayPool rent and return of 4096", () => { var b = ArrayPool<byte>.Shared.Rent(4096); b[limit] = 1; _sum += b[limit]; ArrayPool<byte>.Shared.Return(b); });
    }

    /// <summary>A buffer that is returned too early belongs to two requests at once.</summary>
    public static void Pool()
    {
        var pool = ArrayPool<char>.Shared; string Read(char[] b, int n) => new(b, 0, n);
        var ada = pool.Rent(64); "Ada: 5,300.00".CopyTo(ada); var adaLength = "Ada: 5,300.00".Length; pool.Return(ada);                 // too early: Ada's answer hasn't been sent yet
        var ben = pool.Rent(64); "Ben: 12.00   ".CopyTo(ben); Console.WriteLine($"  the same array for both: {ReferenceEquals(ada, ben)}; Ada's answer now reads: {Read(ada, adaLength)}");
        var big = pool.Rent(50); Console.WriteLine($"  asked for 50, got {big.Length}"); pool.Return(big);
        var a = pool.Rent(64); pool.Return(a); pool.Return(a); var x = pool.Rent(64); var y = pool.Rent(64); Console.WriteLine($"  returned twice: two callers get the same array: {ReferenceEquals(x, y)}");
    }

    /// <summary>Three servers and their percentiles: the average of the p99 isn't the p99 of all.</summary>
    public static void Percentiles()
    {
        var random = new Random(7); double Ms(double typical) => typical * Math.Exp(.35 * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
        double P(IEnumerable<double> v, double p) { var s = v.Order().ToArray(); return s[(int)(s.Length * p)]; }
        var a = Enumerable.Range(0, 60_000).Select(_ => Ms(20)).ToArray(); var b = Enumerable.Range(0, 38_000).Select(_ => Ms(22)).ToArray(); var c = Enumerable.Range(0, 2_000).Select(_ => Ms(900)).ToArray(); double[][] all = [a, b, c];
        foreach (var s in all) { Console.WriteLine($"  {s.Length} requests: average {s.Average():0} ms, p50 {P(s, .5):0} ms, p99 {P(s, .99):0} ms"); }
        // the way a dashboard does it: every server counts in buckets, the buckets are added up, and only then is the percentile taken
        double[] le = [10, 25, 50, 100, 250, 500, 1000, 2500, 5000]; var sums = le.Select(l => all.Sum(s => s.Count(v => v <= l))).ToArray(); foreach (var s in all.Append([.. all.SelectMany(s => s)])) { Console.WriteLine("  per bucket: " + string.Join("  ", le.Select((l, i) => $"≤{l}: {s.Count(v => v <= l && v > (i == 0 ? 0 : le[i - 1]))}"))); }
        var want = 0.99 * 100_000; var at = Array.FindIndex(sums, x => x >= want); var low = at == 0 ? 0 : le[at - 1]; Console.WriteLine($"  p99 from the added buckets: between {low} and {le[at]} ms, {low + (le[at] - low) * (want - sums[at - 1]) / (sums[at] - sums[at - 1]):0} ms by a straight line");
        Console.WriteLine($"  average of the three p99: {all.Average(s => P(s, .99)):0} ms; p99 of all requests: {P(all.SelectMany(s => s), .99):0} ms; p95 {P(all.SelectMany(s => s), .95):0} ms; p50 {P(all.SelectMany(s => s), .5):0} ms; average {all.SelectMany(s => s).Average():0} ms");
    }
    /// <summary>A page that asks n times. One answer in a hundred takes a second.</summary>
    public static void Tail()
    {
        var random = new Random(7); foreach (var calls in new[] { 1, 5, 20, 50, 100 }) { var slow = Enumerable.Range(0, 100_000).Count(_ => { for (var i = 0; i < calls; i++) { if (random.Next(100) == 0) { return true; } } return false; }); Console.WriteLine($"  {calls,3} calls: {slow / 1000.0:0.0} % of the pages wait a second"); }
    }
    /// <summary>The same measurement twelve times: time and bytes.</summary>
    public static void Noise()
    {
        static int Work() { var t = new StringBuilder(); for (var i = 0; i < 400; i++) { t.Append(CultureInfo.InvariantCulture, $"{i};{i * 1.5};"); } return t.ToString().Length; }
        for (var r = 0; r < 5; r++) { for (var i = 0; i < 300; i++) { Work(); } Thread.Sleep(120); }
        var times = new List<double>(); for (var r = 0; r < 12; r++) { var before = GC.GetAllocatedBytesForCurrentThread(); var w = Stopwatch.StartNew(); for (var i = 0; i < 400; i++) { Work(); } times.Add(w.Elapsed.TotalMicroseconds / 400); Console.Write($"  {times[^1]:0.0} µs/{(GC.GetAllocatedBytesForCurrentThread() - before) / 400} B"); }
        Console.WriteLine($"\n  slowest / fastest: {times.Max() / times.Min():0.00}");
    }
    /// <summary>1,000 objects that nobody needs any more. How many are still there after a full collection?</summary>
    public static void Suspects()
    {
        static void Case(string name, Action<Page> tie) { var all = new List<WeakReference>(); Make(all, tie); for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } Console.WriteLine($"  {name,-66} {all.Count(w => w.IsAlive),5} of 1000 still there"); }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Make(List<WeakReference> all, Action<Page> tie) { for (var i = 0; i < 1000; i++) { var p = new Page(); tie(p); all.Add(new WeakReference(p)); } }
        var stopping = new CancellationTokenSource(); Case("nobody knows them", _ => { });
        Case("event of a static class", p => Ticker.Changed += p.OnChanged); Case("the same, and -= at the end", p => { Ticker.Changed += p.OnChanged; Ticker.Changed -= p.OnChanged; });
        Case("static dictionary", p => Seen[Guid.NewGuid()] = p);
        Case("a Timer in a field, not disposed", p => p.StartTimer()); Case("the same, and disposed", p => { p.StartTimer(); p.Dispose(); });
        Case("registered with the token of the whole program", p => stopping.Token.Register(p.Stop)); Case("the same, and the registration disposed", p => { using var r = stopping.Token.Register(p.Stop); });
        Case("a lambda in a static list that only uses one number of it", p => { var id = p.Id; Todo.Add(() => id + 1); }); Case("a lambda that uses the object itself", p => Todo.Add(() => p.Id + 1));
        Case("a circle: two objects that know each other", p => { var other = new Page { Friend = p }; p.Friend = other; });
        GC.KeepAlive(stopping);
    }
    static class Ticker { public static event Action? Changed; public static void Tell() => Changed?.Invoke(); }
    static readonly Dictionary<Guid, Page> Seen = []; static readonly List<Func<int>> Todo = [];
    sealed class Page : IDisposable { Timer? _timer; public int Id = 7; public Page? Friend; public void OnChanged() => Id++; public void Stop() => Id = 0; public void StartTimer() => _timer = new Timer(_ => Id++, null, 60_000, 60_000); public void Dispose() => _timer?.Dispose(); }

    /// <summary>Something to look at in a dump: does it know the password?</summary>
    public static async Task SecretsAsync()
    {
        var connection = "Server=db;User=shop;Password=" + string.Concat("Winter", "2026!"); var header = "Bearer " + Convert.ToBase64String(Encoding.UTF8.GetBytes("ada@example.com")); Console.WriteLine($"ready {Environment.ProcessId}"); await Task.Delay(-1); GC.KeepAlive(connection); GC.KeepAlive(header);
    }
    /// <summary>Fills the memory until something happens: managed (the collector knows it) or native (it doesn't).</summary>
    public static unsafe void Fill(string kind)
    {
        Console.WriteLine($"ready {Environment.ProcessId}"); Console.WriteLine($"the collector may use {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e6:0} MB"); var kept = new List<byte[]>(); var total = 0;
        try { while (true) { if (kind == "managed") { var b = new byte[80_000]; b.AsSpan().Fill(1); kept.Add(b); if (kept.Count % 125 != 0) { continue; } } else { var p = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc(10_000_000); new Span<byte>(p, 10_000_000).Fill(1); } total += 10; if (total % 50 == 0) { Console.WriteLine($"{total} MB"); } Thread.Sleep(2); } }
        catch (OutOfMemoryException e) { Console.WriteLine($"{e.GetType().Name} at {total} MB: {e.Message}"); throw; }
    }
    /// <summary>An exception on a thread of its own, which nobody catches.</summary>
    public static void Crash() { Console.WriteLine($"ready {Environment.ProcessId}"); var t = new Thread(() => throw new InvalidOperationException("The order 4711 has no lines.")); t.Start(); t.Join(); }
}
