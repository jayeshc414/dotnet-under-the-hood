using System.Diagnostics;
using Owasp;

// A small shop with the mistakes from the OWASP Top 10:2025 in it, and the repair next to each of them.
// Everything runs on this computer: the shop, the visitors and the two package feeds.
//
//   dotnet publish -c Release -o publish
//   ./publish/owasp rows doors fields fetch telling feeds audit sort abuse login stuffing paid log open
//
// "sort" wants a SQL Server on localhost,14330 (see tools/runs/schema).

var jobs = new Dictionary<string, Func<Task>>
{
    ["rows"] = Access.RowsAsync,          // A01: somebody else's invoices
    ["doors"] = Access.DoorsAsync,        // A01: endpoints nobody remembered
    ["fields"] = Access.FieldsAsync,      // A01: one field too many
    ["fetch"] = Fetching.RunAsync,        // A01: the server fetches what you can't
    ["telling"] = Telling.RunAsync,       // A02: what an error page gives away
    ["feeds"] = Packages.FeedsAsync,      // A03: two feeds, one name
    ["audit"] = Packages.AuditAsync,      // A03: known holes in the packages
    ["sort"] = Sorting.RunAsync,          // A05: a column name can't be a parameter
    ["abuse"] = Rules.RunAsync,           // A06: four valid requests
    ["login"] = Login.TimingAsync,        // A07: does this person have an account?
    ["stuffing"] = Login.StuffingAsync,   // A07: one try for each account
    ["paid"] = Paid.RunAsync,             // A08: "order 7 is paid"
    ["log"] = Watching.RunAsync,          // A09: 1,000 refusals, and the log
    ["open"] = Failing.RunAsync,          // A10: the permission service is down
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
