using System.Diagnostics;
using System.Net;

namespace NetworkLab;

/// <summary>Behind the lesson "DNS: names, addresses and old answers".</summary>
static class Names
{
    static readonly HttpClient Control = new(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new("http://10.77.0.2:5000") };
    static async Task<string[]> AskedAsync() => await Control.GetFromJsonAsync<string[]>("/asked") ?? [];
    static Task PointAsync(string name, string address, int seconds) => Control.PostAsync($"/dns/{name}?address={address}&seconds={seconds}", null);

    /// <summary>The shop moves from .2 to .3 after five seconds. Who notices, and when? The old server keeps running for 40 seconds.</summary>
    public static async Task MoveAsync(string[] args)
    {
        await PointAsync("shop.lab", "10.77.0.2", 5); await AskedAsync();
        var services = new ServiceCollection(); services.AddLogging(b => b.ClearProviders());
        services.AddHttpClient("factory").ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false }).SetHandlerLifetime(TimeSpan.FromSeconds(10));
        var factory = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
        using var forever = new HttpClient(new SocketsHttpHandler { UseProxy = false }); using var ten = new HttpClient(new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.FromSeconds(10) });
        var clients = new (string Name, Func<HttpClient> Get)[] { ("one static client", () => forever), ("connections live 10 s", () => ten), ("factory, handlers live 10 s", () => factory.CreateClient("factory")), ("a new client each time", () => new HttpClient(new SocketsHttpHandler { UseProxy = false })) };
        var w = Stopwatch.StartNew(); var last = new Dictionary<string, string>(); var moved = false; await Control.PostAsync("/old?on=true", null);
        while (w.Elapsed < TimeSpan.FromSeconds(50))
        {
            if (!moved && w.Elapsed > TimeSpan.FromSeconds(5)) { moved = true; await PointAsync("shop.lab", "10.77.0.3", 5); Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  the name now points to the new server"); }
            if (moved && w.Elapsed > TimeSpan.FromSeconds(40) && last.Remove("on")) { await Control.PostAsync("/old?on=false", null); Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  the old server is switched off"); }
            if (!moved) { last["on"] = ""; }
            foreach (var (name, get) in clients)
            {
                string who; try { using var timeout = new CancellationTokenSource(3000); who = await get().GetStringAsync("http://shop.lab:5000/who", timeout.Token); } catch (Exception e) { who = e.GetType().Name + ": " + (e.InnerException?.Message ?? e.Message); }
                if (!last.TryGetValue(name, out var before) || before != who) { last[name] = who; Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  {name}: {who}"); }
            }
            await Task.Delay(500);
        }
    }

    /// <summary>How many questions one name costs. Kubernetes sets three search domains and ndots:5: LAB_RESOLV='nameserver 10.77.0.2\nsearch shop.svc.cluster.local svc.cluster.local cluster.local\noptions ndots:5'.</summary>
    public static async Task LookupsAsync(string[] args)
    {
        Tell.Line(string.Join(" | ", File.ReadAllLines("/etc/resolv.conf").Where(l => l.Length > 0)));
        await Dns.GetHostAddressesAsync("api.lab.");
        foreach (var name in new[] { "api.lab", "api.lab." })
        {
            await AskedAsync(); var w = Stopwatch.StartNew(); await Dns.GetHostAddressesAsync(name); var ms = w.Ms(); var asked = await AskedAsync();
            Tell.Line($"{name,-9} {ms,6:0} ms, {asked.Length} questions: {string.Join(", ", asked)}");
        }
        await AskedAsync(); for (var i = 0; i < 3; i++) { await Dns.GetHostAddressesAsync("api.lab."); } Tell.Line($"three times the same name: {(await AskedAsync()).Length} questions");
        try { await new HttpClient(new SocketsHttpHandler { UseProxy = false }).GetStringAsync("http://nope.lab/"); } catch (HttpRequestException e) { Tell.Line($"a name that doesn't exist: {e.HttpRequestError}, \"{e.Message}\""); }
    }

    /// <summary>Five ways to fail, and what .NET says about each. The name server can be a dead one: LAB_RESOLV='nameserver 10.77.0.9'.</summary>
    public static async Task ErrorsAsync(string[] args)
    {
        foreach (var url in args.Length > 0 ? args : ["http://nope.lab:5000/", "http://api.lab:5999/", "http://10.77.0.99:5000/", "https://api.lab:5000/", "http://api.lab:5001/"])
        {
            var w = Stopwatch.StartNew();
            try { using var c = new HttpClient(Journey.Handler()) { Timeout = TimeSpan.FromSeconds(12) }; Tell.Line($"{url}: {await c.GetStringAsync(url)}"); }
            catch (Exception e) { Tell.Line($"{url,-26} after {w.Ms(),6:0} ms: {e.GetType().Name}{(e is HttpRequestException h ? $", {h.HttpRequestError}" : "")}: {e.Message}{(e.InnerException is { } inner ? $" <- {inner.GetType().Name}: {inner.Message}" : "")}"); }
        }
    }
}
