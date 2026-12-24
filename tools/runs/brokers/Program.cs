// Runs behind the caching and messaging animations. Pick one: race, stampede, poison, ordering, outbox, saga, kafka.
// They need local brokers: Redis on UTH_REDIS (default localhost:6390), RabbitMQ on localhost:5672, Kafka on localhost:9092.
using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using MassTransit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using StackExchange.Redis;

var redisAt = Environment.GetEnvironmentVariable("UTH_REDIS") ?? "localhost:6390";
switch (args[0])
{
    case "race": await Race(redisAt); break;
    case "stampede": await Stampede(redisAt); break;
    case "poison": await Poison(); break;
    case "ordering": await Ordering(); break;
    case "outbox": await Outbox(); break;
    case "saga": await Runs.Saga.SagaRun.Go(); break;
    case "kafka": await KafkaGroups(); break;
}

// ---------------------------------------------------------------- cache-aside: the read that stores an old price
static async Task Race(string redisAt)
{
    using var mux = await ConnectionMultiplexer.ConnectAsync(redisAt);
    var cache = mux.GetDatabase();
    using var db = Sql("race"); Exec(db, "CREATE TABLE Prices (Id INTEGER PRIMARY KEY, Price INTEGER); INSERT INTO Prices VALUES (42, 12)");
    await cache.KeyDeleteAsync("price:42");
    var sw = Stopwatch.StartNew();
    void Log(string s) { Console.WriteLine($"{sw.ElapsedMilliseconds,4} ms  {s}"); }
    var readerLoaded = new TaskCompletionSource();
    var writerDone = new TaskCompletionSource();

    var reader = Task.Run(async () =>
    {
        var hit = await cache.StringGetAsync("price:42");
        Log($"reader: GET price:42 -> {(hit.IsNull ? "nil (miss)" : hit)}");
        var price = Scalar(db, "SELECT Price FROM Prices WHERE Id = 42");
        Log($"reader: SELECT Price -> {price}");
        readerLoaded.SetResult();
        await writerDone.Task;                                   // the reader is slow here: a GC pause, a busy thread, the network
        await cache.StringSetAsync("price:42", price, TimeSpan.FromSeconds(60));
        Log($"reader: SET price:42 {price} EX 60");
    });
    var writer = Task.Run(async () =>
    {
        await readerLoaded.Task;
        Exec(db, "UPDATE Prices SET Price = 55 WHERE Id = 42");
        Log("writer: UPDATE Price = 55, committed");
        var deleted = await cache.KeyDeleteAsync("price:42");
        Log($"writer: DEL price:42 -> {(deleted ? 1 : 0)} key(s) removed");
        writerDone.SetResult();
        await Task.Delay(500);
        var again = await cache.KeyDeleteAsync("price:42");
        Log($"writer: second, delayed DEL -> {(again ? 1 : 0)} key(s) removed");
    });
    await reader;
    var stale = 0;
    for (var i = 0; i < 100; i++) { if ((int)await cache.StringGetAsync("price:42") != 55) { stale++; } }
    Log($"100 reads: {stale} got the old price; database says {Scalar(db, "SELECT Price FROM Prices WHERE Id = 42")}, cache says {await cache.StringGetAsync("price:42")}, TTL {(await cache.KeyTimeToLiveAsync("price:42"))!.Value.TotalSeconds:F0} s");
    await writer;
    var after = await cache.StringGetAsync("price:42");
    Log($"next read: {(after.IsNull ? "miss, loads " + Scalar(db, "SELECT Price FROM Prices WHERE Id = 42") : after)}");
}

