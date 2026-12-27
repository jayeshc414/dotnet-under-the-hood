using System.Diagnostics;
using System.Threading.Channels;

/// <summary>The work takes 2.5 seconds, and the sender waits for 1.5. (In real life: 25 and 15.)</summary>
static class AnswerFirst
{
    static readonly TimeSpan work = TimeSpan.FromSeconds(2.5), patience = TimeSpan.FromSeconds(1.5); static readonly double[] pauses = [0.5, 1, 2];

    /// <summary>A sender as the standard describes it: anything but 2xx within its patience is a failure, and then it tries again.</summary>
    static async Task Send(Uri url, string id, Stopwatch w)
    {
        using var http = new HttpClient { Timeout = patience };
        for (var i = 0; i <= pauses.Length; i++)
        {
            var from = w.Elapsed.TotalSeconds; string result; var ok = false;
            try { using var m = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { order = 4711 }) }; m.Headers.Add("webhook-id", id); using var r = await http.SendAsync(m); ok = r.IsSuccessStatusCode; result = $"{(int)r.StatusCode}"; }
            catch (TaskCanceledException) { result = "no answer in time"; }
            Console.WriteLine($"  their attempt {i + 1}: from {from,4:0.0} s to {w.Elapsed.TotalSeconds,4:0.0} s: {result}{(ok ? $"   ({(w.Elapsed.TotalSeconds - from) * 1000:0} ms)" : "")}");
            if (ok) { return; }
            if (i < pauses.Length) { await Task.Delay(TimeSpan.FromSeconds(pauses[i])); }
        }
        Console.WriteLine("  they give up: \"your endpoint doesn't work\"");
    }

    public static async Task Run()
    {
        var w = Stopwatch.StartNew(); var labels = 0;
        async Task Work() { var from = w.Elapsed.TotalSeconds; await Task.Delay(work); Interlocked.Increment(ref labels); Console.WriteLine($"  our work: from {from,4:0.0} s to {w.Elapsed.TotalSeconds,4:0.0} s, and a label is printed"); }
        using var db = new Db("CREATE TABLE inbox(id TEXT PRIMARY KEY, body TEXT, done INT DEFAULT 0)");
        var (app, url) = await Host.Start(a =>
        {
            a.MapPost("/first-work", async () => { await Work(); return Results.Ok(); });
            a.MapPost("/first-answer", async (HttpRequest r) => { var body = await new StreamReader(r.Body).ReadToEndAsync(); db.Do("INSERT INTO inbox(id, body) VALUES($i, $b) ON CONFLICT DO NOTHING", ("$i", r.Headers["webhook-id"].ToString()), ("$b", body)); return Results.Accepted(); });
        });
        await using var _ = app;
        Console.WriteLine("work first, then answer:"); await Send(new(url, "first-work"), "msg_1", w); await Task.Delay(work); Console.WriteLine($"  labels printed: {labels}");
        labels = 0; w.Restart(); using var stop = new CancellationTokenSource();
        var worker = Task.Run(async () => { while (!stop.IsCancellationRequested) { if (db.Do("UPDATE inbox SET done = 1 WHERE id = (SELECT id FROM inbox WHERE done = 0 LIMIT 1)") == 1) { await Work(); } else { await Task.Delay(50); } } });
        Console.WriteLine("write it down, answer, then work:"); await Send(new(url, "first-answer"), "msg_1", w); await Task.Delay(work + TimeSpan.FromSeconds(0.5)); Console.WriteLine($"  labels printed: {labels}"); stop.Cancel(); await worker;
    }

    /// <summary>200 messages, all answered with 202. After 80 of them, the program is stopped, for example by a new version.</summary>
    public static async Task Memory()
    {
        var queue = Channel.CreateUnbounded<string>(); using var db = new Db("CREATE TABLE inbox(id TEXT PRIMARY KEY, done INT DEFAULT 0)"); var accepted = 0;
        var (app, url) = await Host.Start(a => a.MapPost("/", (HttpRequest r) => { var id = r.Headers["webhook-id"].ToString(); queue.Writer.TryWrite(id); db.Do("INSERT INTO inbox(id) VALUES($i)", ("$i", id)); return Results.Accepted(); }));
        using var http = new HttpClient();
        for (var i = 0; i < 200; i++) { using var m = new HttpRequestMessage(HttpMethod.Post, url); m.Headers.Add("webhook-id", $"msg_{i}"); using var r = await http.SendAsync(m); if (r.IsSuccessStatusCode) { accepted++; } }
        var one = 0; while (one < 80 && queue.Reader.TryRead(out _)) { one++; }             // the version with a queue in memory has worked on 80 …
        for (var i = 0; i < 80; i++) { db.Do("UPDATE inbox SET done = 1 WHERE id = (SELECT id FROM inbox WHERE done = 0 LIMIT 1)"); }   // … and the one with a table, too
        await app.StopAsync(); var left = queue.Reader.Count; queue = Channel.CreateUnbounded<string>();                                  // a new process starts with an empty queue
        var two = 0; while (db.Do("UPDATE inbox SET done = 1 WHERE id = (SELECT id FROM inbox WHERE done = 0 LIMIT 1)") == 1) { two++; }
        Console.WriteLine($"{accepted} accepted with 202, then a restart after 80. Queue in memory: {left} gone for good. Table: {two} carried on after the restart, {db.One<int>("SELECT count(*) FROM inbox WHERE done = 0")} open.");
    }
}
