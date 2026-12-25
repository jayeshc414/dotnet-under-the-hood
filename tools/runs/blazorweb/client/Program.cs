using BlazorWeb.Client;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<IOrders, OrdersOverHttp>();
builder.Services.AddScoped<IRows, RowsOverHttp>();
builder.Services.AddSingleton<Prices>();
builder.Services.AddSingleton<SharedBasket>();
builder.Services.AddScoped<OwnBasket>();
await builder.Build().RunAsync();
