using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

// Three queue incidents on a real RabbitMQ broker: a growing backlog, a message handled twice, and events out of order.
static class Queues
{
    static async Task<IChannel> Channel(IConnection con, params string[] queues)
    {
        var ch = await con.CreateChannelAsync();
        foreach (var q in queues) { await ch.QueueDeleteAsync(q); await ch.QueueDeclareAsync(q, durable: true, exclusive: false, autoDelete: false); }
        return ch;
    }

    // ---- order e-mails: 60 a second come in; the mail provider slows from 10 to 40 ms per call at 10 s
    public static async Task Backlog()
    {
        await using var con = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
        await using var ch = await Channel(con, "mails");
        var clock = Stopwatch.StartNew(); var providerMs = 10; var handled = 0; double oldest = 0;
        async Task<IChannel> Worker(ushort atOnce)
        {
            var w = await con.CreateChannelAsync(new CreateChannelOptions(false, false, consumerDispatchConcurrency: atOnce)); await w.BasicQosAsync(0, atOnce, false);
            var consumer = new AsyncEventingBasicConsumer(w);
            consumer.ReceivedAsync += async (_, ea) =>
            {
                Volatile.Write(ref oldest, clock.Elapsed.TotalSeconds - double.Parse(Encoding.UTF8.GetString(ea.Body.Span)));
                await Task.Delay(Volatile.Read(ref providerMs)); Interlocked.Increment(ref handled); await w.BasicAckAsync(ea.DeliveryTag, false);
            };
            await w.BasicConsumeAsync("mails", autoAck: false, consumer); return w;
        }
        var worker = await Worker(1);
        var publish = Task.Run(async () =>
        {
            await using var p = await con.CreateChannelAsync();
            for (var i = 0; i < 45 * 60; i++)
            {
                var due = i * 1000.0 / 60; var wait = due - clock.Elapsed.TotalMilliseconds; if (wait > 1) { await Task.Delay((int)wait); }
                await p.BasicPublishAsync("", "mails", Encoding.UTF8.GetBytes((due / 1000).ToString("F3")));
            }
        });
        Console.WriteLine("second waiting handled-per-second oldest-s");
        for (var s = 0; s < 45; s++)
        {
            if (s == 10) { providerMs = 40; }
            if (s == 30) { await worker.CloseAsync(); worker = await Worker(6); }                    // the fix: six at a time
            var before = Volatile.Read(ref handled); await Task.Delay(Math.Max(0, (s + 1) * 1000 - (int)clock.ElapsedMilliseconds));
            Console.WriteLine($"{s,2} {await ch.MessageCountAsync("mails")} {Volatile.Read(ref handled) - before} {Volatile.Read(ref oldest):F1}");
        }
        await publish; await worker.CloseAsync();

        // how far can it scale? the provider takes 40 ms and allows 10 calls at once; more get 429 and go back on the queue
        foreach (var atOnce in new ushort[] { 1, 2, 6, 10, 40 })
        {
            await using var c2 = await Channel(con, "mails2"); for (var i = 0; i < 1500; i++) { await c2.BasicPublishAsync("", "mails2", new byte[] { 1 }); }
            int ok = 0, tooMany = 0, busy = 0; await using var w = await con.CreateChannelAsync(new CreateChannelOptions(false, false, consumerDispatchConcurrency: atOnce)); await w.BasicQosAsync(0, atOnce, false);
            var consumer = new AsyncEventingBasicConsumer(w);
            consumer.ReceivedAsync += async (_, ea) =>
            {
                if (Interlocked.Increment(ref busy) > 10) { Interlocked.Increment(ref tooMany); await Task.Delay(5); Interlocked.Decrement(ref busy); await w.BasicNackAsync(ea.DeliveryTag, false, requeue: true); return; }
                await Task.Delay(40); Interlocked.Decrement(ref busy); Interlocked.Increment(ref ok); await w.BasicAckAsync(ea.DeliveryTag, false);
            };
            await w.BasicConsumeAsync("mails2", autoAck: false, consumer); await Task.Delay(500); var (o, t) = (ok, tooMany); await Task.Delay(3000);
            Console.WriteLine($"{atOnce} at a time: {(ok - o) / 3.0:F0} sent a second, {(tooMany - t) / 3.0:F0} rejected with 429 a second"); await w.CloseAsync();
        }
        await ch.QueueDeleteAsync("mails"); await ch.QueueDeleteAsync("mails2");
    }

