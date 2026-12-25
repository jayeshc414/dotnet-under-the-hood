using System.Diagnostics;
using Contracts;

// Two services, two teams. Who notices when one of them changes something the other one needs?
//
//   dotnet publish -c Release -o publish
//   ./publish/contracts changes exact states times factory messages broker          (each job also on its own)
//
// "changes" also asks oasdiff and "broker" starts a Pact Broker: both want Docker. Pact's own output is long. The lines of this program
// are also in work/result.txt. With PACT_DO_NOT_TRACK=true in the environment, Pact doesn't report to its makers that it was used.

if (args.Any(a => a.StartsWith("--applicationName") || a.StartsWith("--contentRoot")))                                        // WebApplicationFactory starts this program, too
{
    var web = WebApplication.CreateBuilder(args); web.Logging.ClearProviders(); var app = web.Build(); Stock.Map(app, "nothing", states: true, lamps: 12); app.Run(); return;
}
Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1,localhost"); Environment.SetEnvironmentVariable("no_proxy", "127.0.0.1,localhost");
Directory.CreateDirectory("work"); await using var file = new StreamWriter("work/result.txt") { AutoFlush = true }; Console.SetOut(new Both(Console.Out, file));
var jobs = new Dictionary<string, Func<Task>>
{
    ["changes"] = Changes.RunAsync,         // twelve changes in the stock service, five ways to test
    ["exact"] = Details.ExactAsync,         // a contract with fixed values, and one with types
    ["states"] = Details.StatesAsync,       // “product 7 exists”: says who?
    ["times"] = Details.TimesAsync,         // what does it cost?
    ["factory"] = Details.FactoryAsync,     // WebApplicationFactory with a real port
    ["messages"] = Details.MessagesAsync,   // the same for a message in a queue
    ["broker"] = Broker.RunAsync,           // who may go to production, and in which order?
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}

public partial class Program;

sealed class Both(TextWriter a, TextWriter b) : TextWriter
{
    public override System.Text.Encoding Encoding => a.Encoding;
    public override void Write(char c) { a.Write(c); b.Write(c); }
    public override void WriteLine(string? s) { a.WriteLine(s); b.WriteLine(s); }
}
