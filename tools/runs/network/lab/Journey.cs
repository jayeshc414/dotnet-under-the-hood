using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace NetworkLab;

/// <summary>Behind the lesson "A request, from the name to the answer".</summary>
static class Journey
{
    /// <summary>A handler that trusts the lab's own root certificate and nothing else.</summary>
    public static SocketsHttpHandler Handler(Action<SocketsHttpHandler>? more = null)
    {
        var trust = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck }; trust.CustomTrustStore.Add(Certificates.Root());
        var h = new SocketsHttpHandler { UseProxy = false }; h.SslOptions.CertificateChainPolicy = trust; more?.Invoke(h); return h;
    }

    /// <summary>What .NET itself reports about the first request and the second one.</summary>
    public static async Task StepsAsync(string[] args)
    {
        var spans = new List<Activity>(); var root = new ActivitySource("lab");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "lab" || s.Name.Contains("System.Net"), Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (spans) { spans.Add(a); } },
        };
        ActivitySource.AddActivityListener(listener);
        using (var warm = new HttpClient(Handler())) { await warm.GetStringAsync("https://10.77.0.2:5001/").ContinueWith(_ => { }); await warm.GetStringAsync("https://api.lab:5001/"); }
        using var client = new HttpClient(Handler());
        foreach (var n in new[] { "first", "second" })
        {
            lock (spans) { spans.Clear(); }
            var start = DateTime.UtcNow; var w = Stopwatch.StartNew();
            using (root.StartActivity(n)) { using var r = await client.GetAsync("https://api.lab:5001/bytes/2000"); }
            var total = w.Ms(); await Task.Delay(50); Tell.Line($"{n} request: {total:0} ms");
            lock (spans) { foreach (var a in spans.OrderBy(a => a.StartTimeUtc)) { Tell.Line($"   {(a.StartTimeUtc - start).TotalMilliseconds,6:0.0} {a.Duration.TotalMilliseconds,7:0.0} ms  {a.Source.Name}: {a.DisplayName}  {string.Join(", ", a.TagObjects.Where(t => t.Key is "dns.question.name" or "network.peer.address" or "tls.protocol.version" or "http.response.status_code" or "network.protocol.version").Select(t => $"{t.Key}={t.Value}"))}"); } }
        }
    }

    /// <summary>A page that needs ten answers: one after the other, all at once, or in one call.</summary>
    public static async Task CallsAsync(string[] args)
    {
        using var client = new HttpClient(Handler()) { BaseAddress = new("https://api.lab:5001") }; await client.GetStringAsync("/"); await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetStringAsync("/")));
        var w = Stopwatch.StartNew(); for (var i = 0; i < 10; i++) { await client.GetStringAsync("/wait/2"); } var after = w.Ms();
        w.Restart(); await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetStringAsync("/wait/2"))); var together = w.Ms();
        w.Restart(); await client.GetStringAsync("/wait/20"); Tell.Line($"ten calls one after the other {after,6:0} ms; at the same time {together,5:0} ms; one call for all {w.Ms(),5:0} ms");
    }

    /// <summary>The same connection, larger and larger answers.</summary>
    public static async Task SizesAsync(string[] args)
    {
        foreach (var size in new[] { 1_000, 10_000, 100_000, 1_000_000 })
        {
            List<double> times = [], again = [];
            for (var i = 0; i < 3; i++)
            {
                using var client = new HttpClient(Handler()) { BaseAddress = new("https://api.lab:5001") }; await client.GetStringAsync("/"); await Task.Delay(100);
                var w = Stopwatch.StartNew(); await client.GetByteArrayAsync($"/bytes/{size}"); times.Add(w.Ms());
                for (var n = 0; n < 3; n++) { w.Restart(); await client.GetByteArrayAsync($"/bytes/{size}"); } again.Add(w.Ms());
            }
            Tell.Line($"{size / 1000,5} KB: {times.Order().ElementAt(1),6:0} ms on a new connection, {again.Order().ElementAt(1),6:0} ms on one that has been busy");
        }
    }

    /// <summary>Twenty requests, with one client or with a new one for each.</summary>
    public static async Task ReuseAsync(string[] args)
    {
        using (var warm = new HttpClient(Handler())) { await warm.GetStringAsync("https://api.lab:5001/"); }
        foreach (var url in new[] { "http://api.lab:5000/", "https://api.lab:5001/" })
        {
            var w = Stopwatch.StartNew(); for (var i = 0; i < 20; i++) { using var c = new HttpClient(Handler()); await c.GetStringAsync(url); } var fresh = w.Ms();
            using var one = new HttpClient(Handler()); w.Restart(); for (var i = 0; i < 20; i++) { await one.GetStringAsync(url); }
            Tell.Line($"{url,-24} 20 requests: a new client each time {fresh,6:0} ms, one client {w.Ms(),6:0} ms");
        }
    }
}
