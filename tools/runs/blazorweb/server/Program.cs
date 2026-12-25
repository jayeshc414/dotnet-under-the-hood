// A Blazor Web App with one component in every render mode. run.js publishes it, starts it and looks at it with a browser.
using BlazorWeb;
using BlazorWeb.Client;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
var razor = builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();
var interactive = razor.AddInteractiveServerComponents();
if (builder.Configuration.GetValue<int?>("limit") is { } limit) { interactive.AddHubOptions(o => o.MaximumReceiveMessageSize = limit); }
builder.Services.AddScoped<IOrders, OrdersFromTheDatabase>();
builder.Services.AddScoped<IDatabase, Database>();
builder.Services.AddSingleton<IRows, RowsFromMemory>();
builder.Services.AddSingleton<Prices>();
builder.Services.AddSingleton<SharedBasket>();
builder.Services.AddScoped<OwnBasket>();
// For the runs on memory: pages that lose their connection go at once, not after three minutes.
if (builder.Configuration.GetValue<int?>("retained") is { } retained) { builder.Services.Configure<Microsoft.AspNetCore.Components.Server.CircuitOptions>(o => o.DisconnectedCircuitMaxRetained = retained); }

var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddInteractiveWebAssemblyRenderMode().AddAdditionalAssemblies(typeof(IOrders).Assembly);
app.MapGet("/api/orders", (IOrders orders) => orders.GetAsync());
app.MapGet("/api/rows", (IRows rows, int count) => rows.AllAsync(count));
app.MapGet("/api/rows/page", (IRows rows, int count, string? search, int skip, int take) => rows.PageAsync(count, search ?? "", skip, take));
app.MapGet("/loads", () => Interlocked.Exchange(ref OrdersFromTheDatabase.Loads, 0));
app.MapGet("/log", Log.Take);
app.MapGet("/listeners", (Prices prices, bool? change) => { if (change == true) { prices.Change(); } return prices.Listeners; });
app.MapGet("/memory", () => { for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } return GC.GetTotalMemory(true); });
app.Run();

public class Database : IDatabase { public string Name => "the database of the shop"; }

public class OrdersFromTheDatabase : IOrders
{
    public static int Loads;
    public async Task<Order[]> GetAsync() { Interlocked.Increment(ref Loads); await Task.Delay(150); return [new(7, "Ada", 84), new(8, "Grace", 120), new(9, "Linus", 42)]; }
}

public class RowsFromMemory : IRows
{
    static readonly string[] Names = ["Ada Lovelace", "Grace Hopper", "Linus Pauling", "Alan Turing", "Edith Clarke", "Karen Jones", "Ken Iverson", "Mary Allen"], Cities = ["Berlin", "Pune", "Oslo", "Lyon", "Porto"], States = ["paid", "open", "sent"];
    static readonly OrderRow[] Orders = [.. Enumerable.Range(1, 10_000).Select(n => new OrderRow(100_000 + n, $"{Names[n % 8]} {n % 977}", Cities[n % 5], new DateOnly(2026, 1, 1).AddDays(n % 330), n * 7 % 5000 / 10m, States[n % 3]))];
    public Task<OrderRow[]> AllAsync(int count) => Task.FromResult(Orders[..count]);
    public Task<RowPage> PageAsync(int count, string search, int skip, int take)
    {
        var found = Orders.Take(count).Where(o => o.Customer.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        return Task.FromResult(new RowPage([.. found.Skip(skip).Take(take)], found.Count));
    }
}
