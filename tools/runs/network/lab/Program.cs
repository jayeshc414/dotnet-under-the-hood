// Both ends of a line: `lab server …` runs behind it (10.77.0.2), everything else in front of it (10.77.0.1). See ../run.sh.
using System.Diagnostics;
using NetworkLab;

if (args is ["certificates"]) { Certificates.For("api.lab"); return; }
if (args is ["server", ..]) { await Servers.RunAsync(args[1..]); return; }
var jobs = new Dictionary<string, Func<string[], Task>>
{
    ["steps"] = Journey.StepsAsync, ["calls"] = Journey.CallsAsync, ["sizes"] = Journey.SizesAsync, ["reuse"] = Journey.ReuseAsync,
};
if (args.Length == 0 || !jobs.TryGetValue(args[0], out var job)) { Console.WriteLine("jobs: " + string.Join(", ", jobs.Keys)); return; }
await job(args[1..]);

namespace NetworkLab
{
    static class Tell
    {
        public static double Ms(this Stopwatch w) => w.Elapsed.TotalMilliseconds;
        public static void Line(string text) => Console.WriteLine(text);
    }
}
