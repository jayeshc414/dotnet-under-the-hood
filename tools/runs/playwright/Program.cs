using System.Diagnostics;
using Browser;
using Microsoft.Playwright;

// What Playwright can do besides clicking and looking.
//
//   dotnet publish -c Release -o publish
//   CHROMIUM=/path/to/chromium ./publish/playwright one click network clock pictures alive trace start retry      (each job also on its own)
//
// Without CHROMIUM it takes the browser that “playwright.ps1 install chromium” has fetched.

if (args.Any(a => a.StartsWith("--applicationName") || a.StartsWith("--contentRoot"))) { Shop.Build(args).Run(); return; }          // WebApplicationFactory starts this program, too

using var playwright = await Playwright.CreateAsync(); Test.Playwright = playwright;
await using var browser = await Test.LaunchAsync(); Test.Browser = browser; Console.WriteLine($"Playwright for .NET {typeof(IPage).Assembly.GetName().Version?.ToString(3)}, Chromium {browser.Version}, {Environment.ProcessorCount} cores");
var jobs = new Dictionary<string, Func<Task>>
{
    ["one"] = One.RunAsync,               // the app and the browser in one test
    ["click"] = Click.RunAsync,           // what happens before a click
    ["network"] = Network.RunAsync,       // 500, no answer, no connection: what does the customer see?
    ["clock"] = Clock.RunAsync,           // thirty minutes in a few milliseconds, and the second clock
    ["pictures"] = Pictures.RunAsync,     // seven faults, three kinds of test
    ["alive"] = Pictures.AliveAsync,      // why two pictures of the same page differ
    ["trace"] = Costs.TraceAsync,         // what a trace costs
    ["start"] = Costs.StartAsync,         // a browser, a context, a page
    ["retry"] = Retry.RunAsync,           // what trying again hides
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys]) { Console.WriteLine($"=== {name}"); var w = Stopwatch.StartNew(); await jobs[name](); Console.WriteLine($"    ({w.Elapsed.TotalSeconds:0} s)"); }

public partial class Program;

public static class Test
{
    public static IPlaywright Playwright = null!; public static IBrowser Browser = null!;
    public static Task<IBrowser> LaunchAsync() => Playwright.Chromium.LaunchAsync(new() { ExecutablePath = Environment.GetEnvironmentVariable("CHROMIUM"), Args = ["--no-sandbox", "--no-proxy-server"] });
    public static double Median(this List<double> l) { l.Sort(); return l[l.Count / 2]; }
}