// ---------------------------------------------------------------- one hot key expires while requests keep arriving
static async Task Stampede(string redisAt)
{
    foreach (var (servers, rps, loadMs) in new[] { (1, 500, 200), (4, 500, 200), (4, 1000, 100), (4, 2000, 200), (8, 1000, 400) })
    {
        var plain = await Run(servers, rps, loadMs, hybrid: false);
        var hybrid = await Run(servers, rps, loadMs, hybrid: true);
        Console.WriteLine($"servers {servers}, {rps} req/s, load {loadMs} ms: cache-aside ran {plain} queries, HybridCache ran {hybrid}");
    }

    async Task<int> Run(int servers, int rps, int loadMs, bool hybrid)
    {
        var key = "hot:" + Guid.NewGuid().ToString("N");
        var queries = 0;
        async Task<string> Load() { Interlocked.Increment(ref queries); await Task.Delay(loadMs); return "value"; }

        var hosts = new List<(ServiceProvider Sp, Func<Task> Handle)>();
        for (var i = 0; i < servers; i++)
        {
            var services = new ServiceCollection();
            services.AddStackExchangeRedisCache(o => o.Configuration = redisAt);
            services.AddHybridCache();
            var sp = services.BuildServiceProvider();
            var cache = sp.GetRequiredService<HybridCache>();
            var mux = await ConnectionMultiplexer.ConnectAsync(redisAt);
            var redis = mux.GetDatabase();
            await redis.PingAsync();
            await cache.GetOrCreateAsync("warm:" + key + i, _ => ValueTask.FromResult("x"));   // connect before measuring
            async Task Protected() => await cache.GetOrCreateAsync(key, async _ => await Load());
            async Task Unprotected() { if ((await redis.StringGetAsync(key)).IsNull) { var v = await Load(); await redis.StringSetAsync(key, v, TimeSpan.FromSeconds(60)); } }
            hosts.Add((sp, hybrid ? Protected : Unprotected));
        }
        // an open loop: requests arrive on time whether or not earlier ones have finished
        var total = rps * (loadMs + 150) / 1000;
        var tasks = new Task[total];
        var clock = Stopwatch.StartNew();
        await Task.Factory.StartNew(() =>
        {
            for (var i = 0; i < total; i++)
            {
                var due = i * 1000.0 / rps;
                while (clock.Elapsed.TotalMilliseconds < due) { Thread.SpinWait(200); }
                tasks[i] = hosts[i % servers].Handle();
            }
        }, TaskCreationOptions.LongRunning);
        await Task.WhenAll(tasks);
        foreach (var h in hosts) { await h.Sp.DisposeAsync(); }
        return queries;
    }
}

// ---------------------------------------------------------------- one message that always fails
static async Task Poison()
{
    await using var con = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
    await using var ch = await con.CreateChannelAsync();
    await Clean(ch, "work.hot", "work.q", "work.dlq");

    // 1. requeue: true. The broker puts the message back where it was, at the head.
    await ch.QueueDeclareAsync("work.hot", durable: false, exclusive: false, autoDelete: false);
    var hot = await Consume(con, ch, "work.hot", TimeSpan.FromSeconds(1), null);
    Console.WriteLine($"requeue: true, one second: message 3 delivered {hot.Deliveries.GetValueOrDefault(3):N0} times; handled: {string.Join(",", hot.Done)}; still waiting: {8 - hot.Done.Count}");

    // 2. a quorum queue with a delivery limit and a dead-letter exchange
    await ch.QueueDeclareAsync("work.dlq", durable: true, exclusive: false, autoDelete: false);
    await ch.QueueDeclareAsync("work.q", durable: true, exclusive: false, autoDelete: false, arguments: new Dictionary<string, object?>
    {
        ["x-queue-type"] = "quorum", ["x-delivery-limit"] = 3, ["x-dead-letter-exchange"] = "", ["x-dead-letter-routing-key"] = "work.dlq",
    });
    var log = new List<string>();
    var ok = await Consume(con, ch, "work.q", TimeSpan.FromSeconds(2), log);
    foreach (var l in log) { Console.WriteLine("  " + l); }
    Console.WriteLine($"delivery limit 3: message 3 delivered {ok.Deliveries.GetValueOrDefault(3)} times; handled: {string.Join(",", ok.Done)}");
    var dead = await ch.BasicGetAsync("work.dlq", autoAck: true);
    var death = (IDictionary<string, object?>)((IList<object?>)dead!.BasicProperties.Headers!["x-death"]!)[0]!;
    Console.WriteLine($"dead-letter queue holds message {Encoding.UTF8.GetString(dead.Body.Span)}: reason {Encoding.UTF8.GetString((byte[])death["reason"]!)}, from queue {Encoding.UTF8.GetString((byte[])death["queue"]!)}, count {death["count"]}");
    await Clean(ch, "work.hot", "work.q", "work.dlq");

    static async Task<(Dictionary<int, int> Deliveries, List<int> Done)> Consume(IConnection con, IChannel pub, string queue, TimeSpan time, List<string>? log)
    {
        for (var i = 1; i <= 8; i++) { await pub.BasicPublishAsync("", queue, Encoding.UTF8.GetBytes(i.ToString())); }
        await Task.Delay(200);
        var deliveries = new Dictionary<int, int>(); var done = new List<int>();
        await using var ch = await con.CreateChannelAsync();
        await ch.BasicQosAsync(0, 1, false);
        var sw = Stopwatch.StartNew();
        var consumer = new AsyncEventingBasicConsumer(ch);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            var id = int.Parse(Encoding.UTF8.GetString(ea.Body.Span));
            deliveries[id] = deliveries.GetValueOrDefault(id) + 1;
            if (id == 3)
            {
                log?.Add($"{sw.ElapsedMilliseconds,3} ms  message {id} fails, delivery {deliveries[id]}, nack requeue");
                await ch.BasicNackAsync(ea.DeliveryTag, false, requeue: true);
            }
            else { done.Add(id); log?.Add($"{sw.ElapsedMilliseconds,3} ms  message {id} handled"); await ch.BasicAckAsync(ea.DeliveryTag, false); }
        };
        var tag = await ch.BasicConsumeAsync(queue, autoAck: false, consumer);
        await Task.Delay(time);
        await ch.BasicCancelAsync(tag);
        return (deliveries, done);
    }
}

