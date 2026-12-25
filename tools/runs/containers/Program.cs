using System.Diagnostics;
using Containers;

// Tests with real databases: what the stand-ins let through, what starting and cleaning up costs, and what stays behind.
//
//   dotnet publish -c Release -o publish
//   ./publish/containers fakes start port reset parallel leftover reuse          (each job also on its own)
//
// Wants Docker. "fakes", "reset" and "parallel" also want a SQL Server on localhost,14330 (see tools/runs/schema).

if (args is ["hold", ..]) { await Leftover.HoldAsync(args); return; }
var jobs = new Dictionary<string, Func<Task>>
{
    ["fakes"] = Fakes.RunAsync,             // the same mistakes on four databases
    ["start"] = Start.TimesAsync,           // how long until the first query?
    ["port"] = Start.PortAsync,             // “the port is open” isn't “the database answers”
    ["reset"] = Reset.RunAsync,             // clean up between two tests, in six ways
    ["parallel"] = Plans.RunAsync,          // 48 tests, five plans
    ["leftover"] = Leftover.RunAsync,       // the test run is killed: what stays behind?
    ["reuse"] = Start.ReuseAsync,           // the second start of the day
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
