using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Quic;

namespace NetworkLab;

/// <summary>Behind the lesson "HTTP/1.1, HTTP/2 and HTTP/3".</summary>
static class Versions
{
    // .NET needs libmsquic and IPv6 for HTTP/3. Without them the runs leave it out; versions/run.sh measures it with a browser.
    static readonly string[] All = QuicConnection.IsSupported ? ["1.1", "2.0", "3.0"] : ["1.1", "2.0"];
    static HttpClient Client(string version, int connections = 6) => new(Journey.Handler(h => { h.MaxConnectionsPerServer = version == "1.1" ? connections : int.MaxValue; })) { DefaultRequestVersion = new Version(version), DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact, Timeout = TimeSpan.FromSeconds(100) };

    /// <summary>A page with many small files. HTTP/1.1 with six connections, as browsers do it.</summary>
    public static async Task ManyAsync(string[] args)
    {
        var (files, size, rounds) = (args.Length > 0 ? int.Parse(args[0]) : 100, args.Length > 1 ? int.Parse(args[1]) : 8000, args.Length > 2 ? int.Parse(args[2]) : 3);
        foreach (var v in All) { using var warm = Client(v); try { await warm.GetByteArrayAsync("https://api.lab:5001/bytes/10"); } catch (Exception e) { Tell.Line($"HTTP/{v}: {e.Message}"); } }
        foreach (var v in All)
        {
            var times = new List<double>(); var slowest = new List<double>(); int? opened = null;
            for (var i = 0; i < rounds; i++)
            {
                using var client = Client(v); var before = int.Parse(await new HttpClient(Journey.Handler()).GetStringAsync("http://api.lab:5000/connections")); var w = Stopwatch.StartNew(); var each = new ConcurrentBag<double>();
                await Task.WhenAll(Enumerable.Range(0, files).Select(async _ => { await client.GetByteArrayAsync($"https://api.lab:5001/bytes/{size}"); each.Add(w.Ms()); }));
                times.Add(w.Ms()); slowest.Add(each.Order().ElementAt(files / 2)); opened ??= int.Parse(await new HttpClient(Journey.Handler()).GetStringAsync("http://api.lab:5000/connections")) - before - 1;
            }
            Tell.Line($"HTTP/{v}: {files} files of {size:N0} bytes in {Median(times),5:0} ms, half of them after {Median(slowest),5:0} ms; {opened} connections   ({string.Join(", ", times.Select(t => $"{t:0}"))})");
        }
    }

    /// <summary>From nothing to the first answer.</summary>
    public static async Task FirstAsync(string[] args)
    {
        foreach (var v in All)
        {
            using (var warm = Client(v)) { await warm.GetStringAsync("https://api.lab:5001/"); }
            var times = new List<double>(); for (var i = 0; i < 5; i++) { using var c = Client(v); var w = Stopwatch.StartNew(); await c.GetStringAsync("https://api.lab:5001/"); times.Add(w.Ms()); }
            Tell.Line($"HTTP/{v}: first answer after {Median(times):0} ms (name included)");
        }
    }

    /// <summary>One slow answer and quick ones, on a single connection.</summary>
    public static async Task LineAsync(string[] args)
    {
        foreach (var v in All)
        {
            using var c = Client(v, connections: 1); await c.GetStringAsync("https://api.lab:5001/"); var w = Stopwatch.StartNew(); var done = new ConcurrentDictionary<string, double>();
            var slow = Get("the report", "wait/800"); await Task.Delay(20); await Task.WhenAll(slow, Get("logo", "wait/1"), Get("menu", "wait/1"), Get("price", "wait/1"));
            Tell.Line($"HTTP/{v}, one connection: " + string.Join(", ", done.OrderBy(d => d.Value).Select(d => $"{d.Key} {d.Value:0} ms")));
            async Task Get(string name, string path) { await c.GetStringAsync("https://api.lab:5001/" + path); done[name] = w.Ms(); }
        }
    }

