using System.Diagnostics;

namespace Background;

/// <summary>100 orders in a moment, then the server is stopped (a deploy) or killed (out of memory, power cut). How many mails go out, after it has been started again?</summary>
public static class Lost
{
    static int _port = 18400;

    static Process Start(string way, int port, string mails, string cs) => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["server", way, port.ToString(), mails, cs]))!;

    public static async Task ReadyAsync(HttpClient c) { for (var i = 0; i < 200; i++) { try { await c.GetStringAsync("/ready"); return; } catch (HttpRequestException) { await Task.Delay(50); } } }

    public static async Task RunAsync()
    {
        var cs = await Db.FreshAsync("BackgroundJobs");
        // the five ways don't get in each other's way: each has its own server, and only the last one uses the database
        await Task.WhenAll(new[] { "in the request", "forgotten", "queue, work can be cancelled", "queue, finishes", "queue, finishes, 1 s to stop", "hangfire" }.Select(async way =>
        {
            foreach (var kill in new[] { false, true })
            {
                var port = Interlocked.Increment(ref _port); var mails = Path.Combine(Path.GetTempPath(), $"uth-mails-{port}.txt"); File.Delete(mails); File.WriteAllText(mails, "");
                using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
                using var p = Start(way, port, mails, cs); await ReadyAsync(client);
                using (var warm = await client.PostAsync("/orders/0", null)) { } await Task.Delay(900); var before = File.ReadAllLines(mails).Length;
                var t = Stopwatch.StartNew(); var accepted = 0; var slowest = 0.0; var gate = new Lock();
                await Parallel.ForEachAsync(Enumerable.Range(1, 100), new ParallelOptions { MaxDegreeOfParallelism = 10 }, async (id, ct) =>
                {
                    var s = Stopwatch.GetTimestamp(); using var r = await client.PostAsync($"/orders/{id}", null, ct); if (r.IsSuccessStatusCode) Interlocked.Increment(ref accepted);
                    lock (gate) slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(s).TotalMilliseconds);
                });
                var took = t.ElapsedMilliseconds; t.Restart();
                if (kill) p.Kill(); else Process.Start("kill", ["-TERM", p.Id.ToString()])!.WaitForExit();
                await p.WaitForExitAsync(); var stopped = t.ElapsedMilliseconds; var first = File.ReadAllLines(mails).Length - before;
                using var again = Start(way, port, mails, cs); await ReadyAsync(client); await Task.Delay(way == "hangfire" ? 9000 : 700);
                var lines = File.ReadAllLines(mails).Where(l => l != "0").ToList();
                Console.WriteLine($"  {way}, {(kill ? "killed" : "stopped")}: {accepted} orders accepted in {took} ms (slowest {slowest:0}); gone after {stopped} ms with {first} mails sent; after the restart {lines.Distinct().Count()} of 100, {lines.Count - lines.Distinct().Count()} twice");
                again.Kill(); await again.WaitForExitAsync(); File.Delete(mails);
            }
        }));
    }

    /// <summary>Hangfire, and a server that is killed right after a mail has gone out. Is that customer's job done, or does it come again?</summary>
    public static async Task TwiceAsync()
    {
        var rounds = await Task.WhenAll(Enumerable.Range(0, 12).Select(async round =>
        {
            await Task.Delay(round * 150); var port = 18600 + round; var mails = Path.Combine(Path.GetTempPath(), $"uth-mails-{port}.txt"); File.WriteAllText(mails, ""); var cs = await Db.FreshAsync($"BackgroundTwice{round}");
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            using var p = Start("hangfire", port, mails, cs); await ReadyAsync(client);
            for (var id = 1; id <= 20; id++) { using var r = await client.PostAsync($"/orders/{id}", null); }
            while (File.ReadAllLines(mails).Length < 10) await Task.Delay(1);
            p.Kill(); await p.WaitForExitAsync();
            using var again = Start("hangfire", port, mails, cs); await ReadyAsync(client); await Task.Delay(12000);
            var lines = File.ReadAllLines(mails); again.Kill(); await again.WaitForExitAsync(); File.Delete(mails);
            return (All: lines.Distinct().Count(), Twice: lines.Length - lines.Distinct().Count());
        }));
        Console.WriteLine($"  12 rounds of 20 orders, killed after the 10th mail: every mail arrived in {rounds.Count(r => r.All == 20)} rounds, one customer got two in {rounds.Count(r => r.Twice > 0)}");
        for (var i = 0; i < 12; i++) await Db.RunAsync(Db.To("master"), $"ALTER DATABASE BackgroundTwice{i} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE BackgroundTwice{i}");
    }
}
