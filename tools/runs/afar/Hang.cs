using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

/// <summary>A portal that stands still every few days, until somebody restarts it. lab.sh dump looks into it from outside, with what's there on a customer's server.</summary>
static class Hang
{
    static class Database { public static string Connection = ""; }   // it comes from a file, as it should, so it isn't in the program itself
    static readonly object Printer = new(); static int port; static volatile bool paper = true; static int pages, labels; static readonly List<Order> Memory = [];
    record Order(int Number, string Buyer, string Street, decimal Total);

    /// <summary>One label after the other. The printer says when it's done. If it says nothing, that takes forever.</summary>
    static void Print(int order)
    {
        lock (Printer)
        {
            using var c = new TcpClient("127.0.0.1", port); var s = c.GetStream(); s.Write(Encoding.ASCII.GetBytes($"label for {order}\n"));
            s.ReadByte(); Interlocked.Increment(ref labels);
        }
    }

    public static async Task Run()
    {
        Database.Connection = $"Server=sql07;Database=portal;User Id=portal;Password=\"{File.ReadAllText(Environment.GetEnvironmentVariable("SECRET")!)}\""; for (var i = 0; i < 1_200_000; i++) { Memory.Add(new(i, $"buyer{i % 900}@shop.example", $"Lindenstr. {i % 90}", i % 500)); }
        var printer = new TcpListener(IPAddress.Loopback, 0); printer.Start(); port = ((IPEndPoint)printer.LocalEndpoint).Port;
        new Thread(() => { var open = new List<TcpClient>(); while (true) { var c = printer.AcceptTcpClient(); open.Add(c); c.GetStream().ReadByte(); if (paper) { Thread.Sleep(5); c.GetStream().WriteByte(6); } } }) { IsBackground = true }.Start();
        new Thread(() => { var last = Stopwatch.GetTimestamp(); while (true) { Thread.Sleep(5); var now = Stopwatch.GetTimestamp(); var gap = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds; if (gap > 60) { Console.WriteLine($"stood still for {gap:N0} ms"); } last = now; } }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
        new Thread(() => { var n = 0; while (true) { Thread.Sleep(20); var order = n++; if (order % 5 == 0) { ThreadPool.QueueUserWorkItem(_ => Print(order)); } ThreadPool.QueueUserWorkItem(_ => { Thread.SpinWait(20000); Interlocked.Increment(ref pages); }); } }) { IsBackground = true }.Start();
        Console.WriteLine($"process {Environment.ProcessId}, {GC.GetTotalMemory(true) / 1048576} MB in the heap"); var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 90)
        {
            var (p, l) = (pages, labels); await Task.Factory.StartNew(() => Thread.Sleep(1000), TaskCreationOptions.LongRunning).ConfigureAwait(false); if (clock.Elapsed.TotalSeconds > 3) { paper = false; }
            if (clock.Elapsed.TotalSeconds < 12) { Console.WriteLine($"{clock.Elapsed.TotalSeconds,3:N0} s: {pages - p,3} pages, {labels - l,3} labels a second, {ThreadPool.ThreadCount,3} threads, {ThreadPool.PendingWorkItemCount,4} waiting"); }
        }
    }

    /// <summary>The same traffic after the repair: labels go into a queue, one worker prints them, and it doesn't wait longer than two seconds for an answer. Paper's out from the 3rd to the 9th second.</summary>
    public static async Task Repaired()
    {
        var printer = new TcpListener(IPAddress.Loopback, 0); printer.Start(); port = ((IPEndPoint)printer.LocalEndpoint).Port; var queue = Channel.CreateUnbounded<int>(); var clock = Stopwatch.StartNew(); var (tries, given) = (0, 0);
        new Thread(() => { var open = new List<TcpClient>(); while (true) { var c = printer.AcceptTcpClient(); open.Add(c); c.GetStream().ReadByte(); if (paper) { Thread.Sleep(5); c.GetStream().WriteByte(6); } } }) { IsBackground = true }.Start();
        new Thread(() => { var n = 0; while (true) { Thread.Sleep(20); var order = n++; if (order % 5 == 0) { queue.Writer.TryWrite(order); Interlocked.Increment(ref given); } ThreadPool.QueueUserWorkItem(_ => { Thread.SpinWait(20000); Interlocked.Increment(ref pages); }); } }) { IsBackground = true }.Start();
        _ = Task.Run(async () => { await foreach (var order in queue.Reader.ReadAllAsync()) { while (!await TryPrint(order)) { await Task.Delay(500); } } });
        while (clock.Elapsed.TotalSeconds < 13)
        {
            var (p, l, t) = (pages, labels, tries); await Task.Delay(1000); paper = clock.Elapsed.TotalSeconds is < 3 or > 9;
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,3:N0} s: {pages - p,3} pages, {labels - l,3} labels a second, {ThreadPool.ThreadCount,3} threads, {ThreadPool.PendingWorkItemCount,4} waiting, {given - labels,3} labels in the queue{(tries - t > labels - l ? ", the printer doesn't answer" : "")}");
        }

        async Task<bool> TryPrint(int order)
        {
            tries++; using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2)); using var c = new TcpClient();
            try { await c.ConnectAsync(IPAddress.Loopback, port, limit.Token); var s = c.GetStream(); await s.WriteAsync(Encoding.ASCII.GetBytes($"label for {order}\n"), limit.Token); if (await s.ReadAsync(new byte[1], limit.Token) == 1) { labels++; return true; } } catch (OperationCanceledException) { }
            return false;
        }
    }
}
