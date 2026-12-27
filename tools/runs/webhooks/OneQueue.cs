using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

/// <summary>20 customers, ten messages a second. One customer's server doesn't answer. We wait for 1.5 seconds, as the standard says (15 in real life).</summary>
static class OneQueue
{
    record Message(int Customer, double Written);

    public static async Task Run()
    {
        var (app, url) = await Host.Start(a => a.MapPost("/{customer:int}", async (int customer, HttpContext c) => { if (customer == 7) { try { await Task.Delay(60_000, c.RequestAborted); } catch (OperationCanceledException) { } } return Results.Ok(); }));
        await using var _ = app;
        foreach (var how in new[] { "one queue, 4 workers", "one queue per customer" })
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1.5) }; var w = Stopwatch.StartNew(); var done = new ConcurrentBag<(int Customer, double Delay, double At)>(); var timeouts = 0;
            async Task Deliver(Message m) { try { using var r = await http.PostAsync(new Uri(url, $"{m.Customer}"), null); done.Add((m.Customer, w.Elapsed.TotalSeconds - m.Written, m.Written)); } catch (TaskCanceledException) { Interlocked.Increment(ref timeouts); } }
            async Task Worker(ChannelReader<Message> q) { await foreach (var m in q.ReadAllAsync()) { await Deliver(m); } }
            var queues = Enumerable.Range(0, how == "one queue, 4 workers" ? 1 : 20).Select(_ => Channel.CreateUnbounded<Message>()).ToArray();
            var workers = queues.SelectMany(q => Enumerable.Range(0, queues.Length == 1 ? 4 : 1).Select(_ => Worker(q.Reader))).ToArray();
            // Customer 7 is a big one: every fourth message is for them.
            var rnd = new Random(5);
            for (var i = 0; i < 1200; i++)
            {
                var c = i % 4 == 0 ? 7 : rnd.Next(20) is var x && x == 7 ? 8 : x; await queues[queues.Length == 1 ? 0 : c].Writer.WriteAsync(new(c, w.Elapsed.TotalSeconds)); await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, i * 10 - w.Elapsed.TotalMilliseconds)));
            }
            var end = w.Elapsed.TotalSeconds; await Task.Delay(300);
            var others = done.Where(d => d.Customer != 7).ToList(); var sorted = others.Select(d => d.Delay).Order().ToList(); var written = 900;
            Console.WriteLine($"{how,-24} {end:0} s, 1,200 messages, {written} of them for the other 19: {others.Count} delivered in that time, half of them within {sorted[sorted.Count / 2]:0.000} s, the slowest after {sorted[^1]:0.000} s; attempts at the silent one: {timeouts}");
            foreach (var g in others.GroupBy(d => (int)d.At / 2 * 2).OrderBy(g => g.Key)) { Console.WriteLine($"    written from {g.Key,2} s on: {g.Count(),3} delivered, on average after {g.Average(d => d.Delay):0.000} s"); }
            // Not to the end: with one queue, that would take minutes. The workers end with the program.
        }
    }
}