// ---------------------------------------------------------------- competing consumers, then one queue per key
static async Task Ordering()
{
    await using var con = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
    await using var pub = await con.CreateChannelAsync();
    string[] steps = ["placed", "paid", "shipped"];
    int[] work = [120, 40, 20];                                  // placing is the slow step
    var messages = new List<(int Order, int Step)>();
    foreach (var o in new[] { 7, 8 }) { for (var s = 0; s < 3; s++) { messages.Add((o, s)); } }

    foreach (var partitioned in new[] { false, true })
    {
        string[] queues = partitioned ? ["orders.0", "orders.1"] : ["orders"];
        await Clean(pub, "orders", "orders.0", "orders.1");
        foreach (var q in queues) { await pub.QueueDeclareAsync(q, false, false, false); }
        foreach (var (o, s) in messages) { await pub.BasicPublishAsync("", partitioned ? $"orders.{o % 2}" : "orders", Encoding.UTF8.GetBytes($"{o}:{s}")); }
        await Task.Delay(200);
        Console.WriteLine(partitioned ? "== one queue per key (order id % 2), one consumer each" : "== one queue, two competing consumers");
        var finished = new List<(int Order, int Step)>(); var left = messages.Count; var all = new TaskCompletionSource();
        var sw = new Stopwatch(); var log = new List<(long At, string Line)>(); var channels = new List<IChannel>();
        foreach (var w in new[] { 'A', 'B' })
        {
            var ch = await con.CreateChannelAsync(); channels.Add(ch);
            await ch.BasicQosAsync(0, 1, false);
            var c = new AsyncEventingBasicConsumer(ch);
            c.ReceivedAsync += async (_, ea) =>
            {
                var p = Encoding.UTF8.GetString(ea.Body.Span).Split(':').Select(int.Parse).ToArray();
                lock (log) { log.Add((sw.ElapsedMilliseconds, $"{w} starts {p[0]} {steps[p[1]]}")); }
                await Task.Delay(work[p[1]]);
                lock (log) { log.Add((sw.ElapsedMilliseconds, $"{w} finishes {p[0]} {steps[p[1]]}")); finished.Add((p[0], p[1])); }
                await ch.BasicAckAsync(ea.DeliveryTag, false);
                if (Interlocked.Decrement(ref left) == 0) { all.TrySetResult(); }
            };
            if (!sw.IsRunning) { sw.Start(); }
            await ch.BasicConsumeAsync(partitioned ? $"orders.{(w == 'A' ? 1 : 0)}" : "orders", false, c);
        }
        await all.Task.WaitAsync(TimeSpan.FromSeconds(10));
        foreach (var (at, line) in log) { Console.WriteLine($"  {at,4} ms  {line}"); }
        foreach (var o in new[] { 7, 8 })
        {
            var seq = finished.Where(f => f.Order == o).Select(f => f.Step).ToList();
            Console.WriteLine($"  order {o} finished: {string.Join(" > ", seq.Select(s => steps[s]))} {(seq.SequenceEqual([0, 1, 2]) ? "in order" : "OUT OF ORDER")}");
        }
        foreach (var ch in channels) { await ch.CloseAsync(); }
    }
    await Clean(pub, "orders", "orders.0", "orders.1");
}