    /// <summary>What .NET really uses, depending on version and policy.</summary>
    public static async Task ChoiceAsync(string[] args)
    {
        Tell.Line($"QUIC on this computer: {QuicConnection.IsSupported}");
        foreach (var (what, url, version, policy) in new (string, string, string?, HttpVersionPolicy?)[] {
            ("nothing set, https", "https://api.lab:5001/", null, null), ("2.0, https", "https://api.lab:5001/", "2.0", null), ("1.1 or higher, https", "https://api.lab:5001/", "1.1", HttpVersionPolicy.RequestVersionOrHigher), ("3.0 or lower, https", "https://api.lab:5001/", "3.0", HttpVersionPolicy.RequestVersionOrLower), ("1.1 or higher, https, again", "https://api.lab:5001/", "1.1", HttpVersionPolicy.RequestVersionOrHigher),
            ("2.0, http", "http://api.lab:5000/", "2.0", null), ("2.0 exactly, http", "http://api.lab:5000/", "2.0", HttpVersionPolicy.RequestVersionExact), ("2.0 exactly, http, port for HTTP/2 only", "http://api.lab:5002/", "2.0", HttpVersionPolicy.RequestVersionExact), ("nothing set, http, port for HTTP/2 only", "http://api.lab:5002/", null, null), ("3.0 exactly, port without HTTP/3", "https://api.lab:5003/", "3.0", HttpVersionPolicy.RequestVersionExact) })
        {
            using var c = new HttpClient(Journey.Handler()) { Timeout = TimeSpan.FromSeconds(15) }; if (version is not null) { c.DefaultRequestVersion = new Version(version); } if (policy is { } p) { c.DefaultVersionPolicy = p; }
            string got; var w = Stopwatch.StartNew();
            try { for (var i = 0; i < 2; i++) { using var r = await c.GetAsync(url); if (i == 1) { Tell.Line($"{what,-42} HTTP/{r.Version} {(int)r.StatusCode}{(r.IsSuccessStatusCode ? "" : $" \"{await r.Content.ReadAsStringAsync()}\"")}{(r.Headers.TryGetValues("alt-svc", out var a) ? "   alt-svc: " + string.Join(",", a) : "")}"); } await Task.Delay(300); } continue; }
            catch (Exception e) { got = $"{e.GetType().Name}: {e.Message}{(e.InnerException is { } x ? $" <- {x.GetType().Name}: {x.Message}" : "")}"; }
            Tell.Line($"{what,-42} {got}   after {w.Ms():0} ms");
        }
    }

    /// <summary>One large answer beside small ones on a line that loses packets.</summary>
    public static async Task LossAsync(string[] args)
    {
        var seconds = args.Length > 0 ? int.Parse(args[0]) : 12;
        foreach (var v in All[1..])
        {
            using var c = Client(v); await c.GetStringAsync("https://api.lab:5001/"); var times = new ConcurrentBag<double>(); var stop = Stopwatch.StartNew(); var n = 0;
            await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ => { while (stop.Elapsed.TotalSeconds < seconds) { var w = Stopwatch.StartNew(); await c.GetByteArrayAsync("https://api.lab:5001/bytes/8000"); times.Add(w.Ms()); Interlocked.Increment(ref n); } }));
            var o = times.Order().ToArray(); Tell.Line($"HTTP/{v}: {n} answers; half within {o[n / 2]:0} ms, 90 % within {o[n * 9 / 10]:0}, 99 % within {o[n * 99 / 100]:0}, slowest {o[^1]:0}; more than 1.5 trips: {o.Count(t => t > 1.5 * o[0]) * 100.0 / n:0} %");
        }
    }

    /// <summary>More questions at once than one HTTP/2 connection may carry. Kestrel allows 100.</summary>
    public static async Task StreamsAsync(string[] args)
    {
        foreach (var many in new[] { false, true })
        {
            using var c = new HttpClient(Journey.Handler(h => h.EnableMultipleHttp2Connections = many)) { DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact };
            await c.GetStringAsync("https://api.lab:5001/"); var w = Stopwatch.StartNew(); var times = new ConcurrentBag<double>(); var before = await Connections();
            await Task.WhenAll(Enumerable.Range(0, 250).Select(async _ => { await c.GetStringAsync("https://api.lab:5001/wait/300"); times.Add(w.Ms()); }));
            var o = times.Order().ToArray(); Tell.Line($"250 calls at once, several connections allowed: {many}; the first after {o[0]:0} ms, the 100th {o[99]:0}, the 101st {o[100]:0}, the 201st {o[200]:0}, the last {o[^1]:0}; {await Connections() - before - 1} new connections");
        }
        static async Task<int> Connections() { using var c = new HttpClient(Journey.Handler()); return int.Parse(await c.GetStringAsync("http://api.lab:5000/connections")); }
    }

    static double Median(List<double> t) => t.Order().ElementAt(t.Count / 2);
}
