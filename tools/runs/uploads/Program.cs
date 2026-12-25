using System.Diagnostics;
using Uploads;

// Big files on their way in and out.
//
//   dotnet publish -c Release -o publish
//   ./publish/uploads ways many limits names open blobs broken export          (each job also on its own)
//
// "blobs" and "broken" want Azurite:  docker run -d -p 10000:10000 mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck
// "open" wants Node.js with Playwright. The server is a process of its own, so that its memory can be read.

if (args is ["server", ..]) { await Server.RunAsync(args); return; }

var jobs = new Dictionary<string, Func<Task>>
{
    ["ways"] = Ways.RunAsync,        // one file of 200 MB, four ways to take it
    ["many"] = Ways.ManyAsync,       // 20 files of 25 MB at the same time
    ["limits"] = Limits.RunAsync,    // which limit answers, and what the client sees
    ["names"] = Names.RunAsync,      // ../../ and other names, and what is really in the file
    ["open"] = Names.OpenAsync,      // a picture with a script in it, opened in a browser
    ["blobs"] = Blobs.RunAsync,      // straight to the storage with a signed address
    ["broken"] = Blobs.BrokenAsync,  // the connection breaks at 90 %
    ["export"] = Export.RunAsync,    // 300,000 rows on their way out
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}");
    var time = Stopwatch.StartNew();
    await jobs[name]();
    Console.WriteLine($"    ({time.Elapsed.TotalSeconds:0} s)");
}
