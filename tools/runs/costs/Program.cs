// Where the money goes, worked out from things you can count:
//   dotnet run -c Release -- logs     what one request writes into the log, in six settings
//   dotnet run -c Release -- out      what goes to the customer, plain and compressed
//   dotnet run -c Release -- night    hours a machine runs, and hours a sleeping database is awake
//   dotnet run -c Release -- weekend  one bad message goes round in circles from Friday evening on, and when somebody hears about it
//                                     (wants RabbitMQ on localhost: docker run -d -p 5672:5672 rabbitmq:4-alpine)
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.Buffering;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

// Two prices, only as examples. They differ by region and contract, so look yours up.
const double LogPerGb = 2.30, OutPerGb = 0.087;
const double Month = 30 * 24 * 3600.0, Rate = 10;                                   // ten requests a second, day and night

foreach (var job in args is [] ? ["logs", "out", "night", "weekend"] : args)
{
    Console.WriteLine($"== {job}");
    await (job switch { "logs" => Logs(), "out" => Out(), "night" => Night(), "weekend" => Weekend(), _ => throw new ArgumentException(job) });
    Console.WriteLine();
}

static async Task Logs()
{
    var stock = await Stock();
    Setting[] settings =
    [
        new("Debug everywhere", l => l.SetMinimumLevel(LogLevel.Debug)),
        new("Information everywhere", l => l.SetMinimumLevel(LogLevel.Information)),
        new("as in the project template", l => { l.SetMinimumLevel(LogLevel.Information); l.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); }),
        new("only our own lines", OwnOnly),
        new("one line per request", OwnOnly, OneLine: true),
        new("one line, the rest waits in memory", InMemory, OneLine: true, Buffer: true),
        // “Request finished” is written after the request has given back its buffer. It lands in the one for the whole app, and comes out with somebody else's error
        new("… without “Request finished”", l => { InMemory(l); l.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning); }, OneLine: true, Buffer: true),
    ];
    Console.WriteLine($"  the answer to the customer: {await Size(stock)} bytes");
    Console.WriteLine($"  {"",-36}{"lines",6}{"bytes",8}{"GB a month",12}{"$ a month",11}    100 requests, 2 of them fail");
    foreach (var s in settings)
    {
        await using var shop = await Shop(s, stock);
        using var http = new HttpClient { BaseAddress = new(shop.Urls.First()) };
        for (var i = 0; i < 20; i++) await http.GetAsync("/orders/7");              // first the things that only happen once
        await Task.Delay(200); Sink.Clear();
        for (var i = 0; i < 100; i++) await http.GetAsync("/orders/7");
        await Task.Delay(200);
        var (lines, bytes) = Sink.Count(); var gb = bytes / 100.0 * Rate * Month / 1e9;
        Sink.Clear();
        for (var i = 0; i < 100; i++) using ((await http.GetAsync(i is 30 or 70 ? "/orders/13" : "/orders/7"))) { }
        await Task.Delay(200);
        var (failLines, failBytes) = Sink.Count();
        Console.WriteLine($"  {s.Name,-36}{lines / 100.0,6:0.#}{bytes / 100,8:N0}{gb,12:N0}{gb * LogPerGb,11:N0}    {failLines} lines, {failBytes / 1000.0:N0} kB");
        if (Environment.GetEnvironmentVariable("SHOW") is { } show && s.Name.Contains(show))
            foreach (var g in Sink.Lines.GroupBy(x => { var j = JsonDocument.Parse(x).RootElement; return $"{j.GetProperty("level")} {j.GetProperty("category")} {j.GetProperty("event")}"; }).OrderByDescending(g => g.Count()))
                Console.WriteLine($"      {g.Count(),5} × {g.Key}, {g.Average(x => x.Length):0} bytes");
    }
    await stock.StopAsync(); File.Delete(Path.Combine(Path.GetTempPath(), "uth-costs.db"));

    static void InMemory(ILoggingBuilder l)
    {
        l.SetMinimumLevel(LogLevel.Information);
        l.AddPerIncomingRequestBuffer(o => { foreach (var c in new[] { "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "System.Net.Http" }) o.Rules.Add(new(categoryName: c, logLevel: LogLevel.Information)); });
    }
    static void OwnOnly(ILoggingBuilder l) { l.SetMinimumLevel(LogLevel.Information); l.AddFilter("Microsoft", LogLevel.Warning); l.AddFilter("System", LogLevel.Warning); }
}

static async Task<int> Size(WebApplication stock)
{
    await using var shop = await Shop(new("quiet", l => l.SetMinimumLevel(LogLevel.None)), stock);
    using var http = new HttpClient { BaseAddress = new(shop.Urls.First()) };
    return (await http.GetByteArrayAsync("/orders/7")).Length;
}

// a second service that knows what's in stock
static async Task<WebApplication> Stock()
{
    var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0");
    var app = b.Build();
    app.MapGet("/stock/{id:int}", (int id) => id == 13 ? Results.StatusCode(503) : Results.Json(new { id, left = 12 }));
    await app.StartAsync();
    return app;
}

static async Task<WebApplication> Shop(Setting s, WebApplication stock)
{
    var file = Path.Combine(Path.GetTempPath(), "uth-costs.db"); File.Delete(file);
    var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
    b.WebHost.UseUrls("http://127.0.0.1:0");
    b.Logging.ClearProviders(); b.Logging.AddProvider(new Sink()); s.Levels(b.Logging);
    b.Services.AddDbContext<ShopDb>(o => o.UseSqlite($"Data Source={file};Pooling=False"));
    b.Services.AddHttpClient("stock", c => c.BaseAddress = new(stock.Urls.First()));
    var app = b.Build();
    using (var db = new ShopDb(new DbContextOptionsBuilder<ShopDb>().UseSqlite($"Data Source={file};Pooling=False").Options))      // quietly, that isn't part of a request
    {
        await db.Database.EnsureCreatedAsync();
        foreach (var id in new[] { 7, 13 }) db.Orders.Add(new Order { Id = id, Customer = $"customer-{id}", Lines = [new() { ProductId = id, Quantity = 2, Price = 24.90m }, new() { ProductId = id, Quantity = 1, Price = 9.90m }] });
        await db.SaveChangesAsync();
    }
    app.MapGet("/orders/{id:int}", async (int id, ShopDb db, IHttpClientFactory clients, ILoggerFactory logs, IServiceProvider services) =>
    {
        var log = logs.CreateLogger("Shop.Orders"); var start = Stopwatch.GetTimestamp();
        if (!s.OneLine) log.LogInformation("Order {OrderId} requested", id);
        var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == id);
        var lines = await db.Lines.AsNoTracking().Where(l => l.OrderId == id).ToListAsync();
        if (!s.OneLine) log.LogInformation("Order {OrderId} has {LineCount} lines", id, lines.Count);
        using var answer = await clients.CreateClient("stock").GetAsync($"/stock/{lines[0].ProductId}");
        var ms = Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1);
        if (answer.IsSuccessStatusCode)
        {
            if (s.OneLine) log.LogInformation(new EventId(1, "OrderRead"), "Order {OrderId}: {Status} in {Ms} ms, {LineCount} lines", id, 200, ms, lines.Count);
            else log.LogInformation("Order {OrderId} answered in {Ms} ms", id, ms);
            return Results.Json(new { order.Id, order.Customer, total = lines.Sum(l => l.Quantity * l.Price) });
        }
        log.LogError(new EventId(2, "OrderFailed"), "Order {OrderId}: {Status} in {Ms} ms, the stock service said {StockStatus}", id, 502, ms, (int)answer.StatusCode);
        if (s.Buffer) services.GetRequiredService<PerRequestLogBuffer>().Flush();   // now the story behind it is worth money
        return Results.StatusCode(502);
    });
    await app.StartAsync();
    return app;
}

static async Task Out()
{
    var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0");
    b.Services.AddResponseCompression(o => o.EnableForHttps = true);
    b.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);
    var app = b.Build();
    app.UseResponseCompression();
    var random = new Random(1);
    string[] first = ["Walnut", "Oak", "Copper", "Linen", "Paper", "Slate", "Cork", "Glass"], second = ["lamp", "desk", "notebook", "shelf", "chair", "bottle", "tray", "clock"];
    var products = Enumerable.Range(1, 200).Select(i => new { id = i, name = $"{first[random.Next(8)]} {second[random.Next(8)]}", price = Math.Round(random.Next(500, 20000) / 100m, 2), inStock = random.Next(0, 90), image = $"/images/products/{i:000}.webp", rating = Math.Round(random.NextDouble() * 2 + 3, 1) }).ToArray();
    app.MapGet("/products", () => Results.Json(products));
    app.MapGet("/products/page", () => Results.Json(products.Take(20)));
    await app.StartAsync();
    using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None }) { BaseAddress = new(app.Urls.First()) };
    Console.WriteLine($"  {"",-28}{"bytes",8}{"GB a month",12}{"$ a month",11}");
    foreach (var (title, path, encoding) in new[] { ("200 products, plain", "/products", ""), ("200 products, Brotli", "/products", "br"), ("the first 20, Brotli", "/products/page", "br") })
    {
        using var m = new HttpRequestMessage(HttpMethod.Get, path);
        if (encoding != "") m.Headers.Add("Accept-Encoding", encoding);
        using var r = await http.SendAsync(m);
        Print(title, (await r.Content.ReadAsByteArrayAsync()).Length);
    }
    Print("one photo of 180 kB", 180_000);
    await app.StopAsync();

    static void Print(string title, long bytes)
    {
        var gb = bytes * Rate * Month / 1e9;
        Console.WriteLine($"  {title,-28}{bytes,8:N0}{gb,12:N0}{gb * OutPerGb,11:N0}");
    }
}

