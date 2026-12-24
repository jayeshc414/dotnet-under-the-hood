// The C# side of the frontend lessons: dotnet run -c Release -- await|whenall|longid|closures|delegate|dates
// and dotnet run -c Release -- openapi [strict] [renamed], which prints the OpenAPI document of a small API.
using System.Text.Json;
using System.Text.Json.Serialization;

if (args is ["openapi", .. var options]) { await OpenApi(options); return; }

var jobs = new Dictionary<string, Func<Task>> { ["await"] = Await, ["whenall"] = WhenAll, ["longid"] = LongId, ["closures"] = Closures, ["delegate"] = Delegates, ["dates"] = Dates };
foreach (var job in args.Length > 0 ? args : [.. jobs.Keys]) { Console.WriteLine($"== {job}"); await jobs[job](); }

// The same program as `awaits` in tools/runs/browser/eventloop.js.
static async Task Await()
{
    var log = new List<string>();
    var cache = new Dictionary<string, int> { ["price"] = 84 };
    async Task<int> GetPrice() => cache["price"];
    async Task Show() { log.Add("Show starts"); var p = await GetPrice(); log.Add($"price {p}"); }
    var shown = Show();
    log.Add("after the call");
    await shown;
    Console.WriteLine("C#: " + string.Join(" > ", log));

    log.Clear();
    async Task ShowLater() { log.Add("Show starts"); await Task.Yield(); log.Add($"price {await GetPrice()}"); }
    shown = ShowLater();
    log.Add("after the call");
    await shown;
    Console.WriteLine("C# with Task.Yield(): " + string.Join(" > ", log));
}

// The same three calls as `fail` in tools/runs/browser/eventloop.js.
static async Task WhenAll()
{
    static async Task<int> After(int milliseconds, bool ok) { await Task.Delay(milliseconds); return ok ? milliseconds : throw new InvalidOperationException($"failed after {milliseconds} ms"); }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    try { await Task.WhenAll(After(200, true), After(300, true), After(100, false)); }
    catch (InvalidOperationException e) { Console.WriteLine($"Task.WhenAll: \"{e.Message}\" caught after {clock.ElapsedMilliseconds} ms"); }
}

static Task LongId()
{
    var order = new Order(9007199254740993, 84.10m);
    var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    Console.WriteLine("as usual:            " + JsonSerializer.Serialize(order, web));
    var safe = new JsonSerializerOptions(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString };
    Console.WriteLine("all numbers as text: " + JsonSerializer.Serialize(order, safe));
    Console.WriteLine("only the id as text: " + JsonSerializer.Serialize(new SafeOrder(order.Id, order.Total), web));
    Console.WriteLine("read back:           " + JsonSerializer.Deserialize<SafeOrder>("""{"id":"9007199254740993","total":84.10}""", web));
    Console.WriteLine($"0.1 + 0.2 as double {0.1 + 0.2}, as decimal {0.1m + 0.2m}");
    return Task.CompletedTask;
}

static Task Closures()
{
    var actions = new List<Func<int>>();
    for (var i = 0; i < 3; i++) { actions.Add(() => i); }
    Console.WriteLine("for:     " + string.Join(", ", actions.Select(a => a())));
    actions.Clear();
    foreach (var i in Enumerable.Range(0, 3)) { actions.Add(() => i); }
    Console.WriteLine("foreach: " + string.Join(", ", actions.Select(a => a())));
    return Task.CompletedTask;
}

static Task Delegates()
{
    var cart = new Cart();
    Func<int> add = cart.Add;
    add(); add();
    Console.WriteLine($"called twice through the delegate: the cart has {cart.Items}; add.Target is the cart: {ReferenceEquals(add.Target, cart)}");
    return Task.CompletedTask;
}

static Task Dates()
{
    var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    Console.WriteLine("DateOnly:       " + JsonSerializer.Serialize(new DateOnly(2026, 12, 24), web));
    Console.WriteLine("DateTime:       " + JsonSerializer.Serialize(new DateTime(2026, 12, 24), web));
    Console.WriteLine("DateTimeOffset: " + JsonSerializer.Serialize(new DateTimeOffset(2026, 12, 24, 18, 30, 0, TimeSpan.FromHours(5.5)), web));
    Console.WriteLine("2026-12-23T18:30:00.000Z as a DateOnly of its UTC date: " + DateOnly.FromDateTime(DateTimeOffset.Parse("2026-12-23T18:30:00.000Z", System.Globalization.CultureInfo.InvariantCulture).UtcDateTime).ToString("yyyy-MM-dd"));
    return Task.CompletedTask;
}

// An API that describes itself. tools/runs/typescript turns the document into types.
static async Task OpenApi(string[] options)
{
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddOpenApi();
    if (options.Contains("strict")) { builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict); }
    await using var app = builder.Build();
    app.MapOpenApi();
    if (options.Contains("renamed")) { app.MapGet("/orders/{id}", (string id) => new After.Order(id, 84.10m, null)); }
    else { app.MapGet("/orders/{id}", (string id) => new Before.Order(id, 84.10m, null)); }
    await app.StartAsync();
    using var http = new HttpClient();
    Console.WriteLine(await http.GetStringAsync(app.Urls.First() + "/openapi/v1.json"));
}

internal static class Before { public sealed record Order(string Id, decimal Total, DateOnly? Delivery); }
internal static class After { public sealed record Order(string Id, decimal Amount, DateOnly? Delivery); }
internal sealed record Order(long Id, decimal Total);
internal sealed record SafeOrder([property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long Id, decimal Total);
internal sealed class Cart { public int Items; public int Add() => ++Items; }
