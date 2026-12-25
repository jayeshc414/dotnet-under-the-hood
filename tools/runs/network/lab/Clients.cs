using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Http.Resilience;

namespace NetworkLab;

/// <summary>Behind the lesson "HttpClient in depth".</summary>
static class Clients
{
    const string Api = "http://10.77.0.2:5000/";

    /// <summary>A new client for each request until the computer has no port left. LAB_PORTS="32768 33767" makes the range small.</summary>
    public static async Task PortsAsync(string[] args)
    {
        var range = File.ReadAllText("/proc/sys/net/ipv4/ip_local_port_range").Split('\t', ' ').Select(int.Parse).ToArray(); Tell.Line($"ports for outgoing connections: {range[0]} to {range[1]}, that's {range[1] - range[0] + 1:N0}");
        var limit = args.Length > 0 ? int.Parse(args[0]) : 3000; var w = Stopwatch.StartNew(); var n = 0; string? error = null;
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            while (error is null && n < limit) { try { using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); await c.GetStringAsync(Api); Interlocked.Increment(ref n); } catch (Exception e) { error ??= $"{e.GetType().Name}: {e.Message}{(e.InnerException is { } i ? $" <- {i.GetType().Name}: {i.Message}" : "")}"; } }
        }));
        Tell.Line($"a new client each time: {n} requests in {w.Elapsed.TotalSeconds:0.0} s, then: {error ?? "still fine"}"); Tell.Line($"sockets: {Sockets()}");
        var from = Stopwatch.StartNew(); while (from.Elapsed < TimeSpan.FromSeconds(75)) { await Task.Delay(1000); try { using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); await c.GetStringAsync(Api); break; } catch (HttpRequestException) { } }
        Tell.Line($"the next request works again after {from.Elapsed.TotalSeconds:0} s; sockets: {Sockets()}");
        using var one = new HttpClient(new SocketsHttpHandler { UseProxy = false }); w.Restart(); await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ => { for (var i = 0; i < limit / 20; i++) { await one.GetStringAsync(Api); } })); Tell.Line($"one client: {limit} requests in {w.Elapsed.TotalSeconds:0.0} s; sockets: {Sockets()}");
    }
    /// <summary>An evening: calm, then busy. Each request makes a client of its own. When do the ports run out?</summary>
    public static async Task RushAsync(string[] args)
    {
        var plan = args.Length > 0 ? args.Select(a => a.Split('x')).Select(a => (Rate: int.Parse(a[0]), Seconds: int.Parse(a[1]))).ToArray() : [(300, 80), (700, 60)]; var w = Stopwatch.StartNew(); int good = 0, bad = 0; var first = ""; var all = new List<Task>(); var next = 0.0; using var one = new HttpClient(new SocketsHttpHandler { UseProxy = false }); var shared = Environment.GetEnvironmentVariable("LAB_ONE") == "yes";
        foreach (var (rate, seconds) in plan)
        {
            var end = next + seconds; while (next < end)
            {
                if (next > 0 && (int)next % 10 == 0 && next - (int)next < 0.05) { var (g, b) = (Interlocked.Exchange(ref good, 0), Interlocked.Exchange(ref bad, 0)); Tell.Line($"{next,4:0} s  {rate} requests a second; {Sockets()}; answered {g}, failed {b}"); }
                for (var i = 0; i < rate / 20; i++) { all.Add(Task.Run(async () => { try { if (shared) { await one.GetStringAsync(Api); } else { using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); await c.GetStringAsync(Api); } Interlocked.Increment(ref good); } catch (Exception e) { Interlocked.Increment(ref bad); if (Interlocked.CompareExchange(ref first, $"{w.Elapsed.TotalSeconds:0} s: {e.GetType().Name}: {e.Message}{(e.InnerException is { } x ? " <- " + x.GetType().Name + ": " + x.Message : "")}", "") == "") { Tell.Line("first error at " + first); } } })); }
                next += 0.05; var wait = next - w.Elapsed.TotalSeconds; if (wait > 0) { await Task.Delay(TimeSpan.FromSeconds(wait)); }
            }
        }
        await Task.WhenAll(all); Tell.Line($"the end after {w.Elapsed.TotalSeconds:0} s; {Sockets()}");
    }
    static string Sockets() { using var p = Process.Start(new ProcessStartInfo("ss", ["-tanH", "dst", "10.77.0.2"]) { RedirectStandardOutput = true })!; return string.Join(", ", p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).GroupBy(l => l.Split(' ')[0]).Select(g => $"{g.Key} {g.Count()}").DefaultIfEmpty("none")); }

    /// <summary>Two people, one client. What does the server see?</summary>
    public static async Task CookiesAsync(string[] args)
    {
        foreach (var use in new[] { true, false })
        {
            using var shared = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = use });
            foreach (var person in new[] { "ada", "ben", "ada" }) { Tell.Line($"UseCookies {use}: a request for {person}, the server sees: {await shared.GetStringAsync(Api + "cookie/" + person)}"); }
        }
    }

    /// <summary>Time limits: an address where nobody is, and an answer that comes drop by drop.</summary>
    public static async Task LimitsAsync(string[] args)
    {
        const string nowhere = "http://10.77.0.99:5000/";
        await Time("nobody there, ConnectTimeout 3 s", h => h.ConnectTimeout = TimeSpan.FromSeconds(3), null, c => c.GetStringAsync(nowhere));
        await Time("nobody there, Timeout 8 s", null, 8, c => c.GetStringAsync(nowhere));
        await Time("drop by drop for 8 s, Timeout 3 s, GetStringAsync", null, 3, c => c.GetStringAsync(Api + "drip/8"));
        await Time("drop by drop for 8 s, Timeout 3 s, only the headers", null, 3, async c => { using var r = await c.GetAsync(Api + "drip/8", HttpCompletionOption.ResponseHeadersRead); return await r.Content.ReadAsStringAsync(); });
        await Time("the same, with a token for 3 s on the reading as well", null, 3, async c => { using var stop = new CancellationTokenSource(3000); using var r = await c.GetAsync(Api + "drip/8", HttpCompletionOption.ResponseHeadersRead, stop.Token); return await r.Content.ReadAsStringAsync(stop.Token); });
        if (args is ["all"]) { await Time("nobody there, nothing set", null, null, c => c.GetStringAsync(nowhere)); }
        static async Task Time(string what, Action<SocketsHttpHandler>? more, int? seconds, Func<HttpClient, Task<string>> ask)
        {
            var h = new SocketsHttpHandler { UseProxy = false }; more?.Invoke(h); using var c = new HttpClient(h); if (seconds is { } s) { c.Timeout = TimeSpan.FromSeconds(s); }
            var w = Stopwatch.StartNew(); string got; try { got = "ok, " + (await ask(c)).Length + " characters"; } catch (Exception e) { got = $"{e.GetType().Name}: {e.Message}{(e.InnerException is { } i ? $" <- {i.GetType().Name}: {i.Message}" : "")}"; }
            Tell.Line($"{what,-54} {w.Elapsed.TotalSeconds,5:0.0} s  {got}");
        }
    }

    record Row(int Id, string Name, decimal Total);

    /// <summary>One large answer, read as a whole and piece by piece: memory and the time until something can be shown.</summary>
    public static async Task LargeAsync(string[] args)
    {
        var rows = args.Length > 0 ? int.Parse(args[0]) : 500_000; using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); await c.GetStringAsync(Api + "rows/10");
        for (var warm = 0; warm < 2; warm++)
        {
            var say = warm == 1;
            await Measure("GetStringAsync, then parse", async first => { var s = await c.GetStringAsync(Api + "rows/" + rows); var all = JsonSerializer.Deserialize<Row[]>(s, JsonSerializerOptions.Web)!; first(); return all.Sum(r => r.Total); });
            await Measure("GetFromJsonAsync", async first => { var all = (await c.GetFromJsonAsync<Row[]>(Api + "rows/" + rows))!; first(); return all.Sum(r => r.Total); });
            await Measure("GetFromJsonAsAsyncEnumerable", async first => { var sum = 0m; await foreach (var r in c.GetFromJsonAsAsyncEnumerable<Row>(Api + "rows/" + rows)) { if (sum == 0) { first(); } sum += r!.Total; } return sum; });
            async Task Measure(string what, Func<Action, Task<decimal>> work)
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); var start = GC.GetTotalMemory(true); long peak = 0; var stop = new CancellationTokenSource(); var watch = Task.Run(async () => { while (!stop.IsCancellationRequested) { peak = Math.Max(peak, GC.GetTotalMemory(false) - start); await Task.Delay(5); } });
                var w = Stopwatch.StartNew(); double at = 0; var sum = await work(() => at = w.Ms()); var end = w.Ms(); stop.Cancel(); await watch; if (say) { Tell.Line($"{what,-30} the first row after {at,6:0} ms, all after {end,6:0} ms, memory at most {peak / 1e6,6:0.0} MB"); }
            }
        }
    }

    /// <summary>Answers that nobody closes keep their connection.</summary>
    public static async Task ForgottenAsync(string[] args)
    {
        foreach (var close in new[] { false, true })
        {
            using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false, MaxConnectionsPerServer = 10 }) { Timeout = TimeSpan.FromSeconds(4) }; var before = await Count(); var n = 0; var w = Stopwatch.StartNew(); var kept = new List<HttpResponseMessage>();
            try { for (; n < 50; n++) { var r = await c.GetAsync(Api + "bytes/200000", HttpCompletionOption.ResponseHeadersRead); if (!r.IsSuccessStatusCode) { break; } if (close) { r.Dispose(); } else { kept.Add(r); } } Tell.Line($"closed: {close}; {n} requests in {w.Ms():0} ms, {await Count() - before} connections"); }
            catch (Exception e) { Tell.Line($"closed: {close}; {n} requests, then after {w.Ms():0} ms: {e.GetType().Name}: {e.Message}"); }
        }
        static async Task<int> Count() { using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); return int.Parse(await c.GetStringAsync(Api + "connections")) - 1; }
    }

    /// <summary>Many calls at once: as many connections as calls, or a limit.</summary>
    public static async Task CrowdAsync(string[] args)
    {
        foreach (var max in new[] { int.MaxValue, 100, 20 })
        {
            using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false, MaxConnectionsPerServer = max }); var before = int.Parse(await new HttpClient(new SocketsHttpHandler { UseProxy = false }).GetStringAsync(Api + "connections")); var w = Stopwatch.StartNew(); var times = new ConcurrentBag<double>();
            await Task.WhenAll(Enumerable.Range(0, 1000).Select(async _ => { await c.GetStringAsync(Api + "wait/50"); times.Add(w.Ms()); }));
            var opened = int.Parse(await new HttpClient(new SocketsHttpHandler { UseProxy = false }).GetStringAsync(Api + "connections")) - before - 1; Tell.Line($"1,000 calls at once, limit {(max == int.MaxValue ? "none" : max)}: {opened} connections, all done after {w.Ms():0} ms, half after {times.Order().ElementAt(500):0} ms");
        }
    }

    /// <summary>A server that hangs, and the standard handler for resilience in front of it: when does it try, when does it give up?</summary>
    public static async Task PatienceAsync(string[] args)
    {
        var w = new Stopwatch(); var services = new ServiceCollection(); services.AddLogging();
        services.AddHttpClient("shop").ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false }).AddStandardResilienceHandler();
        services.AddHttpClient("shop").AddHttpMessageHandler(() => new Attempt(w));
        await using var provider = services.BuildServiceProvider(); var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("shop"); Tell.Line($"HttpClient.Timeout is now {client.Timeout}");
        w.Start(); try { await client.GetStringAsync(Api + "wait/60000"); } catch (Exception e) { Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  the caller gets {e.GetType().Name}: {e.Message}"); }
    }
    sealed class Attempt(Stopwatch w) : DelegatingHandler
    {
        int _n;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) { var n = ++_n; Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  attempt {n} starts"); try { return await base.SendAsync(r, c); } catch (OperationCanceledException) { Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  attempt {n} is given up"); throw; } }
    }

    /// <summary>What AddStandardResilienceHandler sets, read from the package itself.</summary>
    public static Task DefaultsAsync(string[] args)
    {
        var o = new HttpStandardResilienceOptions();
        Tell.Line($"whole request: at most {o.TotalRequestTimeout.Timeout.TotalSeconds} s; one attempt: at most {o.AttemptTimeout.Timeout.TotalSeconds} s; repeats: {o.Retry.MaxRetryAttempts}, first pause {o.Retry.Delay.TotalSeconds} s, {o.Retry.BackoffType}, jitter {o.Retry.UseJitter}");
        Tell.Line($"breaker: {o.CircuitBreaker.FailureRatio:P0} of at least {o.CircuitBreaker.MinimumThroughput} calls in {o.CircuitBreaker.SamplingDuration.TotalSeconds} s, opens for {o.CircuitBreaker.BreakDuration.TotalSeconds} s; at once: {o.RateLimiter.DefaultRateLimiterOptions.PermitLimit}, queue {o.RateLimiter.DefaultRateLimiterOptions.QueueLimit}");
        var h = new SocketsHttpHandler(); using var c = new HttpClient();
        Tell.Line($"HttpClient.Timeout {c.Timeout.TotalSeconds} s; ConnectTimeout {h.ConnectTimeout}; PooledConnectionLifetime {h.PooledConnectionLifetime}; PooledConnectionIdleTimeout {h.PooledConnectionIdleTimeout}; MaxConnectionsPerServer {h.MaxConnectionsPerServer}; UseCookies {h.UseCookies}; MaxResponseContentBufferSize {c.MaxResponseContentBufferSize:N0}; response headers {h.MaxResponseHeadersLength} KB"); return Task.CompletedTask;
    }
}
