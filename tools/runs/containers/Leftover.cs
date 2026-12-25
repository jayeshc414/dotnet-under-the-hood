using System.Diagnostics;
using Testcontainers.Redis;

namespace Containers;

/// <summary>A test run with three containers is killed. Who tidies up?</summary>
public static class Leftover
{
    public static async Task HoldAsync(string[] args)
    {
        foreach (var _ in Enumerable.Range(0, 3)) await new RedisBuilder(Start.RedisImage).WithLabel("uth", "hold").Build().StartAsync();
        Console.WriteLine("ready"); await Task.Delay(Timeout.Infinite);
    }

    static string Docker(params string[] args) { using var p = Process.Start(new ProcessStartInfo("docker", args) { RedirectStandardOutput = true })!; var s = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return s; }
    static int Running() => Docker("ps", "-q", "--filter", "label=uth=hold").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    public static async Task RunAsync()
    {
        foreach (var guarded in new[] { true, false })
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, ["hold"]) { RedirectStandardOutput = true }; if (!guarded) start.Environment["TESTCONTAINERS_RYUK_DISABLED"] = "true";
            using var p = Process.Start(start)!; while (await p.StandardOutput.ReadLineAsync() is { } line && line != "ready") { }
            var before = Running(); p.Kill(); await p.WaitForExitAsync(); var t = Stopwatch.StartNew(); while (Running() > 0 && t.Elapsed.TotalSeconds < 25) await Task.Delay(200);
            Console.WriteLine($"  {(guarded ? "with Ryuk" : "without Ryuk")}: {before} containers, killed, {(Running() == 0 ? $"all gone after {t.Elapsed.TotalSeconds:0.0} s" : $"{Running()} still running after {t.Elapsed.TotalSeconds:0} s")}");
        }
        foreach (var id in Docker("ps", "-aq", "--filter", "label=uth=hold").Split('\n', StringSplitOptions.RemoveEmptyEntries)) Docker("rm", "-f", id);
    }
}