static Task Night()
{
    var office = 5 * 11; var all = 7 * 24;
    Console.WriteLine($"  a test server, day and night: {all} hours a week. Weekdays from 7 to 18: {office} hours, {100.0 * office / all:0} %");

    // a database that goes to sleep after 60 minutes in which nobody was connected
    (string, Func<int, bool>)[] days =
    [
        ("people, 9 to 17 o’clock", m => m is >= 540 and < 1020 && m % 7 == 0),
        ("… and a health check every minute", m => true),
        ("… or one every 55 minutes", m => m is >= 540 and < 1020 && m % 7 == 0 || m % 55 == 0),
        ("… or a report at 3 at night", m => m is >= 540 and < 1020 && m % 7 == 0 || m == 180),
    ];
    foreach (var (title, busy) in days)
    {
        int awake = 0, idle = int.MaxValue / 2, wakes = 0;
        for (var day = 0; day < 8; day++)                                           // the first day only sets the scene
            for (var minute = 0; minute < 1440; minute++)
            {
                var sleeping = idle >= 60;
                if (busy(minute)) { if (sleeping && day > 0) wakes++; idle = 0; sleeping = false; } else idle++;
                if (!sleeping && day > 0) awake++;
            }
        Console.WriteLine($"  {title,-36}awake {awake / 7.0 / 60,5:0.0} hours a day, woken up {wakes / 7.0:0.#} times");
    }
    return Task.CompletedTask;
}

