using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PerfLab;

/// <summary>One path for each illness. Run every one in a process of its own, so that they don't mix.</summary>
static class Shop
{
    static int _sum;
    static readonly Dictionary<int, byte[]> Cache = [];
    sealed record Line(int Id, int Amount, string Sku); static readonly List<Line> Many = [];
    static readonly ConcurrentQueue<byte[]> Kept = new(); static readonly SemaphoreSlim Connections = new(10); static readonly object Gate = new(); static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false });
    static readonly string[] Quantities = [.. Enumerable.Range(1, 40).Select(i => i % 5 == 0 ? "n/a" : i.ToString())]; static readonly Meter Meter = new("Shop"); static readonly UpDownCounter<int> Waiting = Meter.CreateUpDownCounter<int>("shop.connections.waiting");   // reports changes: whoever starts to listen later doesn't know how many there were before
    static int _waiting; static readonly ObservableGauge<int> WaitingNow = Meter.CreateObservableGauge("shop.connections.waiting_now", () => Volatile.Read(ref _waiting)); static readonly Histogram<double> WaitTime = Meter.CreateHistogram<double>("shop.connections.wait_time", "s");
    static readonly ConcurrentBag<double> Durations = []; static volatile bool _paused;

    public static async Task RunAsync(string[] args)
    {
        var b = WebApplication.CreateBuilder(args); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://localhost:" + (b.Configuration["port"] ?? "5600")); var app = b.Build(); var backend = b.Configuration["backend"] ?? "http://localhost:5700";
        app.MapGet("/healthy", async () => { await Task.Delay(2); return new { id = 7, total = 84.0 }; });
        app.MapGet("/cpu", () => { var hash = Rfc2898DeriveBytes.Pbkdf2("a password", "salt and pepper"u8, 10_000, HashAlgorithmName.SHA256, 32); return Convert.ToHexString(hash)[..8]; });
        app.MapGet("/garbage", async () => { var sum = 0; for (var i = 0; i < 200; i++) { var page = new byte[8_000]; page[i] = 1; sum += page.Length; } await Task.Delay(2); return sum; });
        app.MapGet("/leak", async () => { Kept.Enqueue(new byte[20_000]); await Task.Delay(2); return Kept.Count; });
        app.MapGet("/fill/{millions:int}", (int millions) => { Many.AddRange(Enumerable.Range(0, millions * 1_000_000).Select(i => new Line(i, i % 7, $"SKU-{i % 100_000:00000}"))); return Many.Count; });
        app.MapGet("/blocked", () => Http.GetStringAsync(backend + "/slow/100").Result);                       // a thread stands there until the answer comes
        app.MapGet("/awaited", async () => await Http.GetStringAsync(backend + "/slow/100"));
        app.MapGet("/connection", async () =>                                                                    // ten connections, 50 callers
        {
            var w = Stopwatch.StartNew(); Waiting.Add(1); Interlocked.Increment(ref _waiting); await Connections.WaitAsync(); Waiting.Add(-1); Interlocked.Decrement(ref _waiting); WaitTime.Record(w.Elapsed.TotalSeconds);
            try { await Task.Delay(20); } finally { Connections.Release(); }
            return "ok";
        });
        app.MapGet("/checkout", (int? faster, int? together, int? later) => CheckoutAsync(backend, faster == 1, together == 1, later == 1));
        app.MapGet("/lock", () => { lock (Gate) { Thread.SpinWait(20_000); _sum++; } return "ok"; });                 // the work inside
        app.MapGet("/lock/short", () => { Thread.SpinWait(20_000); lock (Gate) { _sum++; } return "ok"; });          // the work outside, only the sum inside
        app.MapGet("/lock/none", () => { Thread.SpinWait(20_000); Interlocked.Increment(ref _sum); return "ok"; });
        app.MapGet("/quantities/{how}", (string how) => { var sum = 0; foreach (var q in Quantities) { if (how == "try") { if (int.TryParse(q, out var n)) { sum += n; } } else { try { sum += int.Parse(q); } catch (FormatException) { } } } return sum; });   // 40 fields, 8 of them without a number
        app.MapGet("/slow/{ms:int}", async (int ms) => { await Task.Delay(ms); return "ok"; });

        app.MapGet("/order", (int? @fixed) => Order.Handle(@fixed == 1));                                       // for the flame graph; ?fixed=1: the expression is built once
        app.MapGet("/page", () => new ProductPage().Title);                                                     // for the dump: a page that listens to an event of the shop, and never stops
        app.MapGet("/cached/{id:int}", (int id) => { lock (Cache) { if (!Cache.ContainsKey(id)) { if (Cache.Count == 500) { Cache.Remove(Cache.Keys.First()); } Cache[id] = new byte[50_000]; } return Cache.Count; } });   // at most 500 pictures
        app.MapGet("/price", () => { return PriceFeed.Tell(); });
        app.MapGet("/native/{mb:int}", (int mb) => { unsafe { var p = (byte*)NativeMemory.Alloc((nuint)mb * 1_000_000); NativeMemory.Fill(p, (nuint)mb * 1_000_000, 1); } return "ok"; });
        app.MapGet("/export/{version}", Export.HandleAsync);
        app.MapGet("/pause/{ms:int}", (int ms) => { _paused = true; Thread.Sleep(ms); _paused = false; return "ok"; });   // everybody waits, like during a long collection
        app.MapGet("/quick", async () => { while (_paused) { await Task.Delay(1); } await Task.Delay(4); return "ok"; });
        app.MapGet("/work/{us:int}", (int us) => { var until = Stopwatch.GetTimestamp() + us * (Stopwatch.Frequency / 1_000_000); while (Stopwatch.GetTimestamp() < until) { } return "ok"; });
        app.MapGet("/collect", () => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return new { heap = GC.GetTotalMemory(false), working = Environment.WorkingSet }; });
        app.MapGet("/", () => "ok");
        if (b.Configuration["watch"] is { } file) { Watch(file); }
        if (b.Configuration["threads"] is { } n) { ThreadPool.SetMinThreads(int.Parse(n), int.Parse(n)); }
        await app.StartAsync(); Console.WriteLine($"ready {Environment.ProcessId}"); await app.WaitForShutdownAsync();
    }

    /// <summary>One order: the basket, three prices, the sum, the payment, a mail. Returns when each step began and ended, and the processor time of the whole process.</summary>
    static async Task<object> CheckoutAsync(string backend, bool faster, bool together, bool later)
    {
        var w = Stopwatch.StartNew(); var steps = new List<object>(); var cpu = Environment.CpuUsage.TotalTime;
        async Task StepAsync(string name, Func<Task> work) { var from = w.Elapsed.TotalMilliseconds; await work(); lock (steps) { steps.Add(new { name, from, ms = w.Elapsed.TotalMilliseconds - from }); } }
        Task Ask(int ms) => Http.GetStringAsync($"{backend}/slow/{ms}");
        await StepAsync("basket", () => Ask(12));
        if (together) { await Task.WhenAll(Enumerable.Range(1, 3).Select(i => StepAsync("price " + i, () => Ask(35)))); } else { for (var i = 1; i <= 3; i++) { await StepAsync("price " + i, () => Ask(35)); } }
        await StepAsync("sum", () => { var until = Stopwatch.GetTimestamp() + (faster ? 4_500 : 9_000) * (Stopwatch.Frequency / 1_000_000); while (Stopwatch.GetTimestamp() < until) { } return Task.CompletedTask; });
        await StepAsync("payment", () => Ask(180)); if (!later) { await StepAsync("mail", () => Ask(20)); }
        return new { total = w.Elapsed.TotalMilliseconds, cpu = (Environment.CpuUsage.TotalTime - cpu).TotalMilliseconds, steps };
    }

    /// <summary>Writes one line a second from a thread of its own, which also works when the pool is starving. The durations are those that ASP.NET Core reports.</summary>
    static void Watch(string file)
    {
        var listener = new MeterListener { InstrumentPublished = (i, l) => { if (i.Name == "http.server.request.duration") { l.EnableMeasurementEvents(i); } } };
        listener.SetMeasurementEventCallback<double>((_, value, _, _) => Durations.Add(value * 1000)); listener.Start(); var process = Process.GetCurrentProcess();
        new Thread(() =>
        {
            for (var s = 0; ; s++)
            {
                var d = Durations.ToArray(); Durations.Clear(); Array.Sort(d); process.Refresh();
                File.AppendAllText(file, $"{s} threads {ThreadPool.ThreadCount} queue {ThreadPool.PendingWorkItemCount} answered {d.Length} server-p50 {(d.Length == 0 ? 0 : d[d.Length / 2]):0} server-p99 {(d.Length == 0 ? 0 : d[(int)(d.Length * .99)]):0} heap {GC.GetTotalMemory(false) / 1e6:0} working {process.WorkingSet64 / 1e6:0}\n"); Thread.Sleep(1000);
            }
        }) { IsBackground = true, Name = "watch" }.Start();
    }

    /// <summary>Listens for new prices as long as it lives. And it lives as long as somebody knows it: the event does.</summary>
    public sealed class ProductPage
    {
        readonly byte[] _picture = new byte[50_000]; public string Title => $"Product, {_picture.Length} bytes";
        public ProductPage() => PriceFeed.Changed += OnPriceChanged;
        void OnPriceChanged(object? sender, EventArgs e) => _picture[0]++;
    }
}

/// <summary>Tells everybody who has asked about new prices. Static, so it lives as long as the program.</summary>
static class PriceFeed
{
    public static event EventHandler? Changed;
    public static int Tell() { Changed?.Invoke(null, EventArgs.Empty); return Changed?.GetInvocationList().Length ?? 0; }
}
