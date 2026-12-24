// Follows named objects through two collections and prints a JSON trace: generation after each step, or dead.
using System.Runtime.CompilerServices;
using System.Text.Json;

var trace = new List<object>();
var tracked = new List<(string Name, WeakReference Ref)>();
T Track<T>(string name, T o) where T : class { tracked.Add((name, new WeakReference(o))); return o; }
void Snap(string step)
{
    var gens = tracked.ToDictionary(t => t.Name, t => t.Ref.Target is { } o ? GC.GetGeneration(o) : -1);
    trace.Add(new { step, gens, gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2) });
}

GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
var cache = Track("cache", new Dictionary<int, Line>()); // a long-lived cache
GC.Collect(); GC.Collect(); // make the cache old (gen 2)
Snap("cache made old");

var order = Track("Order", new Order());
order.Lines = Track("List<Line>", new List<Line>());
Fill(order); // a temp string and a buffer that die
Snap("allocated");
GC.Collect(0, GCCollectionMode.Forced, blocking: true);
Snap("gen 0 GC");
var line = Track("new Line", new Line());
cache[1] = line; // an old object now points at a young one
GC.Collect(0, GCCollectionMode.Forced, blocking: true);
Snap("gen 0 GC again");
GC.Collect(1, GCCollectionMode.Forced, blocking: true);
Snap("gen 1 GC");
GC.KeepAlive(order); GC.KeepAlive(cache);
Console.WriteLine(JsonSerializer.Serialize(new { runtime = Environment.Version.ToString(), trace }, new JsonSerializerOptions { WriteIndented = false }));

[MethodImpl(MethodImplOptions.NoInlining)]
void Fill(Order o)
{
    var temp = Track("temp string", string.Concat("order-", o.GetHashCode().ToString()));
    var buffer = Track("byte[] buffer", new byte[512]);
    o.Lines!.Add(Track("Line", new Line()));
    GC.KeepAlive(temp); GC.KeepAlive(buffer);
}
class Order { public List<Line>? Lines; }
class Line { public int Qty = 1; }
