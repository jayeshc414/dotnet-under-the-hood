using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using Yarp.ReverseProxy.Configuration;

namespace NetworkLab;

/// <summary>Behind the lesson "Proxies, load balancers and time limits": apps that stand behind nginx or YARP. See ../proxy.</summary>
static class Behind
{
    static int _orders; static readonly ConcurrentQueue<string> Log = new();

    public static async Task RunAsync(string[] args)
    {
        var apps = new List<WebApplication>
        {
            App(6001), App(6002, forwarded: _ => { }), App(6003, forwarded: o => { o.KnownIPNetworks.Clear(); o.KnownProxies.Clear(); o.ForwardLimit = null; }), App(6004, forwarded: o => o.KnownProxies.Add(IPAddress.Parse("10.77.0.2"))),
            App(6011, wait: 50), App(6012, wait: 50), App(6013, wait: 500), App(6020, keepAlive: 2), Balancer(7001, "RoundRobin"), Balancer(7002, "LeastRequests"), Balancer(7003, "PowerOfTwoChoices"), Open.App(6030, 1),
        };
        await Task.WhenAll(apps.Select(a => a.StartAsync())); _ = CompanyProxyAsync(3128, open: false); _ = CompanyProxyAsync(3129, open: true); _ = NameServer.RunAsync(IPAddress.Any);
        Console.WriteLine("ready"); await apps[0].WaitForShutdownAsync();
    }

