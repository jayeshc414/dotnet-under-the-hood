using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Tour;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
await builder.Build().RunAsync();

public record Customer(string Name, double X, double Y);
