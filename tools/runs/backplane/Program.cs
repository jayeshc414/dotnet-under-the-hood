// Three SignalR servers share a Redis backplane. Agents connect to different servers and join a ticket group.
// Each second a server publishes a ticket update to the group. Redis is stopped for a window, then started again.
using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

var redisPort = 6390;
var redis = StartRedis(redisPort);
await Task.Delay(500);

var apps = new List<WebApplication>();
for (var i = 0; i < 3; i++)
{
    var b = WebApplication.CreateSlimBuilder();
    b.Logging.ClearProviders();
    b.WebHost.UseUrls($"http://127.0.0.1:{5300 + i}");
    b.Services.AddSignalR().AddStackExchangeRedis($"127.0.0.1:{redisPort},abortConnect=false,connectTimeout=500,syncTimeout=500",
        o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("desk"));
    var app = b.Build();
    app.MapHub<DeskHub>("/hub");
    await app.StartAsync();
    apps.Add(app);
}

// 6 agents: two on each server.
var received = new int[6];
var lastSeen = new int[6];
var clients = new List<HubConnection>();
for (var a = 0; a < 6; a++)
{
    var id = a;
    var c = new HubConnectionBuilder().WithUrl($"http://127.0.0.1:{5300 + a % 3}/hub").Build();
    c.On<int>("ticketUpdated", v => { Interlocked.Increment(ref received[id]); lastSeen[id] = Math.Max(lastSeen[id], v); });
    await c.StartAsync();
    await c.InvokeAsync("Join", "ticket-42");
    clients.Add(c);
}
await Task.Delay(500);

var log = new List<string>();
var sw = Stopwatch.StartNew();
int version = 0, publishErrors = 0;
const int Seconds = 30, DownAt = 10, UpAt = 20;
var perSecond = new List<(int sec, int sent, int got, bool down)>();
for (var s = 0; s < Seconds; s++)
{
    if (s == DownAt) { Exec("redis-cli", $"-p {redisPort} shutdown nosave"); log.Add($"{s}s redis stopped"); }
    if (s == UpAt) { redis = StartRedis(redisPort); log.Add($"{s}s redis started"); }
    var before = received.Sum();
    version++;
    var server = apps[s % 3];   // updates come from whichever instance handled the agent's reply
    var hub = server.Services.GetRequiredService<IHubContext<DeskHub>>();
    try { await hub.Clients.Group("ticket-42").SendAsync("ticketUpdated", version); }
    catch (Exception e) { publishErrors++; if (publishErrors <= 2) log.Add($"{s}s publish failed: {e.GetType().Name}"); }
    await Task.Delay(1000);
    perSecond.Add((s, 6, received.Sum() - before, s >= DownAt && s < UpAt));
}

Console.WriteLine(string.Join("\n", log));
Console.WriteLine("sec sent got down");
foreach (var p in perSecond) Console.WriteLine($"{p.sec} {p.sent} {p.got} {p.down}");
Console.WriteLine($"versions published: {version}, publish errors: {publishErrors}");
for (var a = 0; a < 6; a++) Console.WriteLine($"agent {a} on server {a % 3}: received {received[a]} of {version}, last version {lastSeen[a]}");
Console.WriteLine($"connection states: {string.Join(",", clients.Select(c => c.State))}");
foreach (var c in clients) await c.DisposeAsync();
foreach (var app in apps) await app.StopAsync();
Exec("redis-cli", $"-p {redisPort} shutdown nosave");

static Process StartRedis(int port) => Process.Start(new ProcessStartInfo("redis-server", $"--port {port} --save \"\" --appendonly no") { RedirectStandardOutput = true })!;
static void Exec(string f, string a) { using var p = Process.Start(new ProcessStartInfo(f, a) { RedirectStandardOutput = true, RedirectStandardError = true })!; p.WaitForExit(); }

public class DeskHub : Hub
{
    public Task Join(string group) => Groups.AddToGroupAsync(Context.ConnectionId, group);
}
