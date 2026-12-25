using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace NetworkLab;

/// <summary>Behind the lesson "Connections that stay open". The server runs together with the apps of Behind.cs, on port 6030.</summary>
static class Open
{
    sealed class Board : Hub;
    const string Cut = "/tmp/uth-cut"; static int _open; static readonly ConcurrentQueue<(DateTime At, string What)> Ended = new(); static readonly SemaphoreSlim Database = new(10);

    public static WebApplication App(int port, int shutdown = 30, bool goodbye = false)
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" }); b.Logging.SetMinimumLevel(LogLevel.Critical); b.WebHost.ConfigureKestrel(k => k.ListenAnyIP(port)); b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(shutdown));
        var app = b.Build(); app.UseWebSockets(); var stopping = app.Lifetime.ApplicationStopping;
        // ?name=…&ping=seconds&limit=seconds: without ping it's what ASP.NET Core does if you say nothing, a ping every two minutes.
        app.Map("/ws", async (HttpContext c, string? name, double? ping, double? limit) =>
        {
            if (!c.WebSockets.IsWebSocketRequest) { c.Response.StatusCode = 400; await c.Response.WriteAsync($"no upgrade; Connection: {c.Request.Headers.Connection}, Upgrade: {c.Request.Headers.Upgrade}"); return; }
            var how = new WebSocketAcceptContext(); if (ping is { } p) { how.KeepAliveInterval = TimeSpan.FromSeconds(p); } if (limit is { } l) { how.KeepAliveTimeout = TimeSpan.FromSeconds(l); }
            using var ws = await c.WebSockets.AcceptWebSocketAsync(how); Interlocked.Increment(ref _open); var buffer = new byte[1024]; var end = "";
            using var bye = goodbye ? stopping.Register(() => _ = ws.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "this server is moving", default)) : default;
            try { while (true) { var r = await ws.ReceiveAsync(buffer, default); if (r.MessageType == WebSocketMessageType.Close) { end = "said goodbye"; if (ws.State == WebSocketState.CloseReceived) { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, default); } break; } await ws.SendAsync(buffer.AsMemory(0, r.Count), WebSocketMessageType.Text, true, default); } }
            catch (Exception e) { end = $"{e.GetType().Name}: {e.Message}{(e.InnerException is { } i ? " <- " + i.Message : "")}"; }
            Interlocked.Decrement(ref _open); Ended.Enqueue((DateTime.UtcNow, $"{name}: {end}"));
        });
        app.MapGet("/events/{n:int}", (int n, bool? tell, HttpContext c, CancellationToken ct) => { if (tell == true) { c.Response.Headers["X-Accel-Buffering"] = "no"; } return TypedResults.ServerSentEvents(Tick(n, ct)); });
        app.MapGet("/open", () => _open); app.MapGet("/ended", () => { var all = string.Join("\n", Ended.Select(e => $"{e.At:O}|{e.What}")); Ended.Clear(); return all; });
        // Whoever comes back has to be looked up first: 20 ms with one of ten database connections. So does everybody else.
        app.MapGet("/back", async () => { await Database.WaitAsync(); try { await Task.Delay(20); } finally { Database.Release(); } return "in"; });
        return app;
    }
    static async IAsyncEnumerable<SseItem<string>> Tick(int n, [EnumeratorCancellation] CancellationToken ct) { for (var i = 1; i <= n; i++) { yield return new($"event {i}"); await Task.Delay(1000, ct); } }

    // ---- the caller's side
    const string Direct = "ws://10.77.0.2:6030", Front = "wss://api.lab:8443"; static readonly HttpMessageInvoker Trust = new(Journey.Handler());
    /// <summary>A client that says nothing by itself, like a browser.</summary>
    static async Task<ClientWebSocket> ConnectAsync(string url) { var ws = new ClientWebSocket(); ws.Options.KeepAliveInterval = TimeSpan.Zero; await ws.ConnectAsync(new(url), Trust, default); return ws; }
    static async Task<string> HowItEndsAsync(ClientWebSocket ws) { var b = new byte[1024]; try { var r = await ws.ReceiveAsync(b, default); return r.MessageType == WebSocketMessageType.Close ? $"close {(int)r.CloseStatus!} \"{r.CloseStatusDescription}\"" : Encoding.UTF8.GetString(b, 0, r.Count); } catch (WebSocketException e) { return $"{e.WebSocketErrorCode}: {e.Message}"; } catch (OperationCanceledException e) { return $"{e.GetType().Name}: {e.Message}{(e.InnerException is { } i ? $" <- {i.GetType().Name}: {i.Message}" : "")}"; } }
    static async Task<string> AskAsync(ClientWebSocket ws, string text) { await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, default); return await HowItEndsAsync(ws); }

    /// <summary>Through nginx, with and without the two headers.</summary>
    public static async Task UpgradeAsync(string[] args)
    {
        using var c = new HttpClient(Journey.Handler());
        foreach (var path in new[] { "asleep", "live" })
        {
            var w = Stopwatch.StartNew(); try { using var ws = await ConnectAsync($"{Front}/{path}/ws"); Tell.Line($"/{path}/: open after {w.Ms():0} ms, answer: {await AskAsync(ws, "hello")}"); } catch (WebSocketException e) { Tell.Line($"/{path}/: {e.Message}"); }
            var ask = new HttpRequestMessage(HttpMethod.Get, $"https://api.lab:8443/{path}/ws") { Headers = { { "Connection", "Upgrade" }, { "Upgrade", "websocket" } } }; if (path == "asleep") { using var r = await c.SendAsync(ask); Tell.Line($"   the app answers {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}"); }
        }
    }

    /// <summary>Nothing happens for a while. Who hangs up?</summary>
    public static async Task QuietAsync(string[] args)
    {
        var seconds = args is [var s, ..] ? int.Parse(s) : 95; var all = new[] { ("as it is (a ping every 2 minutes)", "/live/ws"), ("a ping every 30 seconds", "/live/ws?ping=30") };
        await Task.WhenAll(all.Select(async a => { using var ws = await ConnectAsync(Front + a.Item2); var w = Stopwatch.StartNew(); var end = HowItEndsAsync(ws); var done = await Task.WhenAny(end, Task.Delay(TimeSpan.FromSeconds(seconds))) == end; Tell.Line($"{a.Item1,-36} {(done ? $"gone after {w.Elapsed.TotalSeconds:0.0} s: {await end}" : $"still open after {w.Elapsed.TotalSeconds:0} s")}"); }));
    }

    /// <summary>One event a second, through nginx.</summary>
    public static async Task EventsAsync(string[] args)
    {
        using var c = new HttpClient(Journey.Handler());
        await Task.WhenAll(new[] { ("nginx as it is", "/live/events/8"), ("X-Accel-Buffering: no", "/live/events/8?tell=true") }.Select(async a =>
        {
            var w = Stopwatch.StartNew(); using var r = await c.GetAsync("https://api.lab:8443" + a.Item2, HttpCompletionOption.ResponseHeadersRead); var head = w.Elapsed.TotalSeconds; var at = new List<string>(); await foreach (var e in SseParser.Create(await r.Content.ReadAsStreamAsync()).EnumerateAsync()) { at.Add($"{w.Elapsed.TotalSeconds:0.0}"); }
            Tell.Line($"{a.Item1,-24} headers after {head:0.0} s, eight events at {string.Join(", ", at)} s");
        }));
    }

    /// <summary>The cable is cut for a while. Who notices, and when? line.py lets nothing through as long as the file is there.</summary>
    public static async Task CutAsync(string[] args)
    {
        var seconds = args is [var s, ..] ? int.Parse(s) : 40; using var http = new HttpClient(Journey.Handler()); await http.GetStringAsync("http://10.77.0.2:6030/ended"); File.Delete(Cut);
        var names = new[] { ("waits", "&ping=0"), ("pings", "&ping=10"), ("pings with a limit", "&ping=10&limit=5") }; var all = new List<ClientWebSocket>(); foreach (var (name, more) in names) { all.Add(await ConnectAsync($"{Direct}/ws?name={Uri.EscapeDataString(name)}{more}")); }
        var careful = new ClientWebSocket(); careful.Options.KeepAliveInterval = TimeSpan.FromSeconds(10); careful.Options.KeepAliveTimeout = TimeSpan.FromSeconds(5); await careful.ConnectAsync(new($"{Direct}/ws?name=the%20careful%20client&ping=0"), Trust, default);
        await Task.Delay(2000); var cut = DateTime.UtcNow; await File.WriteAllTextAsync(Cut, ""); var w = Stopwatch.StartNew(); var noticed = HowItEndsAsync(careful).ContinueWith(t => (w.Elapsed.TotalSeconds, t.Result)); await Task.Delay(TimeSpan.FromSeconds(seconds)); File.Delete(Cut);
        Tell.Line($"the client with a ping every 10 s and a limit of 5 s: {(noticed.IsCompleted ? $"noticed after {noticed.Result.TotalSeconds:0.0} s: {noticed.Result.Result}" : "hasn't noticed")}"); await Task.Delay(500);
        var open = await http.GetStringAsync("http://10.77.0.2:6030/open"); Tell.Line($"after {seconds} s without a cable the server counts {open} open connections; it noticed: {string.Join("; ", (await http.GetStringAsync("http://10.77.0.2:6030/ended")).Split('\n').Where(l => l != "").Select(l => $"{(DateTime.Parse(l.Split('|')[0]).ToUniversalTime() - cut).TotalSeconds:0.0} s {l.Split('|')[1]}"))}");
        for (var i = 0; i < 2; i++) { var ask = AskAsync(all[i], "still there?"); Tell.Line($"the cable is back, connection \"{names[i].Item1}\": {(await Task.WhenAny(ask, Task.Delay(20000)) == ask ? $"answers \"{await ask}\"" : "no answer")} after {w.Elapsed.TotalSeconds - seconds:0.0} s"); }
    }

    /// <summary>3,000 people lose their connection at the same moment. How do they come back, and what do the others feel?</summary>
    public static async Task ReturnAsync(string[] args)
    {
        foreach (var (what, wait) in new (string, Func<Random, double>)[] { ("all at once", _ => 0), ("after 2 seconds, everybody", _ => 2), ("spread over 10 seconds", r => r.NextDouble() * 10) })
        {
            using var c = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) }; await c.GetStringAsync("http://10.77.0.2:6030/back"); var w = Stopwatch.StartNew(); var waits = new ConcurrentBag<double>(); var stop = new CancellationTokenSource();
            var others = Task.Run(async () => { var worst = 0.0; var slow = 0.0; while (!stop.IsCancellationRequested) { var t = Stopwatch.StartNew(); await c.GetStringAsync("http://10.77.0.2:6030/back"); worst = Math.Max(worst, t.Ms()); if (t.Ms() > 200) { slow = w.Elapsed.TotalSeconds; } await Task.Delay(50); } return (worst, slow); });
            var random = new Random(1); await Task.WhenAll(Enumerable.Range(0, 3000).Select(_ => wait(random)).ToArray().Select(async s => { await Task.Delay(TimeSpan.FromSeconds(s)); var t = Stopwatch.StartNew(); await c.GetStringAsync("http://10.77.0.2:6030/back"); waits.Add(t.Ms()); }));
            var last = w.Elapsed.TotalSeconds; stop.Cancel(); var (worst, slow) = await others; var o = waits.Order().ToArray(); Tell.Line($"{what,-28} the last one is in after {last:0.0} s; half waited {o[1500]:0} ms, the longest {o[^1]:0} ms; a normal page took up to {worst:0} ms{(slow > 0 ? $", slow until {slow:0.0} s" : "")}");
        }
    }

    /// <summary>The server is told to stop, as in every deployment, while somebody is connected.</summary>
    public static async Task DeployAsync(string[] args)
    {
        await Task.WhenAll(new[] { ("without a word", 7101, false), ("says goodbye", 7102, true) }.Select(async a =>
        {
            await using var app = App(a.Item2, 30, a.Item3); await app.StartAsync(); using var ws = await ConnectAsync($"ws://localhost:{a.Item2}/ws?name=x"); var end = HowItEndsAsync(ws); await Task.Delay(500);
            var w = Stopwatch.StartNew(); var heard = end.ContinueWith(t => (w.Elapsed.TotalSeconds, t.Result)); var stop = app.StopAsync(); await heard; if (ws.State == WebSocketState.CloseReceived) { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, default); }
            await stop; Tell.Line($"{a.Item1,-16} the client hears it after {heard.Result.TotalSeconds:0.0} s: {heard.Result.Result}; the server has stopped after {w.Elapsed.TotalSeconds:0.0} s");
        }));
        // SignalR says goodbye by itself: when, and what do its clients do then?
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" }); b.Logging.SetMinimumLevel(LogLevel.Critical); b.Services.AddSignalR(); b.WebHost.ConfigureKestrel(k => k.ListenAnyIP(7103)); await using var hub = b.Build(); hub.MapHub<Board>("/board"); await hub.StartAsync();
        var tries = new ConcurrentBag<double>(); var clients = new List<HubConnection>(); for (var i = 0; i < 200; i++) { var c = new HubConnectionBuilder().WithUrl("http://localhost:7103/board").WithAutomaticReconnect().Build(); clients.Add(c); await c.StartAsync(); }
        await Task.Delay(500); var watch = Stopwatch.StartNew(); foreach (var c in clients) { c.Reconnecting += _ => { tries.Add(watch.Elapsed.TotalSeconds); return Task.CompletedTask; }; }
        var gone = new ConcurrentBag<double>(); foreach (var c in clients) { c.Closed += _ => { gone.Add(watch.Elapsed.TotalSeconds); return Task.CompletedTask; }; }
        await hub.StopAsync(); var stopped = watch.Elapsed.TotalSeconds; await Task.Delay(TimeSpan.FromSeconds(48)); Tell.Line($"SignalR          200 clients hear it between {tries.Min():0.00} and {tries.Max():0.00} s; the server has stopped after {stopped:0.0} s; nobody comes back, {gone.Count} clients have given up for good, after {(gone.Count > 0 ? gone.Min() : 0):0.0} to {(gone.Count > 0 ? gone.Max() : 0):0.0} s");
    }
}