// ---------------------------------------------------------------- the dual write, and the outbox that replaces it
static async Task Outbox()
{
    using var db = Sql("outbox");
    Exec(db, "CREATE TABLE Orders (Id INTEGER PRIMARY KEY); CREATE TABLE Outbox (Seq INTEGER PRIMARY KEY, MessageId TEXT, Body TEXT, SentAt TEXT); CREATE TABLE Processed (MessageId TEXT PRIMARY KEY)");
    await using var con = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
    await using var ch = await con.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
    await Clean(ch, "shipping");
    await ch.QueueDeclareAsync("shipping", true, false, false);
    async Task Publish(string id, string body) => await ch.BasicPublishAsync("", "shipping", false, new BasicProperties { MessageId = id, Persistent = true }, Encoding.UTF8.GetBytes(body));
    async Task<uint> Waiting() => (await ch.QueueDeclarePassiveAsync("shipping")).MessageCount;
    async Task Relay(bool crashBeforeMark)
    {
        using var q = db.CreateCommand(); q.CommandText = "SELECT Seq, MessageId, Body FROM Outbox WHERE SentAt IS NULL ORDER BY Seq";
        var rows = new List<(long Seq, string Id, string Body)>();
        using (var r = q.ExecuteReader()) { while (r.Read()) { rows.Add((r.GetInt64(0), r.GetString(1), r.GetString(2))); } }
        foreach (var row in rows)
        {
            await Publish(row.Id, row.Body);
            Console.WriteLine($"  relay: published {row.Body}, broker confirmed");
            if (crashBeforeMark) { Console.WriteLine("  relay: crashed before marking the row sent"); return; }
            Exec(db, $"UPDATE Outbox SET SentAt = 'now' WHERE Seq = {row.Seq}");
            Console.WriteLine($"  relay: marked row {row.Seq} sent");
        }
    }
    long Unsent() => Scalar(db, "SELECT COUNT(*) FROM Outbox WHERE SentAt IS NULL");

    Console.WriteLine("dual write:");
    Exec(db, "INSERT INTO Orders VALUES (43)");
    Console.WriteLine("  order 43 committed; the process crashes before publishing");
    Console.WriteLine($"  orders {Scalar(db, "SELECT COUNT(*) FROM Orders")}, messages in shipping {await Waiting()}");

    Console.WriteLine("outbox:");
    Exec(db, "BEGIN; INSERT INTO Orders VALUES (44); INSERT INTO Outbox (MessageId, Body) VALUES ('m-44', 'OrderPlaced 44'); COMMIT;");
    Console.WriteLine($"  order 44 and its outbox row committed together; the process crashes; unsent {Unsent()}, messages {await Waiting()}");
    await Relay(false);
    Console.WriteLine($"  unsent {Unsent()}, messages {await Waiting()}");

    Console.WriteLine("relay crash:");
    Exec(db, "BEGIN; INSERT INTO Orders VALUES (45); INSERT INTO Outbox (MessageId, Body) VALUES ('m-45', 'OrderPlaced 45'); COMMIT;");
    await Relay(true);
    Console.WriteLine($"  unsent {Unsent()}, messages {await Waiting()}");
    await Relay(false);
    Console.WriteLine($"  unsent {Unsent()}, messages {await Waiting()}");

    Console.WriteLine("consumer with an inbox table:");
    while (await ch.BasicGetAsync("shipping", true) is { } m)
    {
        using var ins = db.CreateCommand(); ins.CommandText = "INSERT OR IGNORE INTO Processed VALUES ($id)"; ins.Parameters.AddWithValue("$id", m.BasicProperties.MessageId!);
        Console.WriteLine($"  {m.BasicProperties.MessageId} {Encoding.UTF8.GetString(m.Body.Span)}: {(ins.ExecuteNonQuery() == 1 ? "shipped" : "already processed, skipped")}");
    }
    await Clean(ch, "shipping");
}

