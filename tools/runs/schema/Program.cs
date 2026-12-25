// Changing a database while people are using it, and finding out later who changed what.
//
// docker run -d -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Local_Only_9x!" -e MSSQL_PID=EnterpriseDeveloper -p 14330:1433 mcr.microsoft.com/mssql/server:2025-latest
// and for the job "prices" the same once more with MSSQL_PID=StandardDeveloper on port 14331. Both editions are free for development.
using System.Diagnostics;

Dictionary<string, Func<Task>> jobs = new()
{
    ["rename"] = () => Releases.RenameAsync(),       // a column gets a new name while six servers are exchanged one by one
    ["expand"] = () => Releases.ExpandAsync(),       // the same goal in small steps
    ["early"] = () => Releases.EarlyAsync(),         // the rows are filled in too early
    ["trigger"] = () => Releases.EarlyAsync(2),      // only the part of it with the trigger
    ["leftover"] = () => Releases.LeftoverAsync(),   // the old column is still in the way
    ["atonce"] = () => Releases.AtOnceAsync(),       // six servers start and all want to migrate
    ["prices"] = () => Changes.PricesAsync(Db.Enterprise),   // what does which change cost, with five million rows?
    ["prices-standard"] = () => Changes.PricesAsync(Db.Standard),   // the same with the Standard edition
    ["fill"] = () => Changes.FillAsync(),            // a million rows get a value: at once, in portions, in portions by key
    ["catch"] = () => History.CatchAsync(),          // which way of recording notices which change?
    ["asof"] = () => History.AsOfAsync(),            // what was the price at that moment?
    ["deleted"] = () => History.DeletedAsync(),      // who deleted this row?
    ["clash"] = () => History.ClashAsync(),          // the transaction that began earlier comes later
    ["grow"] = () => History.GrowAsync(),            // how big does the history get?
    ["cost"] = () => History.CostAsync(),            // what does recording cost for each change?
    ["forget"] = () => History.ForgetAsync(),        // "please delete everything about me"
};
foreach (var name in args.Length > 0 ? args : [.. jobs.Keys])
{
    Console.WriteLine($"=== {name}"); var clock = Stopwatch.StartNew();
    await jobs[name](); Console.WriteLine($"    ({clock.Elapsed.TotalSeconds:0} s)");
}
