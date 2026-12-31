using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

/// <summary>Ten calls that fail, each in another way. After how long, and what does .NET say? Runs in a network of its own (lab.sh out), because of the firewall rules.</summary>
static class Out
{
    public static async Task Run()
    {
        ThreadPool.SetMinThreads(64, 64);   // looking up a name blocks a thread, and the name server lives in this process too
        var world = StandIns.Authority("A root that everybody knows"); var house = StandIns.Authority("Wholesaler Inspection CA");
        StandIns.Names("127.0.0.53", new() { ["refused.example"] = "127.0.0.10", ["dropped.example"] = "127.0.0.11", ["rejected.example"] = "127.0.0.12", ["silent.example"] = "127.0.0.13", ["inspected.example"] = "127.0.0.14", ["tomorrow.example"] = "127.0.0.15", ["page.example"] = "127.0.0.16", ["fine.example"] = "127.0.0.17", ["other.example"] = "127.0.0.17" });
        StandIns.Silent("127.0.0.13", 443); StandIns.Tls("127.0.0.14", 443, StandIns.For("inspected.example", house), "{}"); StandIns.Tls("127.0.0.15", 443, StandIns.For("tomorrow.example", world, DateTimeOffset.Now.AddHours(20)), "{}"); StandIns.Tls("127.0.0.17", 443, StandIns.For("fine.example", world), "{}");
        StandIns.Web("127.0.0.16", 80, "200 OK", "text/html", "<html><body><h1>Please sign in to use the internet</h1></body></html>");
        StandIns.Web("127.0.0.20", 3128, "403 Forbidden", "text/html", "<h1>Blocked by policy</h1>"); StandIns.Web("127.0.0.21", 3128, "407 Proxy Authentication Required", "text/html", "<h1>Who are you?</h1>", "Proxy-Authenticate: Negotiate\r\nProxy-Authenticate: Basic realm=\"proxy\"\r\n");
        (string What, string Url, string? Proxy, TimeSpan? Connect)[] calls =
        [
            ("everything's fine", "https://fine.example/", null, null),
            ("the name is unknown", "https://api.supplier.example/", null, null),
            ("nobody listens on that port", "https://refused.example/", null, null),
            ("the firewall says no", "https://rejected.example/", null, null),
            ("the firewall says nothing", "https://dropped.example/", null, null),
            ("the same, ConnectTimeout = 5 s", "https://dropped.example/", null, TimeSpan.FromSeconds(5)),
            ("connected, and then silence", "https://silent.example/", null, null),
            ("the proxy blocks it", "https://api.supplier.example/", "http://127.0.0.20:3128", null),
            ("the proxy wants a name and password", "https://api.supplier.example/", "http://127.0.0.21:3128", null),
            ("the proxy opens it (own root)", "https://inspected.example/", null, null),
            ("the clock is wrong", "https://tomorrow.example/", null, null),
            ("the certificate has another name", "https://other.example/", null, null),
            ("somebody else's page, with a 200", "http://page.example/", null, null),
        ];
        var results = await Task.WhenAll(calls.Select(async c =>
        {
            using var handler = new SocketsHttpHandler { UseProxy = c.Proxy is not null, Proxy = c.Proxy is null ? null : new WebProxy(c.Proxy) }; if (c.Connect is { } t) { handler.ConnectTimeout = t; }
            handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { world }, RevocationMode = X509RevocationMode.NoCheck };
            using var http = new HttpClient(handler); var w = Stopwatch.StartNew();
            try { using var r = await http.GetAsync(c.Url); r.EnsureSuccessStatusCode(); await r.Content.ReadFromJsonAsync<JsonElement>(); return (c.What, w.Elapsed, "fine"); }
            catch (Exception e) { var at = w.Elapsed; var all = new List<string>(); for (Exception? x = e; x is not null; x = x.InnerException) { if (!all.Any(a => a.Contains(x.Message))) { all.Add($"{x.GetType().Name}{(x is HttpRequestException h ? $" ({h.HttpRequestError})" : "")}: {x.Message}"); } } return (c.What, at, string.Join("\n      ", all)); }
        }));
        foreach (var (what, took, said) in results) { Console.WriteLine($"{what,-36} {(took.TotalSeconds < 1 ? $"{took.TotalMilliseconds:0} ms" : $"{took.TotalSeconds:0.0} s"),8}\n      {said}"); }
    }
}
