// A payment provider calls this function after each payment. The settings, the price list, the invoice and the mail come from
// stand-ins in ../run.py that take as long as such services do.
//   START=before   everything at the start, one after the other, and all the work inside the request
//   START=together the same, but everything at the start at the same time
//   START=needed   at the start nothing. The key for the signature when it's needed, and the work goes into a queue
//   START=early    the same, but the key is already on its way while the host is still starting
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var main = DateTime.UtcNow; var mode = Environment.GetEnvironmentVariable("START");
var http = new HttpClient { BaseAddress = new(Environment.GetEnvironmentVariable("SERVICES")!) };
var steps = new List<Step>(); Product[] prices = [];

async Task<T> Do<T>(string name, Func<Task<T>> work) { var t = DateTime.UtcNow; var r = await work(); lock (steps) steps.Add(new(name, t, DateTime.UtcNow)); return r; }

var signature = new Lazy<Task<string>>(async () =>
{
    await Do("sign in", () => http.GetStringAsync("/token"));
    return await Do("secret payment-signature", () => http.GetStringAsync("/secrets/payment-signature"));
});

string[] others = ["mail-password", "invoice-key", "stock-key", "report-key"];
Task Secret(string name) => Do($"secret {name}", () => http.GetStringAsync($"/secrets/{name}"));
async Task Prices() => prices = await Do("price list", async () => JsonSerializer.Deserialize<Product[]>(await http.GetByteArrayAsync("/products"), JsonSerializerOptions.Web)!);

if (mode == "before")
{
    await signature.Value;
    foreach (var name in others) await Secret(name);
    await Prices();
}
if (mode == "together") await Task.WhenAll([signature.Value, Prices(), signature.Value.ContinueWith(_ => Task.WhenAll(others.Select(Secret))).Unwrap()]);
if (mode == "early") _ = signature.Value;                       // start it, but don't wait for it

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();
builder.Services.AddSingleton(http);
builder.Services.AddSingleton(new Start(Process.GetCurrentProcess().StartTime.ToUniversalTime(), main, steps, signature, prices.Length));
var app = builder.Build();
app.Services.GetRequiredService<Start>().Built = DateTime.UtcNow;
app.Run();

record Product(int Id, string Name, decimal Price);
record Step(string Name, DateTime From, DateTime To);
record Start(DateTime Process, DateTime Main, List<Step> Steps, Lazy<Task<string>> Signature, int Prices) { public DateTime Built { get; set; } }

class Payments(Start start, HttpClient http)
{
    [Function("PaymentReceived")]
    public async Task<IActionResult> Received([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "payments")] HttpRequest request)
    {
        var began = DateTime.UtcNow;
        var key = await start.Signature.Value;                  // once for all requests. Then check the signature with it

        if (Environment.GetEnvironmentVariable("START") is "before" or "together")
        {
            await http.PostAsync("/invoice", null);
            await http.PostAsync("/mail", null);
        }
        else await http.PostAsync("/queue", null);              // another function does the rest, in its own time

        return new OkObjectResult(new { start.Process, start.Main, start.Built, start.Steps, start.Prices, began, done = DateTime.UtcNow });
    }
}
