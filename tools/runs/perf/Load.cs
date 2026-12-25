using System.Collections.Concurrent;
using System.Diagnostics;

namespace PerfLab;

/// <summary>warm=url: warms the program up at another server first, so that only the asked one is cold. load closed url callers seconds: each caller waits for the answer, then asks again. load open url rate seconds: so many a second, whatever happens.</summary>
static class Load
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task RunAsync(string[] args)
    {
        var (url, n, seconds) = (args[1], int.Parse(args[2]), double.Parse(args[3])); await Http.GetStringAsync(args.FirstOrDefault(a => a.StartsWith("warm="))?[5..] ?? url); var all = new ConcurrentBag<(double At, double Ms)>(); var failed = 0; var w = Stopwatch.StartNew();
        async Task OneAsync(double planned) { var from = w.Elapsed.TotalMilliseconds; try { await Http.GetStringAsync(url); all.Add((from, w.Elapsed.TotalMilliseconds - (planned >= 0 ? planned : from))); } catch (Exception) { Interlocked.Increment(ref failed); } }
        if (args[0] == "closed") { await Task.WhenAll(Enumerable.Range(0, n).Select(async _ => { while (w.Elapsed.TotalSeconds < seconds) { await OneAsync(-1); } })); }
        else { var tasks = new List<Task>(); for (var i = 0L; i < n * seconds; i++) { var at = i * 1000.0 / n; var wait = at - w.Elapsed.TotalMilliseconds; if (wait > 1) { await Task.Delay((int)wait); } tasks.Add(OneAsync(at)); } await Task.WhenAll(tasks); }
        var ms = all.Select(a => a.Ms).Order().ToArray(); double P(double p) => ms.Length == 0 ? 0 : ms[Math.Min(ms.Length - 1, (int)(ms.Length * p))];
        Console.WriteLine($"{args[0]} {n}: {ms.Length / Math.Max(seconds, all.Count == 0 ? seconds : all.Max(a => a.At) / 1000):0} answers a second, p50 {P(.5):0.0} ms, p95 {P(.95):0.0} ms, p99 {P(.99):0.0} ms, longest {P(1):0} ms, average {(ms.Length == 0 ? 0 : ms.Average()):0.0} ms{(failed > 0 ? $", {failed} failed" : "")}");
        if (args.Contains("seconds")) { foreach (var g in all.GroupBy(a => (int)(a.At / 1000)).OrderBy(g => g.Key)) { var s = g.Select(a => a.Ms).Order().ToArray(); Console.WriteLine($"  second {g.Key,2}: {s.Length} started, p50 {s[s.Length / 2]:0} ms, longest {s[^1]:0} ms"); } }
    }
}
