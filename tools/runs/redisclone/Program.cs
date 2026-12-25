// Runs behind the module "How I built Redis in .NET". Every job uses the real code of redis-clone-dotnet:
// the parser and the skip list directly, everything else over TCP against the published server.
var jobs = new Dictionary<string, Func<Task>>
{
    ["cuts"] = Parsing.Cuts, ["garbage"] = Parsing.Garbage, ["stale"] = Parsing.Stale, ["split"] = Parsing.Split, ["trickle"] = Parsing.Trickle, ["pipeline"] = Parsing.Pipeline,
    ["picture"] = Skipping.Picture, ["heights"] = Skipping.Heights, ["rank"] = Skipping.Rank, ["insert"] = Skipping.Insert, ["nudge"] = Skipping.Nudge,
    ["log"] = Persisting.Log, ["fsync"] = Persisting.Fsync, ["kill"] = Persisting.Kill, ["pause"] = Persisting.Pause, ["rewrite"] = Persisting.Rewrite, ["torn"] = Persisting.Torn,
    ["park"] = Blocking.Park, ["poll"] = Blocking.Poll, ["order"] = Blocking.Order, ["race"] = Blocking.Race, ["lost"] = Blocking.Lost,
};
foreach (var name in args.Length == 0 ? jobs.Keys.ToArray() : args)
{
    Console.WriteLine($"## {name}");
    await jobs[name]();
    Console.WriteLine();
}
