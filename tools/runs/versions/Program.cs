using System.Diagnostics;
using Versions;

// An API that changes, and the clients that don't.
//
//   dotnet publish -c Release -o publish
//   ./publish/versions changes ways cache contract each
//
// "changes" wants Node.js for the page, "contract" and "each" want Docker (they pull tufin/oasdiff).

var jobs = new Dictionary<string, Func<Task>>
{
    ["changes"] = Changes.RunAsync,      // twelve changes, and what an old client notices
    ["ways"] = Ways.RunAsync,            // path, query, header, media type
    ["cache"] = Ways.CacheAsync,         // a version in a header, and a cache that doesn't know
    ["contract"] = Contract.RunAsync,    // compare two descriptions of the API in the pipeline
    ["each"] = Contract.EachAsync,       // the twelve changes again: which of them does that comparison find?
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
