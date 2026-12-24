using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

// A report endpoint that caches its results in a static dictionary, keyed by the whole query string.
static class Leak
{
    static readonly ConcurrentDictionary<string, string> Cache = new();

    static string BuildReport(string customer) => $"report for {customer} " + new string('x', 1500);

    static bool Before(string customer, long t)                     // the page adds t=<now> to every request to defeat browser caching
    {
        var key = $"customer={customer}&t={t}";
        var hit = Cache.ContainsKey(key);
        Cache.GetOrAdd(key, _ => BuildReport(customer));
        return hit;
    }

    static readonly MemoryCache Bounded = new(new MemoryCacheOptions { SizeLimit = 5_000 });

    static bool After(string customer, long t)                      // the key holds only what changes the answer; the cache has a limit
    {
        var hit = Bounded.TryGetValue(customer, out _);
        if (!hit) { Bounded.Set(customer, BuildReport(customer), new MemoryCacheEntryOptions { Size = 1, SlidingExpiration = TimeSpan.FromMinutes(5) }); }
        return hit;
    }

    public static async Task Run()
    {
        foreach (var (name, handle) in new (string, Func<string, long, bool>)[] { ("before", Before), ("after", After) })
        {
            long t = 0; var rng = new Random(3);
            Console.WriteLine($"{name}: requests, heap after a full GC, cache hits");
            var start = GC.GetTotalMemory(true);
            for (var step = 1; step <= 8; step++)
            {
                var hits = 0;
                for (var i = 0; i < 10_000; i++) { if (handle($"C-{rng.Next(2000)}", ++t)) { hits++; } }
                Console.WriteLine($"  {step * 10_000,6:N0}  {(GC.GetTotalMemory(true) - start) / 1048576.0,6:F1} MB  {hits / 100.0:F0}%");
                if (name == "before" && step is 1 or 5) { await Dump($"after {step * 10_000:N0} requests"); }
            }
            GC.KeepAlive(Cache);
        }
    }

    /// <summary>The same requests until the process dies. Run it in a container with a memory limit.</summary>
    public static void Forever()
    {
        long t = 0; var rng = new Random(3);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.WriteLine($"unhandled {e.ExceptionObject.GetType().Name} after {t:N0} requests");
        Console.WriteLine($"heap limit: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576} MB");
        while (true) { Before($"C-{rng.Next(2000)}", ++t); if (t % 20_000 == 0) { Console.WriteLine($"{t:N0} requests, heap {GC.GetTotalMemory(false) / 1048576} MB, process {Environment.WorkingSet / 1048576} MB"); } }
    }

    // What dotnet-gcdump says is on the heap, biggest types first. Set UTH_GCDUMP to the tool's path.
    static async Task Dump(string when)
    {
        if (Environment.GetEnvironmentVariable("UTH_GCDUMP") is not { } tool) { return; }
        var file = Path.Combine(Path.GetTempPath(), $"uth-{Guid.NewGuid():N}.gcdump");
        async Task<string> Exec(params string[] a)
        {
            using var p = Process.Start(new ProcessStartInfo(tool, a) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var text = await p.StandardOutput.ReadToEndAsync(); await p.WaitForExitAsync(); return text;
        }
        await Exec("collect", "-p", Environment.ProcessId.ToString(), "-o", file);
        Console.WriteLine($"  gcdump {when}:");
        // counts only: on a large heap the tool samples, and its sizes are estimates
        var rows = (await Exec("report", file)).Split('\n').Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*([\d,]+)\s+([\d,]+)\s+(\S.*?)(?:  \[.*)?\s*$")).Where(m => m.Success)
            .Select(m => (Count: long.Parse(m.Groups[2].Value.Replace(",", "")), Type: m.Groups[3].Value.Trim())).OrderByDescending(r => r.Count).Take(4);
        foreach (var r in rows) { Console.WriteLine($"    {r.Count,7:N0} x {r.Type}"); }
        File.Delete(file);
    }
}