// ---------------------------------------------------------------- one consumer group, more and more members
static async Task KafkaGroups()
{
    const string topic = "uth-groups"; const int partitions = 6, handleMs = 5;
    using (var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = "localhost:9092" }).Build())
    {
        try { await admin.DeleteTopicsAsync([topic]); await Task.Delay(1000); } catch (DeleteTopicsException) { }
        await admin.CreateTopicsAsync([new TopicSpecification { Name = topic, NumPartitions = partitions, ReplicationFactor = 1 }]);
    }
    using (var p = new ProducerBuilder<Null, string>(new ProducerConfig { BootstrapServers = "localhost:9092", LingerMs = 20 }).SetLogHandler((_, _) => { }).Build())
    {
        for (var i = 0; i < partitions * 2500; i++) { p.Produce(new TopicPartition(topic, i % partitions), new Message<Null, string> { Value = "x" }); }
        p.Flush(TimeSpan.FromSeconds(20));
    }
    var results = await Task.WhenAll(new[] { 1, 2, 3, 6, 8 }.Select(async members =>
    {
        var handled = 0; var owned = new int[members]; var stop = false;
        // every member of one group must share the id
        var group = $"uth-{members}-{Guid.NewGuid():N}";
        var ready = new CountdownEvent(members); var measuring = false;
        var threads = Enumerable.Range(0, members).Select(m => new Thread(() =>
        {
            using var c = new ConsumerBuilder<Null, string>(new ConsumerConfig
            {
                BootstrapServers = "localhost:9092", GroupId = group, AutoOffsetReset = AutoOffsetReset.Earliest,
                PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky, EnableAutoCommit = false,
            }).SetLogHandler((_, _) => { }).Build();
            c.Subscribe(topic); ready.Signal();
            while (!Volatile.Read(ref stop))
            {
                var r = c.Consume(100);
                owned[m] = c.Assignment.Count;
                if (r?.Message is null) { continue; }
                Thread.Sleep(handleMs);
                if (Volatile.Read(ref measuring)) { Interlocked.Increment(ref handled); }
            }
            c.Close();
        })).ToList();
        threads.ForEach(t => t.Start());
        ready.Wait();
        await Task.Delay(9000);                                  // let the group settle: joining takes a few rebalances
        var sw = Stopwatch.StartNew(); Volatile.Write(ref measuring, true);
        await Task.Delay(3000);
        Volatile.Write(ref measuring, false); var rate = handled / sw.Elapsed.TotalSeconds;
        var split = string.Join(",", owned.OrderDescending());
        Volatile.Write(ref stop, true); threads.ForEach(t => t.Join());
        return $"{members} consumer(s), {partitions} partitions: assignment [{split}], idle {owned.Count(o => o == 0)}, {rate:F0} messages/s";
    }));
    foreach (var r in results) { Console.WriteLine(r); }
}

// ---------------------------------------------------------------- helpers
static SqliteConnection Sql(string name) { var c = new SqliteConnection($"Data Source={name};Mode=Memory;Cache=Shared"); c.Open(); return c; }
static void Exec(SqliteConnection c, string sql) { lock (c) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); } }
static long Scalar(SqliteConnection c, string sql) { lock (c) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return (long)cmd.ExecuteScalar()!; } }
static async Task Clean(IChannel ch, params string[] queues) { foreach (var q in queues) { await ch.QueueDeleteAsync(q); } }

