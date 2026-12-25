using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Shop.Client;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Basket>("#app");
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<IOrders, HttpOrders>();
var app = builder.Build();
Fault.Now = await app.Services.GetRequiredService<HttpClient>().GetStringAsync("fault"); // only for the experiment
await app.RunAsync();
