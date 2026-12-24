using System.Diagnostics;
using System.Text.Json;

// The same API in containers with different CPU limits. Needs Docker and the image from tools/runs/cluster (uth-shop:1).
static class CpuLimit
{
    const int WarmUpSeconds = 32, MeasureSeconds = 10, Calls = 4;

    record Stats(int Processors, bool ServerGC, int Collections, double GcPauseMs, double CpuSeconds, Dictionary<string, long>? CpuStat);
    record Box(string Name, string Id, HttpClient Http);

    public static async Task Run()
    {
        var boxes = new List<Box>();
        try
        {
            var port = 5490;
            foreach (var (name, options) in new (string, string[])[]
            {
                ("limit 0.5 CPU", ["--cpus", "0.5"]), ("limit 1 CPU", ["--cpus", "1"]), ("limit 2 CPUs", ["--cpus", "2"]), ("no limit", []),
                ("limit 0.5 CPU, DOTNET_PROCESSOR_COUNT=4", ["--cpus", "0.5", "-e", "DOTNET_PROCESSOR_COUNT=4"]),
                ("limit 0.5 CPU, DOTNET_TieredCompilation=0", ["--cpus", "0.5", "-e", "DOTNET_TieredCompilation=0"]),
            })
            {
                port++; var id = (await Docker(["run", "-d", "--rm", "-p", $"127.0.0.1:{port}:8080", .. options, "uth-shop:1"])).Trim();
                boxes.Add(new Box(name, id, Web.Client(port, timeoutMs: 10_000)));
            }
            Console.WriteLine($"after a start: 20 small requests a second, milliseconds of CPU for each request, second by second");
            foreach (var line in await Task.WhenAll(boxes.Select(WarmUp))) { Console.WriteLine(line); }

            Console.WriteLine($"after the warm-up: a page that makes {Calls} calls at once, twice a second");
            foreach (var box in boxes.SkipLast(1)) { await Measure(box); }                             // one at a time, so that they don't disturb each other
        }
        finally { foreach (var box in boxes) { await Docker(["rm", "-f", box.Id]); } }
    }

    /// <summary>New code starts unoptimised. The JIT compiles the busy methods again in the background, and that takes CPU too.</summary>
    static async Task<string> WarmUp(Box box)
    {
        for (var i = 0; ; i++) { try { await box.Http.GetStringAsync("/health/live"); break; } catch (HttpRequestException) when (i < 100) { await Task.Delay(100); } }
        var costs = new List<double>(); var before = (await Read(box)).CpuSeconds;
        for (var second = 0; second < WarmUpSeconds; second++)
        {
            var end = Task.Delay(1000);
            await Task.WhenAll(Enumerable.Range(0, 20).Select(async i => { await Task.Delay(i / 4 * 200); await box.Http.GetStringAsync("/work"); }));
            await end; var now = (await Read(box)).CpuSeconds; costs.Add((now - before) * 1000 / 20); before = now;
        }
        var last = await Read(box);
        return $"{box.Name}: {string.Join(' ', costs.Select(c => c.ToString("F1")))}\n  ProcessorCount {last.Processors}, server GC {last.ServerGC}, {last.Collections} collections took {last.GcPauseMs:F0} ms in all";
    }

    static async Task Measure(Box box)
    {
        await Task.Delay(500); var before = await Read(box); var clock = Stopwatch.StartNew(); var pages = new List<double[]>();
        await Task.WhenAll(Enumerable.Range(0, MeasureSeconds * 2).Select(async p =>
        {
            await Task.Delay(p * 500 + p * 7 % 100);                                                   // not in step with the kernel's 100 ms periods
            var sw = Stopwatch.StartNew();
            var calls = await Task.WhenAll(Enumerable.Range(0, Calls).Select(async _ => { await box.Http.GetStringAsync("/work?times=50"); return sw.Elapsed.TotalMilliseconds; }));
            lock (pages) { pages.Add([.. calls.Order()]); }
        }));
        var seconds = clock.Elapsed.TotalSeconds; var after = await Read(box); long Delta(string k) => (after.CpuStat?.GetValueOrDefault(k) ?? 0) - (before.CpuStat?.GetValueOrDefault(k) ?? 0);
        var waited = Delta("throttled_usec") / 1000 + Delta("throttled_time") / 1_000_000;              // cgroup v2, v1
        var times = pages.Select(p => p[^1]).ToList(); var typical = pages.OrderBy(p => p[^1]).ElementAt(pages.Count / 2);
        Console.WriteLine($"{box.Name}: CPU used {(after.CpuSeconds - before.CpuSeconds) / seconds:F2} cores, {(after.CpuSeconds - before.CpuSeconds) * 1000 / pages.Count:F0} ms a page, "
            + $"page p50 {Web.Percentile(times, 50):F0} ms, slowest {times.Max():F0} ms, throttled in {Delta("nr_throttled")} of {Delta("nr_periods")} periods, {waited} ms of waiting");
        Console.WriteLine($"  a typical page: answers after {string.Join(", ", typical.Select(t => t.ToString("F0")))} ms");
    }

    static async Task<Stats> Read(Box box) => JsonSerializer.Deserialize<Stats>(await box.Http.GetStringAsync("/stats"), JsonSerializerOptions.Web)!;

    static async Task<string> Docker(string[] args)
    {
        using var p = Process.Start(new ProcessStartInfo("docker", args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var text = await p.StandardOutput.ReadToEndAsync(); await p.WaitForExitAsync(); return text;
    }
}
