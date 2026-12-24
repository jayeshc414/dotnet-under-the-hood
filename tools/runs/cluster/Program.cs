// One image for the Kubernetes and CPU-limit scenarios. ROLE=api (the default), load, or db.
using System.Diagnostics;
using System.Text.Json;

static string Env(string name, string otherwise) => Environment.GetEnvironmentVariable(name) ?? otherwise;

if (Env("ROLE", "api") == "load")                                     // 20 requests a second to the service, one line of counts per second
{
    using var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero, ConnectTimeout = TimeSpan.FromSeconds(1) }) { Timeout = TimeSpan.FromSeconds(1) };
    while (true)
    {
        var wait = Task.Delay(1000);
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await Task.Delay(i * 45);
            try { return (await http.GetAsync(Env("TARGET", "http://shop/"))).IsSuccessStatusCode; } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
        }));
        await wait; Console.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()} ok {results.Count(r => r)} failed {results.Count(r => !r)}");
    }
}

var b = WebApplication.CreateBuilder(args);
b.Logging.ClearProviders(); b.WebHost.UseUrls("http://0.0.0.0:8080");
if (Env("ROLE", "api") == "api") { b.Services.AddHostedService<WarmUp>(); }
var app = b.Build();
using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
app.MapGet("/", () => "shop");
app.MapGet("/health/live", () => "ok");
app.MapGet("/health", async () =>                                      // also asks the database, if there is one
{
    if (Env("DB", "") is not { Length: > 0 } db) { return Results.Ok("ok"); }
    try { await client.GetStringAsync(db); return Results.Ok("ok"); } catch { return Results.StatusCode(503); }
});

var items = Enumerable.Range(1, 400).Select(i => new Item(i, $"product {i}", i * 1.25m, ["red", "blue"])).ToArray();
app.MapGet("/work", (int? times) =>                                    // a few milliseconds of CPU: build and parse some JSON
{
    var total = 0m;
    for (var i = 0; i < (times ?? 6); i++) { total += JsonSerializer.Deserialize<Item[]>(JsonSerializer.Serialize(items))!.Sum(x => x.Price); }
    return total;
});
app.MapGet("/stats", () => new
{
    processors = Environment.ProcessorCount, serverGC = System.Runtime.GCSettings.IsServerGC, collections = GC.CollectionCount(0), gcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds, cpuSeconds = Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds,
    // the kernel's throttling counters: cgroup v2, or v1 on older hosts
    cpuStat = new[] { "/sys/fs/cgroup/cpu.stat", "/sys/fs/cgroup/cpu/cpu.stat" }.Where(File.Exists).Take(1).SelectMany(File.ReadAllLines).Select(l => l.Split(' ')).ToDictionary(p => p[0], p => long.Parse(p[1])),
});
app.Run();

record Item(int Id, string Name, decimal Price, string[] Tags);

/// <summary>Loads the price lists before the server starts to listen, as any hosted service's StartAsync does.</summary>
class WarmUp : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        var seconds = int.Parse(Environment.GetEnvironmentVariable("WARMUP_SECONDS") ?? "0");
        Console.WriteLine($"loading price lists ({seconds} s)"); await Task.Delay(TimeSpan.FromSeconds(seconds), ct); Console.WriteLine("ready");
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
