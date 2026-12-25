using System.Diagnostics;
using Quartz;
using Quartz.Impl;

namespace Background;

/// <summary>A job every 200 ms that takes 500 ms. How many run at the same time?</summary>
public static class Overlap
{
    static int _now, _most, _runs;
    static async Task WorkAsync() { var n = Interlocked.Increment(ref _now); InterlockedMax(ref _most, n); Interlocked.Increment(ref _runs); await Task.Delay(500); Interlocked.Decrement(ref _now); }
    static void InterlockedMax(ref int target, int value) { int c; while (value > (c = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, c) != c) { } }

    public class Usual : IJob { public async ValueTask Execute(IJobExecutionContext c, CancellationToken ct = default) => await WorkAsync(); }
    [DisallowConcurrentExecution] public class OneAtATime : IJob { public async ValueTask Execute(IJobExecutionContext c, CancellationToken ct = default) => await WorkAsync(); }

    public static async Task RunAsync()
    {
        await Measure("System.Threading.Timer", async () => { await using var t = new Timer(_ => _ = WorkAsync(), null, 0, 200); await Task.Delay(4000); });
        await Measure("PeriodicTimer", async () => { using var t = new PeriodicTimer(TimeSpan.FromMilliseconds(200)); var end = Stopwatch.StartNew(); while (end.ElapsedMilliseconds < 4000) { await t.WaitForNextTickAsync(); await WorkAsync(); } });
        await Measure("Quartz", () => QuartzAsync<Usual>());
        await Measure("Quartz, [DisallowConcurrentExecution]", () => QuartzAsync<OneAtATime>());

        static async Task QuartzAsync<T>() where T : IJob
        {
            var b = Host.CreateApplicationBuilder(); b.Logging.ClearProviders();
            b.AddQuartz(q => q.ScheduleJob<T>(t => t.StartNow().WithSimpleSchedule(x => x.WithInterval(TimeSpan.FromMilliseconds(200)).RepeatForever())));
            b.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);
            using var h = b.Build(); await h.StartAsync(); await Task.Delay(4000); await h.StopAsync();
        }
        static async Task Measure(string what, Func<Task> run) { (_now, _most, _runs) = (0, 0, 0); await run(); await Task.Delay(700); Console.WriteLine($"  {what}: {_runs} runs in 4 s, at most {_most} at the same time"); }
    }
}
