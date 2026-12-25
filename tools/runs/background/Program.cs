using System.Diagnostics;
using Background;

// Work that happens after the answer, or without any question at all.
//
//   dotnet publish -c Release -o publish
//   ./publish/background lost twice throws scoped two times overlap nights          (each job also on its own)
//
// "lost", "twice", "two" and "times" want a SQL Server on localhost,14330 (see tools/runs/schema). Servers are started as processes of their own,
// so that they can be stopped, or killed. The folder "start" compares .NET 9 and .NET 10.

if (args is ["server", ..]) { await Server.RunAsync(args); return; }
if (args is ["bad-order", ..]) { await Server.BadOrderAsync(args); return; }
if (args is ["reminders", ..]) { await Reminders.ServerAsync(args); return; }

var jobs = new Dictionary<string, Func<Task>>
{
    ["lost"] = Lost.RunAsync,              // 100 orders, 100 mails, and the server goes in between
    ["twice"] = Lost.TwiceAsync,           // Hangfire, and a server that is killed right after a mail
    ["throws"] = Throws.RunAsync,          // one exception in a background service
    ["scoped"] = Throws.ScopedAsync,       // fire and forget with something that belongs to the request
    ["two"] = Reminders.RunAsync,          // two servers, one job at three o'clock
    ["times"] = Reminders.TimesAsync,      // a datetime parameter against a datetime2 column
    ["overlap"] = Overlap.RunAsync,        // a job that takes longer than its interval
    ["nights"] = Nights.RunAsync,          // half past two, on the two nights when the clock changes
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
