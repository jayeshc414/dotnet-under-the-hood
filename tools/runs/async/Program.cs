// Which thread runs each part of an async method, with a real socket read standing in for the network.
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
_ = Task.Run(async () =>
{
    using var s = await listener.AcceptTcpClientAsync();
    await Task.Delay(120); // the "server" takes 120 ms to answer
    await s.GetStream().WriteAsync(Encoding.UTF8.GetBytes("{\"id\":42}"));
});

var log = new List<object>();
var sw = System.Diagnostics.Stopwatch.StartNew();
void Log(string what) => log.Add(new { what, thread = Environment.CurrentManagedThreadId, pool = Thread.CurrentThread.IsThreadPoolThread, ms = sw.ElapsedMilliseconds });

Log("Main calls GetOrderAsync");
var task = GetOrderAsync(port);
Log($"GetOrderAsync returned; task completed: {task.IsCompleted}");
var work = 0;
while (!task.IsCompleted) { work++; Thread.Sleep(10); } // the caller's thread is free meanwhile
Log($"caller did {work} other jobs while waiting");
var order = await task;
Log("Main resumed after await");

// The fast path: awaiting a completed task never suspends.
var before = Environment.CurrentManagedThreadId;
var done = await FastAsync();
log.Add(new { what = $"fast path: completed task, same thread {before == Environment.CurrentManagedThreadId}" });

Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(), log, order }));

async Task<string> GetOrderAsync(int p)
{
    Log("GetOrderAsync starts");
    using var client = new TcpClient();
    await client.ConnectAsync(IPAddress.Loopback, p);
    Log("connected (same thread or not)");
    var buf = new byte[64];
    var read = client.GetStream().ReadAsync(buf);
    Log($"read started; already completed: {read.IsCompleted}");
    var n = await read;
    Log("resumed after the read");
    return Encoding.UTF8.GetString(buf, 0, n);
}
async Task<int> FastAsync() { await Task.CompletedTask; return 1; }
