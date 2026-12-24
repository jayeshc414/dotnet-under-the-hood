// A small Blazor WebAssembly app that measures itself. Start it with run.js, not by hand.
using BlazorRuns;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
await builder.Build().RunAsync();