static async Task Weekend()
{
    // a message in the wrong format. The program picks it up, fails, writes down why, and puts it back
    using var logs = LoggerFactory.Create(l => l.AddProvider(new Sink()));
    var log = logs.CreateLogger("Shop.Mails"); var tries = 0;
    await using var connection = await new ConnectionFactory { HostName = "localhost" }.CreateConnectionAsync();
    await using var channel = await connection.CreateChannelAsync();
    await channel.QueueDeclareAsync("mails", durable: false, exclusive: true, autoDelete: true);
    await channel.BasicQosAsync(0, 1, false);
    var consumer = new AsyncEventingBasicConsumer(channel);
    consumer.ReceivedAsync += async (_, message) =>
    {
        try { JsonSerializer.Deserialize<Line>(message.Body.Span); }
        catch (JsonException e)
        {
            log.LogError(e, "Message {MessageId} failed, putting it back", message.BasicProperties.MessageId); tries++;
            await channel.BasicNackAsync(message.DeliveryTag, multiple: false, requeue: true);
        }
    };
    await channel.BasicConsumeAsync("mails", autoAck: false, consumer);
    await channel.BasicPublishAsync("", "mails", mandatory: false, new BasicProperties { MessageId = "m-4711" }, Encoding.UTF8.GetBytes("""{ "Id": 7, "OrderId": "seven" }"""));
    await Task.Delay(1000);                                                         // let it warm up
    var (_, before) = Sink.Count(); var first = tries; var start = Stopwatch.GetTimestamp();
    await Task.Delay(5000);
    var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds; var (_, after) = Sink.Count(); var (count, bytes) = (tries - first, after - before);
    await channel.CloseAsync(); Sink.Clear();
    double perHour = bytes / seconds * 3600 / 1e9, dollars = perHour * LogPerGb;
    Console.WriteLine($"  one bad message: {count / seconds:N0} tries a second, {bytes / count:N0} bytes each, {perHour:N1} GB an hour, ${dollars:N0} an hour");

    // costs show up after 24 hours, and the budget is checked once a day, here at 6. Until then, the month has cost $700 of $900
    const double budget = 900, soFar = 700, normal = 1; const int friday18 = 18;
    (string, double, double)[] cases = [("nobody reads the mail before Monday, 9:00", 24, 99), ("a limit of 10 GB a day for the log", 10 / perHour, 99), ("an alert on the amount, stopped after 30 min", 24, 0.5), ("five tries, then it’s put aside", 24, 5 / (count / seconds) / 3600)];
    foreach (var (title, hoursADay, stopAfter) in cases)
    {
        var spent = new List<double> { soFar }; int? mail = null;
        for (var h = friday18; h < 72 + 9; h++)
        {
            var loops = Math.Min(Math.Clamp(hoursADay - (h - friday18) % 24, 0, 1), Math.Clamp(stopAfter - (h - friday18), 0, 1));   // the part of this hour in which it runs
            spent.Add(spent[^1] + normal + loops * dollars);
            if (mail is null && (h + 1) % 24 == 6 && h + 1 - friday18 >= 24 && spent[h + 1 - friday18 - 24] >= budget) mail = h + 1;
        }
        string At(int h) => $"{(new[] { "Friday", "Saturday", "Sunday", "Monday" })[h / 24]} {h % 24}:00";
        Console.WriteLine($"  {title,-42} on Monday at 9: {spent[^1],7:N0}. The mail about the budget came {(mail is { } m ? $"on {At(m)}, at {spent[m - friday18]:N0}" : "not at all")}");
    }
}

