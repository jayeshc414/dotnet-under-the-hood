// Server and load generator run as separate processes so the load generator has its own thread pool.
//   dotnet p99.dll serve        an API: each request waits 50 ms on a downstream call
//   dotnet p99.dll load 200 40  open-loop load at 200 req/s; at the halfway mark it calls /deploy,
//                               which changes one line in the handler: await becomes .Wait()
using System.Collections.Concurrent;
using System.Diagnostics;

if (args[0] == "serve")
{
    var v2 = false;
    var b = WebApplication.CreateSlimBuilder();
    b.Logging.ClearProviders();
    b.WebHost.UseUrls("http://127.0.0.1:5400");
    var app = b.Build();
    app.MapGet("/tickets/{id}", async (int id) =>
    {
        if (v2) Task.Delay(50).Wait();     // v2: blocks a pool thread for the whole wait
        else await Task.Delay(50);         // v1: the thread goes back to the pool while waiting
        return Results.Ok(new { id });
    });
    var sw0 = Stopwatch.StartNew();
    app.MapPost("/deploy", () => { v2 = true; Console.WriteLine($"deploy at {sw0.Elapsed.TotalSeconds:F1}"); return "v2"; });
    app.MapPost("/rollback", () => { v2 = false; Console.WriteLine($"rollback at {sw0.Elapsed.TotalSeconds:F1}"); return "v1"; });
    new Thread(() => { while (true) { Console.WriteLine($"pool {sw0.Elapsed.TotalSeconds:F1} {ThreadPool.ThreadCount} {ThreadPool.PendingWorkItemCount}"); Thread.Sleep(1000); } }) { IsBackground = true }.Start();
    await app.RunAsync();
    return;
}

var rate = int.Parse(args[1]); var seconds = int.Parse(args[2]); var deployAt = seconds / 3; var rollbackAt = 2 * seconds / 3; var rolledBack = false;
using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 2000 }) { BaseAddress = new Uri("http://127.0.0.1:5400"), Timeout = TimeSpan.FromSeconds(10) };
for (var i = 0; i < 100; i++) await http.GetAsync($"/tickets/{i}");
var lat = new ConcurrentBag<(int sec, double ms, bool ok)>();
var sw = Stopwatch.StartNew(); var pending = new List<Task>(); var interval = 1000.0 / rate; long n = 0; var deployed = false;
while (sw.Elapsed.TotalSeconds < seconds)
{
    if (!deployed && sw.Elapsed.TotalSeconds >= deployAt) { deployed = true; _ = http.PostAsync("/deploy", null); }
    if (!rolledBack && sw.Elapsed.TotalSeconds >= rollbackAt) { rolledBack = true; _ = http.PostAsync("/rollback", null); }
    while (n < (long)(sw.Elapsed.TotalMilliseconds / interval))
    {
        var start = sw.Elapsed.TotalMilliseconds; var s0 = (int)(start / 1000); var id = n++;
        pending.Add(Task.Run(async () =>
        {
            try { (await http.GetAsync($"/tickets/{id}")).EnsureSuccessStatusCode(); lat.Add((s0, sw.Elapsed.TotalMilliseconds - start, true)); }
            catch { lat.Add((s0, sw.Elapsed.TotalMilliseconds - start, false)); }
        }));
    }
    Thread.Sleep(2);
}
await Task.WhenAll(pending);
Console.WriteLine($"cores {Environment.ProcessorCount}, rate {rate}/s, deploy at {deployAt}s, rollback at {rollbackAt}s, requests {lat.Count}, failed {lat.Count(x => !x.ok)}");
Console.WriteLine("sec p50 p99 failed");
foreach (var g in lat.GroupBy(x => x.sec).OrderBy(g => g.Key))
{
    var v = g.Select(x => x.ms).OrderBy(x => x).ToArray();
    Console.WriteLine($"{g.Key} {v[v.Length / 2]:F0} {v[Math.Min(v.Length - 1, (int)(v.Length * 0.99))]:F0} {g.Count(x => !x.ok)}");
}
