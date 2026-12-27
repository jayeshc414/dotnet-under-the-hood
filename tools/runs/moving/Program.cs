using System.Globalization;

// Moving an order system from 2009 into a new one. Both databases are on an SQL Server in a container, everything in them is made up:
// docker run -d -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Local_Only_9x!" -e MSSQL_PID=EnterpriseDeveloper -p 14330:1433 mcr.microsoft.com/mssql/server:2025-latest
// dotnet run -c Release -- old            (first; makes the old system, about a minute)
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Dictionary<string, Func<Task>> jobs = new()
{
    ["old"] = OldSystem.CreateAsync,
    ["profile"] = Profile.Run,              // what's really in the columns
    ["stops"] = Profile.Stops,              // the other way: begin, stop, repair, begin again
    ["map"] = Mapping.Run,                  // rules from the customer, and what's put aside
    ["twins"] = Twins.Run,                  // the same company twice: which rule finds what?
    ["price"] = Mapping.Price,              // a price for 100 pieces becomes one for a single piece
    ["again"] = Mapping.Again,              // the same ids in each rehearsal?
    ["ways"] = Load.Ways,                   // 20,000 orders in four ways
    ["memory"] = Load.Memory,               // all in a list first, or straight through
    ["copy-list"] = Load.CopyList, ["copy-stream"] = Load.CopyStream,
    ["indexes"] = Load.Indexes,             // before or after?
    ["keys"] = Load.Keys,                   // does a foreign key stop a bulk copy?
    ["crash"] = Crash.Run,                  // the loader is killed: what's left, and what happens at the next start?
    ["copy-one"] = () => Crash.CopyAsync(0), ["copy-portions"] = () => Crash.CopyAsync(50_000), ["mark-together"] = () => Crash.BookmarkAsync(), ["mark-after"] = () => Crash.BookmarkAsync(how: "after"), ["mark-before"] = () => Crash.BookmarkAsync(how: "before"),
    ["twelve"] = Crash.Twelve,              // killed twelve times
    ["sizes"] = Crash.Sizes,                // how big should a portion be?
    ["delta"] = Delta.Run,                  // three more days of work in the old system: who notices them?
    ["checks"] = Checks.Run,                // eight mistakes, seven checks
    ["xor"] = Checks.Xor,                   // one number for the whole table
    ["net"] = Checks.Net,                   // a small difference made of big ones
    ["apart"] = Apart.Run,                  // the same, by status, by year, by who took the order
    ["months"] = Apart.Months,              // the sum is right, and each month is wrong
    ["blocks"] = Apart.Blocks,              // one wrong cent in 1.3 million orders
    ["rehearsals"] = Cutover.Rehearsals,    // three times, with better rules each time
    ["frozen"] = Cutover.Frozen,            // a mail to everybody, or read-only?
    ["back"] = Cutover.Back,                // on Tuesday it has to be the old system again
    ["protocol"] = Cutover.Protocol,        // what the customer signs
};
foreach (var job in args.Length == 0 ? [.. jobs.Keys] : args) { Console.WriteLine($"\n== {job}"); await jobs[job](); }