namespace Runs.Saga
{
// ---------------------------------------------------------------- an order saga that has to undo a step
public record SubmitOrder(Guid OrderId, string Name, bool CardWorks);
public record ReserveStock(Guid OrderId); public record StockReserved(Guid OrderId);
public record ChargePayment(Guid OrderId, bool CardWorks); public record PaymentCompleted(Guid OrderId); public record PaymentFailed(Guid OrderId, string Reason);
public record ReleaseStock(Guid OrderId); public record StockReleased(Guid OrderId);

public class OrderState : SagaStateMachineInstance { public Guid CorrelationId { get; set; } public string CurrentState { get; set; } = ""; public string Name { get; set; } = ""; public bool CardWorks { get; set; } }

public class OrderSaga : MassTransitStateMachine<OrderState>
{
    public State Reserving { get; private set; } = null!; public State Charging { get; private set; } = null!;
    public State Releasing { get; private set; } = null!; public State Completed { get; private set; } = null!; public State Cancelled { get; private set; } = null!;
    public Event<SubmitOrder> Submitted { get; private set; } = null!; public Event<StockReserved> Reserved { get; private set; } = null!;
    public Event<PaymentCompleted> Paid { get; private set; } = null!; public Event<PaymentFailed> PayFailed { get; private set; } = null!; public Event<StockReleased> Released { get; private set; } = null!;
    public OrderSaga()
    {
        InstanceState(x => x.CurrentState);
        Event(() => Submitted, e => e.CorrelateById(c => c.Message.OrderId)); Event(() => Reserved, e => e.CorrelateById(c => c.Message.OrderId));
        Event(() => Paid, e => e.CorrelateById(c => c.Message.OrderId)); Event(() => PayFailed, e => e.CorrelateById(c => c.Message.OrderId)); Event(() => Released, e => e.CorrelateById(c => c.Message.OrderId));
        Initially(When(Submitted).Then(c => { c.Saga.Name = c.Message.Name; c.Saga.CardWorks = c.Message.CardWorks; SagaRun.Log($"{c.Saga.Name}: saga started, sends ReserveStock"); })
            .Publish(c => new ReserveStock(c.Saga.CorrelationId)).TransitionTo(Reserving));
        During(Reserving, When(Reserved).Then(c => SagaRun.Log($"{c.Saga.Name}: StockReserved, sends ChargePayment")).Publish(c => new ChargePayment(c.Saga.CorrelationId, c.Saga.CardWorks)).TransitionTo(Charging));
        During(Charging,
            When(Paid).Then(c => SagaRun.Log($"{c.Saga.Name}: PaymentCompleted, saga Completed")).TransitionTo(Completed),
            When(PayFailed).Then(c => SagaRun.Log($"{c.Saga.Name}: PaymentFailed ({c.Message.Reason}), sends ReleaseStock")).Publish(c => new ReleaseStock(c.Saga.CorrelationId)).TransitionTo(Releasing));
        During(Releasing, When(Released).Then(c => SagaRun.Log($"{c.Saga.Name}: StockReleased, saga Cancelled")).TransitionTo(Cancelled));
    }
}

public class StockService : IConsumer<ReserveStock>, IConsumer<ReleaseStock>
{
    public static int Stock = 1000;
    public async Task Consume(ConsumeContext<ReserveStock> c) { Stock--; SagaRun.Log($"stock: reserved 1, {Stock} left"); await c.Publish(new StockReserved(c.Message.OrderId)); }
    public async Task Consume(ConsumeContext<ReleaseStock> c) { Stock++; SagaRun.Log($"stock: released 1, {Stock} left"); await c.Publish(new StockReleased(c.Message.OrderId)); }
}

public class PaymentService : IConsumer<ChargePayment>
{
    public async Task Consume(ConsumeContext<ChargePayment> c)
    {
        SagaRun.Log(c.Message.CardWorks ? "payment: card charged" : "payment: card declined");
        if (c.Message.CardWorks) { await c.Publish(new PaymentCompleted(c.Message.OrderId)); } else { await c.Publish(new PaymentFailed(c.Message.OrderId, "card declined")); }
    }
}

public static class SagaRun
{
    private static readonly Stopwatch Sw = new();
    public static void Log(string s) => Console.WriteLine($"{Sw.ElapsedMilliseconds,4} ms  {s}");
    public static async Task Go()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Error));
        services.AddMassTransit(x =>
        {
            x.AddSagaStateMachine<OrderSaga, OrderState>().InMemoryRepository();
            x.AddConsumer<StockService>(); x.AddConsumer<PaymentService>();
            x.UsingInMemory((ctx, cfg) => cfg.ConfigureEndpoints(ctx));
        });
        await using var sp = services.BuildServiceProvider();
        var bus = sp.GetRequiredService<IBusControl>();
        await bus.StartAsync();
        Sw.Start();
        await bus.Publish(new SubmitOrder(Guid.NewGuid(), "order A", true));
        await Task.Delay(1200);
        Console.WriteLine("--");
        await bus.Publish(new SubmitOrder(Guid.NewGuid(), "order B", false));
        await Task.Delay(1200);
        await bus.StopAsync();
    }
}
}