    // ---- 500 orders to ship; the worker process dies on every 50th one
    public static async Task ShippedTwice()
    {
        await using var admin = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
        foreach (var mode in new[] { "acknowledge first, then ship", "ship, then acknowledge", "ship once per message id, then acknowledge" })
        {
            await using var pub = await Channel(admin, "ship");
            using var db = new SqliteConnection("Data Source=:memory:"); db.Open();
            int Sql(string s) { using var c = db.CreateCommand(); c.CommandText = s; return c.ExecuteNonQuery(); }
            long One(string s) { using var c = db.CreateCommand(); c.CommandText = s; return (long)c.ExecuteScalar()!; }
            Sql("CREATE TABLE Shipments (Id INTEGER PRIMARY KEY, OrderId INT); CREATE TABLE Inbox (MessageId TEXT PRIMARY KEY)");
            for (var i = 1; i <= 500; i++) { await pub.BasicPublishAsync("", "ship", false, new BasicProperties { MessageId = $"ship-{i}", Persistent = true }, Encoding.UTF8.GetBytes(i.ToString())); }

            var crashed = new HashSet<int>(); var crashes = 0; var log = new List<string>(); var clock = Stopwatch.StartNew();
            while (true)
            {
                await using var con = await new ConnectionFactory { HostName = "localhost", AutomaticRecoveryEnabled = false }.CreateConnectionAsync();
                await using var ch = await con.CreateChannelAsync(); await ch.BasicQosAsync(0, 1, false); var died = false;
                while (await ch.BasicGetAsync("ship", autoAck: false) is { } m)
                {
                    var order = int.Parse(Encoding.UTF8.GetString(m.Body.Span)); var dies = order % 50 == 0 && crashed.Add(order);
                    void Log(string s) { if (order == 250) { log.Add($"  {clock.ElapsedMilliseconds,5} ms  {s}"); } }
                    Log($"message ship-{order} delivered, redelivered: {m.Redelivered.ToString().ToLowerInvariant()}");
                    if (mode.StartsWith("ack")) { await ch.BasicAckAsync(m.DeliveryTag, false); Log("acknowledged"); if (dies) { died = true; Log("worker process dies"); break; } }
                    using (var tx = db.BeginTransaction())
                    {
                        if (!mode.StartsWith("ship once") || Sql($"INSERT OR IGNORE INTO Inbox VALUES ('{m.BasicProperties.MessageId}')") == 1) { Sql($"INSERT INTO Shipments (OrderId) VALUES ({order})"); Log($"order {order} shipped"); }
                        else { Log("message id already in the inbox, nothing to do"); }
                        tx.Commit();
                    }
                    if (dies) { died = true; Log("worker process dies before it can acknowledge"); break; }
                    if (!mode.StartsWith("ack")) { await ch.BasicAckAsync(m.DeliveryTag, false); Log("acknowledged"); }
                }
                if (!died) { break; }
                crashes++; await con.AbortAsync(); await Task.Delay(50);                              // the broker sees the connection drop
            }
            Console.WriteLine($"{mode}: {crashes} crashes, {One("SELECT COUNT(*) FROM Shipments")} shipments, {One("SELECT COUNT(*) FROM (SELECT 1 FROM Shipments GROUP BY OrderId HAVING COUNT(*) > 1)")} orders shipped twice, {500 - One("SELECT COUNT(DISTINCT OrderId) FROM Shipments")} never shipped");
            foreach (var l in log) { Console.WriteLine(l); }
        }
        await using var d = await admin.CreateChannelAsync(); await d.QueueDeleteAsync("ship");
    }

    // ---- 600 orders, three events each, published in order; the handler writes the order's status
    public static async Task OutOfOrder()
    {
        await using var con = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
        string[] names = ["placed", "paid", "shipped"];
        foreach (var (name, consumers, queues, version) in new[] { ("1 consumer", 1, 1, false), ("2 consumers", 2, 1, false), ("4 consumers", 4, 1, false), ("8 consumers", 8, 1, false),
            ("4 consumers, one queue each, chosen by order id", 4, 4, false), ("4 consumers, older versions ignored", 4, 1, true) })
        {
            var qs = Enumerable.Range(0, queues).Select(i => $"events.{i}").ToArray(); await using var pub = await Channel(con, qs);
            for (var block = 0; block < 200; block++) { for (var e = 0; e < 3; e++) { for (var o = 1; o <= 3; o++) { var id = block * 3 + o; await pub.BasicPublishAsync("", qs[id % queues], Encoding.UTF8.GetBytes($"{id}:{e}")); } } }
            var status = new int[601]; Array.Fill(status, -1); var disorder = new HashSet<int>(); var last = new int[601]; Array.Fill(last, -1); var left = 1800; var done = new TaskCompletionSource(); var clock = Stopwatch.StartNew(); var log = new List<string>();
            var channels = new List<IChannel>();
            for (var n = 0; n < consumers; n++)
            {
                var ch = await con.CreateChannelAsync(); channels.Add(ch); await ch.BasicQosAsync(0, 1, false); var rng = new Random(n + 1); var who = n + 1; var consumer = new AsyncEventingBasicConsumer(ch);
                consumer.ReceivedAsync += async (_, ea) =>
                {
                    var p = Encoding.UTF8.GetString(ea.Body.Span).Split(':'); int id = int.Parse(p[0]), e = int.Parse(p[1]);
                    await Task.Delay(rng.NextDouble() < 0.05 ? 25 : rng.Next(2, 6));                 // most take a few ms, one in twenty is slow
                    lock (status)
                    {
                        if (e < last[id]) { disorder.Add(id); } last[id] = Math.Max(last[id], e);
                        if (!version || e > status[id]) { status[id] = e; }
                        if (name == "4 consumers") { log.Add($"{id}|  {clock.ElapsedMilliseconds,4} ms  consumer {who}: order {id} -> {names[e]}"); }
                    }
                    await ch.BasicAckAsync(ea.DeliveryTag, false); if (Interlocked.Decrement(ref left) == 0) { done.SetResult(); }
                };
                await ch.BasicConsumeAsync(qs[n % queues], autoAck: false, consumer);
            }
            await done.Task; var took = clock.Elapsed.TotalSeconds; foreach (var c in channels) { await c.CloseAsync(); }
            Console.WriteLine($"{name}: {1800 / took:F0} events a second, {disorder.Count} of 600 orders handled out of order, {status.Skip(1).Count(s => s != 2)} left with the wrong status");
            if (name == "4 consumers") { var bad = Enumerable.Range(1, 600).First(i => status[i] == 0); foreach (var l in log.Where(l => l.StartsWith(bad + "|"))) { Console.WriteLine(l.Split('|')[1]); } }
        }
        await using var d = await con.CreateChannelAsync(); for (var i = 0; i < 4; i++) { await d.QueueDeleteAsync($"events.{i}"); }
    }
}
