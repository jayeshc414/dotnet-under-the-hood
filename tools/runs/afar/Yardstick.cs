using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

/// <summary>"Your program is slow." Eight numbers in ten seconds, the same ones here and there: how fast is this machine, and how far is everything away?</summary>
static class Yardstick
{
    static double Middle(int n, Action what) { what(); var all = new List<double>(); for (var i = 0; i < n; i++) { var w = Stopwatch.StartNew(); what(); all.Add(w.Elapsed.TotalMilliseconds); } return all.Order().ElementAt(n / 2); }

    public static async Task Run()
    {
        var total = Stopwatch.StartNew(); Console.WriteLine($"   {Environment.ProcessorCount} cores, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576.0 / 1024:N1} GB of memory for this program"); var data = new byte[1 << 20]; RandomNumberGenerator.Fill(data);
        double Work(int threads) { var done = 0; var w = Stopwatch.StartNew(); Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, _ => { while (w.ElapsedMilliseconds < 1000) { SHA256.HashData(data); Interlocked.Increment(ref done); } }); return done / w.Elapsed.TotalSeconds; }
        Print("one core works through", Work(1), "MB a second (SHA-256)"); Print("four at the same time", Work(4), "MB a second");
        var file = Path.Combine(Path.GetTempPath(), "yardstick"); using (var f = File.OpenHandle(file, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.WriteThrough)) { var at = 0L; Print("writing 4 KB, until it's really there", Middle(100, () => { RandomAccess.Write(f, data.AsSpan(0, 4096), at); at += 4096; }), "ms"); } File.Delete(file);
        double Name(string name) { var w = Stopwatch.StartNew(); try { Dns.GetHostAddresses(name, AddressFamily.InterNetwork); } catch (SocketException) { return -1; } return w.Elapsed.TotalMilliseconds; } var host = Environment.GetEnvironmentVariable("NAME") ?? "localhost"; Name(host); Print($"looking up a name", Name(host), "ms");
        await using var c = new SqlConnection(Sql.Server + ";Database=master"); await c.OpenAsync(); await Slow.Way(c, 20); Print("a question to the database, there and back", await Slow.Way(c, 100), "ms");
        var big = Stopwatch.StartNew(); await using (var q = new SqlCommand("SELECT TOP 5000 REPLICATE(CAST('x' AS varchar(max)), 2000) FROM GENERATE_SERIES(1, 5000)", c)) { await using var r = await q.ExecuteReaderAsync(); while (await r.ReadAsync()) { _ = r.GetString(0); } } Print("10 MB from the database", big.Elapsed.TotalMilliseconds, "ms");
        await using (var q = new SqlCommand("SELECT SYSUTCDATETIME()", c)) { var before = DateTime.UtcNow; var there = (DateTime)(await q.ExecuteScalarAsync())!; var after = DateTime.UtcNow; Print("the database's clock is ahead by", (there - before.AddTicks((after - before).Ticks / 2)).TotalMilliseconds, "ms"); }
        Console.WriteLine($"   ({total.Elapsed.TotalSeconds:N0} s)");
    }
    static void Print(string what, double value, string unit) => Console.WriteLine($"   {what,-42} {value,9:N1} {unit}");

    /// <summary>A name server on two addresses: the first one hears everything and says nothing, the second one answers.</summary>
    public static async Task NameServer()
    {
        var silent = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 53)); _ = Task.Run(async () => { while (true) { await silent.ReceiveAsync(); } }); var answers = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.3"), 53)); Console.WriteLine("name servers: 127.0.0.2 says nothing, 127.0.0.3 answers");
        while (true)
        {
            var got = await answers.ReceiveAsync(); var (question, from) = (got.Buffer, got.RemoteEndPoint); var end = 12; while (question[end] != 0) { end += question[end] + 1; } end += 5; var v4 = question[end - 3] == 1; byte[] head = [question[0], question[1], 0x81, 0x80, 0, 1, 0, (byte)(v4 ? 1 : 0), 0, 0, 0, 0];
            byte[] address = v4 ? [0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 10, 20, 4, 7] : [], reply = [.. head, .. question.AsSpan(12, end - 12), .. address]; await answers.SendAsync(reply, reply.Length, from);
        }
    }
}
