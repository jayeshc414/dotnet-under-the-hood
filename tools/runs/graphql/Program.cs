using System.Diagnostics;
using Graph;

// One endpoint, and the client says what it wants.
//
//   dotnet publish -c Release -o publish
//   ./publish/graphql page loaders status cost door cache schema          (each job also on its own)
//
// Wants a SQL Server on localhost,14330 (see tools/runs/schema).

var jobs = new Dictionary<string, Func<Task>>
{
    ["page"] = Jobs.PageAsync,          // one page: REST, a made-to-measure endpoint, GraphQL
    ["loaders"] = Jobs.LoadersAsync,    // how many SQL commands is a query?
    ["status"] = Jobs.StatusAsync,      // errors, and the status code that comes with them
    ["cost"] = Jobs.CostAsync,          // a short query with a long answer
    ["door"] = Jobs.DoorAsync,          // the same orders, reached another way
    ["cache"] = Jobs.CacheAsync,        // the same question 100 times
    ["schema"] = Jobs.SchemaAsync,      // what becomes of the C# code, who may read it, and how the fields are filled
};
await Shop.FillAsync();
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