    static WebApplicationBuilder Builder(int port, int keepAlive = 0)
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" }); b.Logging.SetMinimumLevel(LogLevel.Critical); b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(1));
        b.WebHost.ConfigureKestrel(k => { k.ListenAnyIP(port); if (keepAlive > 0) { k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(keepAlive); } }); return b;
    }

    static WebApplication App(int port, Action<ForwardedHeadersOptions>? forwarded = null, int wait = 0, int keepAlive = 0)
    {
        var b = Builder(port, keepAlive); b.Services.AddHttpsRedirection(o => o.HttpsPort = 8443); if (forwarded is not null) { b.Services.Configure<ForwardedHeadersOptions>(o => { o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto; forwarded(o); }); }
        var app = b.Build(); if (forwarded is not null) { app.UseForwardedHeaders(); }
        app.UseWhen(c => c.Request.Path.StartsWithSegments("/secure"), a => a.UseHttpsRedirection());
        app.MapGet("/whoami", (HttpContext c) => $"{c.Connection.RemoteIpAddress!.MapToIPv4()} over {c.Request.Scheme}"); app.MapGet("/secure", () => "a secure page"); app.MapGet("/busy", () => Results.Text("not ready yet", statusCode: 503));
        app.MapGet("/", async () => { if (wait > 0) { await Task.Delay(wait); } return port.ToString(); }); app.MapPost("/", (HttpContext c) => c.Connection.Id); app.MapGet("/connection", (HttpContext c) => c.Connection.Id);
        app.MapPost("/orders/{ms:int}", async (int ms, bool token, HttpContext c) =>
        {
            var w = Stopwatch.StartNew(); try { await Task.Delay(ms, token ? c.RequestAborted : default); } catch (OperationCanceledException) { Log.Enqueue($"stopped after {w.Ms():0} ms, no order"); return Results.Empty; }
            Log.Enqueue($"finished after {w.Ms():0} ms, order {Interlocked.Increment(ref _orders)} is saved; the caller is {(c.RequestAborted.IsCancellationRequested ? "gone" : "still there")}"); return Results.Ok();
        });
        app.MapPost("/firewall", (bool closed) => { NameServer.Records["api.lab"] = (closed ? "10.77.0.9" : "10.77.0.2", 60); });      // closed: nobody answers directly, only the company's proxy still finds the way
        app.MapGet("/log", () => { var all = string.Join(" | ", Log); Log.Clear(); return all; }); return app;
    }

    static WebApplication Balancer(int port, string policy)
    {
        var b = Builder(port); b.Services.AddReverseProxy().LoadFromMemory([new RouteConfig { RouteId = "r", ClusterId = "c", Match = new() { Path = "{**all}" } }], [new ClusterConfig { ClusterId = "c", LoadBalancingPolicy = policy, Destinations = new[] { 6011, 6012, 6013 }.ToDictionary(p => p.ToString(), p => new DestinationConfig { Address = $"http://10.77.0.2:{p}/" }) }]);
        var app = b.Build(); app.MapReverseProxy(); return app;
    }

    /// <summary>The proxy of a company: everything that leaves the house goes through it. With `open` it also looks into HTTPS, with certificates of its own.</summary>
    static async Task CompanyProxyAsync(int port, bool open)
    {
        var listener = new TcpListener(IPAddress.Any, port); listener.Start();
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var _ = client; var from = client.GetStream(); var head = new StringBuilder(); var one = new byte[1]; while (!head.ToString().EndsWith("\r\n\r\n") && await from.ReadAsync(one) > 0) { head.Append((char)one[0]); }
                    var line = head.ToString().Split("\r\n")[0]; Log.Enqueue(line); var parts = line.Split(' ');
                    if (parts[0] != "CONNECT") { await from.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 41\r\nConnection: close\r\n\r\nThe company proxy doesn't know this host."u8.ToArray()); return; }
                    var (host, to) = (parts[1].Split(':')[0], int.Parse(parts[1].Split(':')[1])); await from.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray()); using var server = new TcpClient(); await server.ConnectAsync("10.77.0.2", to);
                    if (!open) { await Task.WhenAny(from.CopyToAsync(server.GetStream()), server.GetStream().CopyToAsync(from)); return; }
                    using var mine = new SslStream(from); await mine.AuthenticateAsServerAsync(Certificates.Company(host)); using var theirs = new SslStream(server.GetStream(), false, (_, _, _, _) => true); await theirs.AuthenticateAsClientAsync(host);
                    var buffer = new byte[8000]; var n = await mine.ReadAsync(buffer); Log.Enqueue("reads inside: " + Encoding.UTF8.GetString(buffer, 0, n).Trim().Replace("\r\n", ", ")); await theirs.WriteAsync(buffer.AsMemory(0, n)); await Task.WhenAny(mine.CopyToAsync(theirs), theirs.CopyToAsync(mine));
                }
                catch (Exception e) { Log.Enqueue($"the connection ends: {e.GetType().Name}"); }
            });
        }
    }

    // ---- the caller's side
    static HttpClient Client(Action<SocketsHttpHandler>? more = null) => new(Journey.Handler(more)) { Timeout = TimeSpan.FromSeconds(int.Parse(Environment.GetEnvironmentVariable("LAB_PATIENCE") ?? "30")) };
    static Task<string> LogAsync() => Client().GetStringAsync("http://10.77.0.2:6001/log");

    /// <summary>What an app behind a proxy believes about its caller.</summary>
    public static async Task CallerAsync(string[] args)
    {
        foreach (var (path, what) in new[] { ("plain", "nothing set"), ("headers", "UseForwardedHeaders, nothing else"), ("known", "… and the proxy in KnownProxies"), ("trusting", "… lists cleared, trusts everybody") })
        {
            using var c = Client(h => h.MaxAutomaticRedirections = 5); var honest = await c.GetStringAsync($"https://api.lab:8443/{path}/whoami");
            var lie = new HttpRequestMessage(HttpMethod.Get, $"https://api.lab:8443/{path}/whoami") { Headers = { { "X-Forwarded-For", "1.2.3.4" } } }; var lied = await (await c.SendAsync(lie)).Content.ReadAsStringAsync();
            var secure = await c.GetAsync($"https://api.lab:8443/{path}/secure"); Tell.Line($"{what,-36} sees {honest,-24} with a made-up header: {lied,-24} /secure: {(int)secure.StatusCode} {secure.Headers.Location}");
        }
    }

    /// <summary>502, 503, 504 and what the app is doing meanwhile.</summary>
    public static async Task GatewayAsync(string[] args)
    {
        await LogAsync(); using var c = Client();
        foreach (var (what, method, path) in new[] { ("no app there", "GET", "gone/"), ("the app says it isn't ready", "GET", "known/busy"), ("takes 5 s, nginx waits 2", "POST", "limit/orders/5000?token=false"), ("the same, with a token", "POST", "limit/orders/5000?token=true") })
        {
            var w = Stopwatch.StartNew(); using var r = await c.SendAsync(new HttpRequestMessage(new HttpMethod(method), "https://api.lab:8443/" + path)); var at = w.Elapsed.TotalSeconds; if (method == "POST") { await Task.Delay(3500); }
            Tell.Line($"{what,-28} {(int)r.StatusCode} {r.ReasonPhrase} after {at:0.0} s; the app: {await LogAsync()}");
        }
    }

    /// <summary>Three instances, one of them ten times slower.</summary>
    public static async Task BalanceAsync(string[] args)
    {
        foreach (var (port, policy) in new[] { (7001, "round robin"), (7002, "least requests"), (7003, "power of two") })
        {
            using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }); var url = $"http://10.77.0.2:{port}/"; await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => c.GetStringAsync(url))); var stop = Stopwatch.StartNew(); var all = new ConcurrentBag<(string At, double Ms)>();
            await Task.WhenAll(Enumerable.Range(0, 60).Select(async _ => { while (stop.Elapsed.TotalSeconds < 8) { var w = Stopwatch.StartNew(); var at = await c.GetStringAsync(url); all.Add((at, w.Ms())); } }));
            var o = all.Select(a => a.Ms).Order().ToArray(); Tell.Line($"{policy,-16} {o.Length / 8.0,5:0} answers a second, half within {o[o.Length / 2]:0} ms, 95 % within {o[o.Length * 95 / 100]:0} ms; shares: {string.Join(", ", all.GroupBy(a => a.At).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count() * 100.0 / o.Length:0} % ({g.Sum(a => a.Ms) / 8000:0} of 60 callers wait there)"))}");
        }
    }

    /// <summary>A server that hangs up after two idle seconds, and callers that come back just then. YARP uses the same handler.</summary>
    public static async Task IdleAsync(string[] args)
    {
        foreach (var (what, post, idle) in new[] { ("POST with a body", true, 60.0), ("GET", false, 60.0), ("POST, the caller hangs up first", true, 1.0) })
        {
            var results = new ConcurrentBag<(double Pause, string? Error, bool Same)>();
            await Task.WhenAll(Enumerable.Range(0, 600).Select(async i =>
            {
                var pause = 1.9 + i * 0.002; await Task.Delay(i); using var c = Client(h => h.PooledConnectionIdleTimeout = TimeSpan.FromSeconds(idle)); async Task<string> AskAsync() { using var r = post ? await c.PostAsync("http://10.77.0.2:6020/", new StringContent("order")) : await c.GetAsync("http://10.77.0.2:6020/connection"); return await r.Content.ReadAsStringAsync(); }
                var first = await AskAsync(); await Task.Delay(TimeSpan.FromSeconds(pause));
                try { results.Add((pause, null, await AskAsync() == first)); } catch (HttpRequestException e) { results.Add((pause, $"{e.HttpRequestError}: {e.InnerException?.Message ?? e.Message}", false)); }
            }));
            var bad = results.Where(r => r.Error is not null).ToArray(); Tell.Line($"{what,-32} 600 callers, pauses from 1.9 to 3.1 s: {results.Count(r => r.Same)} on the old connection, {results.Count(r => r.Error is null && !r.Same)} on a new one, {bad.Length} errors {string.Join(" | ", bad.GroupBy(b => b.Error).Select(g => $"{g.Count()}x {g.Key}"))}");
        }
    }

    /// <summary>A program in a company network. Each case is a process of its own, because .NET reads the variables once.</summary>
    public static async Task CompanyAsync(string[] args)
    {
        await LogAsync();
        foreach (var (what, url, proxy, no, trust) in new[] {
            ("a partner, no variables", "https://api.lab:8443/plain/", "", "", ""), ("a partner, HTTPS_PROXY", "https://api.lab:8443/plain/", "http://10.77.0.2:3128", "", ""), ("our own service", "http://10.77.0.3:6001/", "http://10.77.0.2:3128", "", ""),
            ("our own service, NO_PROXY=10.77.0.3", "http://10.77.0.3:6001/", "http://10.77.0.2:3128", "10.77.0.3", ""), ("our own service, NO_PROXY=10.77.0.0/16", "http://10.77.0.3:6001/", "http://10.77.0.2:3128", "10.77.0.0/16", ""), ("shop.lab, NO_PROXY=.lab", "http://shop.lab:6001/", "http://10.77.0.2:3128", ".lab", ""), ("shop.lab, NO_PROXY=*.lab", "http://shop.lab:6001/", "http://10.77.0.2:3128", "*.lab", ""), ("a proxy that opens HTTPS", "https://api.lab:8443/plain/", "http://10.77.0.2:3129", "", ""), ("the same, its certificate installed", "https://api.lab:8443/plain/", "http://10.77.0.2:3129", "", Path.Combine(Certificates.Folder, "company.crt")) })
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, ["ask", url]) { RedirectStandardOutput = true }; if (proxy != "") { start.Environment["HTTP_PROXY"] = start.Environment["HTTPS_PROXY"] = proxy; start.Environment["NO_PROXY"] = no; } if (trust != "") { start.Environment["SSL_CERT_FILE"] = trust; }
            using var p = Process.Start(start)!; var got = (await p.StandardOutput.ReadToEndAsync()).Trim(); await p.WaitForExitAsync(); Tell.Line($"{what,-40} {got}\n{"",41}the proxy saw: {await LogAsync() switch { "" => "nothing", var l => l }}");
        }
    }
    /// <summary>The first day at a customer's: nothing goes out directly. The same calls by .NET and by curl.</summary>
    public static async Task CustomerAsync(string[] args)
    {
        await Client().PostAsync("http://10.77.0.2:6001/firewall?closed=true", null); await LogAsync(); const string Partner = "https://api.lab:8443/plain/", Stock = "http://stock.corp:6001/", ByNumber = "http://10.77.0.3:6001/"; var root = Path.Combine(Certificates.Folder, "company.crt");
        foreach (var (what, proxy, no, trust, urls) in new[] { ("no variables", "", "", "", new[] { Partner, Stock }), ("HTTPS_PROXY and HTTP_PROXY", "3128", "", "", [Partner, Stock]), ("NO_PROXY=*.corp,10.77.0.0/16", "3128", "*.corp,10.77.0.0/16", "", [Stock, ByNumber]), ("NO_PROXY=.corp,10.77.0.3", "3128", ".corp,10.77.0.3", "", [Partner, Stock, ByNumber]), ("another customer, the proxy opens HTTPS", "3129", ".corp,10.77.0.3", "", [Partner]), ("… and its root is installed", "3129", ".corp,10.77.0.3", root, [Partner]) })
        {
            foreach (var url in urls)
            {
                async Task<string> RunAsync(string program, params string[] more) { var start = new ProcessStartInfo(program, more) { RedirectStandardOutput = true, RedirectStandardError = true }; if (proxy != "") { foreach (var v in new[] { "HTTP_PROXY", "HTTPS_PROXY", "http_proxy" }) { start.Environment[v] = "http://10.77.0.2:" + proxy; } start.Environment["NO_PROXY"] = no; } if (trust != "") { start.Environment["SSL_CERT_FILE"] = trust; } start.Environment["LAB_PATIENCE"] = "10"; using var p = Process.Start(start)!; var text = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); return (await text + " " + await error).Trim().Split('\n')[0]; }
                Tell.Line($"{what,-40} {url}\n   .NET: {await RunAsync(Environment.ProcessPath!, "ask", url)}\n   curl: {await RunAsync("curl", ["-sS", "-m", "10", "--cacert", trust != "" ? trust : Path.Combine(Certificates.Folder, "root.crt"), url])}\n   the proxy: {await LogAsync() switch { "" => "nothing", var l => l }}");
            }
        }
        await Client().PostAsync("http://10.77.0.2:6001/firewall?closed=false", null);
    }
    public static async Task AskAsync(string[] args) { try { using var c = Client(h => { h.UseProxy = true; if (Environment.GetEnvironmentVariable("SSL_CERT_FILE") is not null) { h.SslOptions.CertificateChainPolicy = null; } }); c.DefaultRequestHeaders.Authorization = new("Bearer", "ada"); using var r = await c.GetAsync(args[0]); Tell.Line($"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}"); } catch (Exception e) { Tell.Line($"{e.GetType().Name}: {e.Message}{(e.InnerException is { } i ? $" <- {i.Message}" : "")}"); } }
}
