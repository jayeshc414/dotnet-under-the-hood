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
