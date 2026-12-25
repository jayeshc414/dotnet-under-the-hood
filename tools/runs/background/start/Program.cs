using System.Diagnostics;
using System.Net;

// A background service that first loads something for three seconds, without a single await. When does the web server answer?
//   dotnet publish -c Release -f net9.0 -o publish9 && ./publish9/start        (and the same with net10.0)

var time = Stopwatch.StartNew();
var b = WebApplication.CreateBuilder(args);
b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
b.Services.AddHostedService<LoadsFirst>();
var app = b.Build();
app.MapGet("/", () => "ok");
var start = app.StartAsync();
await start; using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
await client.GetStringAsync(app.Urls.First());
Console.WriteLine($"  {Environment.Version}: the first answer after {time.ElapsedMilliseconds:N0} ms");
Environment.Exit(0);

class LoadsFirst : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Thread.Sleep(3000);                     // reads a big file, fills a list, whatever: no await yet
        await Task.Delay(Timeout.Infinite, stop);
    }
}
