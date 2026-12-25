// reader cpu <trace>         : the stacks of a trace from `dotnet-trace collect-linux`, one line per stack: count;outermost;…;innermost.
//                              `dotnet-trace convert` can't turn such a trace into the Speedscope format.
// reader roots <gcdump> Type : who holds the objects of this type? The shortest way from a root, and how many objects take the same way.
using System.Text.RegularExpressions;
using Microsoft.Diagnostics.Tracing.Etlx;

if (args[0] == "cpu")
{
    using var log = new TraceLog(TraceLog.CreateFromEventPipeDataFile(args[1])); var stacks = new Dictionary<string, int>();
    foreach (var e in log.Events)
    {
        if (e.EventName != "cpu") { continue; }
        var frames = new List<string>(); for (var s = e.CallStack(); s is not null; s = s.Caller) { var name = s.CodeAddress.FullMethodName; frames.Add(name is { Length: > 0 } ? Parameters().Replace(name, "").Replace("::", ".").Replace(';', ',') : s.CodeAddress.ModuleName + "!?"); }
        frames.Reverse(); var key = string.Join(';', frames); stacks[key] = stacks.GetValueOrDefault(key) + 1;
    }
    foreach (var (key, count) in stacks.OrderByDescending(s => s.Value)) { Console.WriteLine($"{count};{key}"); }
}
#if GCDUMP
if (args[0] == "roots")
{
    var graph = new GCHeapDump(args[1]).MemoryGraph; var node = graph.AllocNodeStorage(); var type = graph.AllocTypeNodeStorage(); string Name(int i) => graph.GetType(graph.GetNode((Graphs.NodeIndex)i, node).TypeIndex, type).Name;
    var from = new int[(int)graph.NodeIndexLimit]; Array.Fill(from, -1); var queue = new Queue<int>(); var root = (int)graph.RootIndex; from[root] = root; queue.Enqueue(root); var next = graph.AllocNodeStorage();
    while (queue.TryDequeue(out var i)) { var n = graph.GetNode((Graphs.NodeIndex)i, next); for (var c = n.GetFirstChildIndex(); c != Graphs.NodeIndex.Invalid; c = n.GetNextChildIndex()) { if (from[(int)c] < 0) { from[(int)c] = i; queue.Enqueue((int)c); } } }
    var ways = new Dictionary<string, int>();
    for (var i = 0; i < from.Length; i++) { if (from[i] < 0 || !Name(i).Contains(args[2])) { continue; } var way = new List<string>(); for (var j = i; ; j = from[j]) { way.Add(Name(j)); if (j == from[j]) { break; } } way.Reverse(); var key = string.Join("\n    -> ", way); ways[key] = ways.GetValueOrDefault(key) + 1; }
    foreach (var (way, count) in ways.OrderByDescending(w => w.Value).Take(3)) { Console.WriteLine($"{count} objects:\n       {way}"); }
}
#endif
partial class Program { [GeneratedRegex(@"\(.*")] private static partial Regex Parameters(); }
