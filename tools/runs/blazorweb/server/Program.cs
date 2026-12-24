// A Blazor Web App with one component in every render mode. run.js publishes it, starts it and looks at it with a browser.
using BlazorWeb;
using BlazorWeb.Client;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
builder.Services.AddRazorComponents().AddInteractiveServerComponents().AddInteractiveWebAssemblyComponents();
builder.Services.AddScoped<IOrders, OrdersFromTheDatabase>();
builder.Services.AddScoped<IDatabase, Database>();
builder.Services.AddSingleton<Prices>();
builder.Services.Configure<Microsoft.AspNetCore.Components.Server.CircuitOptions>(o => o.DisconnectedCircuitMaxRetained = 0); // for the runs on memory: closed pages go at once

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