record Setting(string Name, Action<ILoggingBuilder> Levels, bool OneLine = false, bool Buffer = false);

class Order { public int Id { get; set; } public string Customer { get; set; } = ""; public List<Line> Lines { get; set; } = []; }
class Line { public int Id { get; set; } public int OrderId { get; set; } public int ProductId { get; set; } public int Quantity { get; set; } public decimal Price { get; set; } }
class ShopDb(DbContextOptions<ShopDb> o) : DbContext(o) { public DbSet<Order> Orders => Set<Order>(); public DbSet<Line> Lines => Set<Line>(); }

// Writes each entry the way a log service gets it: as JSON, with everything that belongs to it
class Sink : ILoggerProvider, ISupportExternalScope
{
    public static readonly ConcurrentQueue<string> Lines = new();
    IExternalScopeProvider scopes = new LoggerExternalScopeProvider();
    public static void Clear() => Lines.Clear();
    public static (int, long) Count() => (Lines.Count, Lines.Sum(l => (long)Encoding.UTF8.GetByteCount(l)));
    public ILogger CreateLogger(string category) => new Entry(category, this);
    public void SetScopeProvider(IExternalScopeProvider p) => scopes = p;
    public void Dispose() { }

    class Entry(string category, Sink sink) : ILogger
    {
        public IDisposable? BeginScope<T>(T state) where T : notnull => sink.scopes.Push(state);
        public bool IsEnabled(LogLevel level) => true;
        public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> format)
        {
            var entry = new Dictionary<string, object?> { ["time"] = DateTime.UtcNow, ["level"] = level.ToString(), ["category"] = category, ["event"] = id.Name ?? id.Id.ToString(), ["message"] = format(state, e), ["service"] = "shop", ["instance"] = "shop-7d9f8b6c5-x2x8p" };
            if (Activity.Current is { } a) { entry["trace"] = a.TraceId.ToHexString(); entry["span"] = a.SpanId.ToHexString(); }
            if (state is IEnumerable<KeyValuePair<string, object?>> facts) foreach (var (k, v) in facts) entry[k == "{OriginalFormat}" ? "template" : k] = v?.ToString();
            sink.scopes.ForEachScope((s, d) => { if (s is IEnumerable<KeyValuePair<string, object?>> more) foreach (var (k, v) in more) if (k != "{OriginalFormat}") d.TryAdd(k, v?.ToString()); }, entry);
            if (e is not null) entry["exception"] = e.ToString();
            Lines.Enqueue(JsonSerializer.Serialize(entry));
        }
    }
}
