using System.Diagnostics;
using System.Text.RegularExpressions;

// Version 2 validates the customer's reference on every order: groups of letters and digits with an optional separator.
static partial class RegexRun
{
    const string Slow = @"^([A-Za-z0-9]+[-. ]?)*$";                     // the separator is optional, so a run of letters can be split in 2^n ways
    const string Safe = @"^[A-Za-z0-9]+([-. ][A-Za-z0-9]+)*$";          // every group after the first must start with a separator: one way to match
    [GeneratedRegex(Slow)] private static partial Regex Generated();

    static string Bad(int length) => string.Concat(Enumerable.Range(0, length).Select(i => "INV2026122400018273645546372910"[i % 31])) + "_";

    public static async Task Run()
    {
        for (var i = 1; i <= 400; i++) { Generated().IsMatch(Bad(14)); if (i % 100 == 0) { await Task.Delay(300); } }   // let the JIT finish first, so that only the length changes
        Console.WriteLine($"pattern {Slow}, input: letters and digits, then one underscore");
        foreach (var n in new[] { 16, 18, 20, 22, 24, 25, 26, 27, 28 })                              // the best of three, because a busy machine only ever makes it slower
        {
            Console.WriteLine($"  {n} characters: {Enumerable.Range(0, 3).Min(_ => { var sw = Stopwatch.StartNew(); Generated().IsMatch(Bad(n)); return sw.Elapsed.TotalMilliseconds; }):N1} ms");
        }
        Console.WriteLine($"a valid reference (INV-2026-12-24-0001827): {Time(Generated(), "INV-2026-12-24-0001827"):N4} ms");
        foreach (var (name, regex) in new (string, Regex)[] { ("rewritten " + Safe, new Regex(Safe, RegexOptions.Compiled)), ("RegexOptions.NonBacktracking", new Regex(Slow, RegexOptions.NonBacktracking)) })
        {
            regex.IsMatch(Bad(20)); Console.WriteLine($"{name}: {Time(regex, Bad(28)):N4} ms for 28 characters, {Time(regex, Bad(10_000)):N2} ms for 10,000");
        }
        var limited = new Regex(Slow, RegexOptions.Compiled, TimeSpan.FromMilliseconds(100)); var clock = Stopwatch.StartNew();
        try { limited.IsMatch(Bad(28)); } catch (RegexMatchTimeoutException e) { Console.WriteLine($"matchTimeout 100 ms: {e.GetType().Name} after {clock.ElapsedMilliseconds} ms"); }
        using (var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(RegexRun).Assembly.Location, "regex-default-timeout"]))!) { await p.WaitForExitAsync(); }
        await Timeline();

        static double Time(Regex r, string input) { r.IsMatch(input); var sw = Stopwatch.StartNew(); for (var i = 0; i < 100; i++) { r.IsMatch(input); } return sw.Elapsed.TotalMilliseconds / 100; }
    }

    /// <summary>The generated pattern has no timeout of its own, so the default for the whole app applies.</summary>
    public static void DefaultTimeout()
    {
        AppContext.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromMilliseconds(250)); var clock = Stopwatch.StartNew();
        try { Generated().IsMatch(Bad(28)); Console.WriteLine($"default timeout ignored, {clock.ElapsedMilliseconds} ms"); }
        catch (RegexMatchTimeoutException e) { Console.WriteLine($"REGEX_DEFAULT_MATCH_TIMEOUT 250 ms, for the whole app: {e.GetType().Name} after {clock.ElapsedMilliseconds} ms"); }
    }

    /// <summary>The API, in its own process: 1 in 100 orders carries a pasted reference that the pattern can't match.</summary>
    public static async Task Serve()
    {
        await using var app = await Web.Start(5450, app =>
        {
            app.MapGet("/health", () => "ok");
            app.MapPost("/orders", (string reference) => Generated().IsMatch(reference) ? Results.Ok() : Results.BadRequest());
        });
        await Task.Delay(Timeout.Infinite);
    }

    static async Task Timeline()
    {
        using var server = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(RegexRun).Assembly.Location, "regex-serve"]))!;
        try
        {
            using var http = Web.Client(5450, timeoutMs: 10_000);
            for (var i = 0; i < 50; i++) { try { await http.GetStringAsync("/health"); break; } catch (HttpRequestException) { await Task.Delay(100); } }
            for (var i = 0; i < 300; i++) { await http.PostAsync("/orders?reference=INV-2026-1", null); }
            const int Seconds = 30, PerSecond = 100; var results = new List<(int Second, double Ms, bool Failed)>(); var cpu = new double[Seconds]; var clock = Stopwatch.StartNew(); string stacks = "";
            var sample = Task.Run(async () =>
            {
                var last = server.TotalProcessorTime;
                for (var s = 0; s < Seconds; s++) { await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, (s + 1) * 1000 - clock.Elapsed.TotalMilliseconds))); server.Refresh(); var now = server.TotalProcessorTime; cpu[s] = (now - last).TotalSeconds / Environment.ProcessorCount * 100; last = now; }
            });
            var dump = Task.Run(async () =>
            {
                if (Environment.GetEnvironmentVariable("UTH_STACK") is not { } tool) { return; }
                await Task.Delay(20_000); using var p = Process.Start(new ProcessStartInfo(tool, ["report", "-p", server.Id.ToString()]) { RedirectStandardOutput = true })!; stacks = await p.StandardOutput.ReadToEndAsync();
            });
            await Task.WhenAll(Enumerable.Range(0, Seconds * PerSecond).Select(async i =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, i * 1000.0 / PerSecond - clock.Elapsed.TotalMilliseconds))); var sw = Stopwatch.StartNew(); var failed = false;
                var reference = i >= 1000 && i % 100 == 0 ? Bad(30) : $"INV-2026-{i}";               // from 10 s on, one order in 100
                try { await http.PostAsync("/orders?reference=" + reference, null); } catch (TaskCanceledException) { failed = true; }
                lock (results) { results.Add((i / PerSecond, sw.Elapsed.TotalMilliseconds, failed)); }
            }).Append(sample).Append(dump));
            Console.WriteLine("second cpu% p50 p99 timed-out");
            foreach (var g in results.GroupBy(r => r.Second).OrderBy(g => g.Key)) { var ms = g.Select(r => r.Ms).ToList(); Console.WriteLine($"{g.Key,2} {cpu[g.Key]:F0} {Web.Percentile(ms, 50):F0} {Web.Percentile(ms, 99):F0} {g.Count(r => r.Failed)}"); }
            if (stacks != "")
            {
                var busy = stacks.Split("Thread (").Where(t => t.Contains("RegexRun") || t.Contains("Generated")).ToList();
                Console.WriteLine($"dotnet-stack at 20 s: {busy.Count} threads inside the regex. One of them:");
                foreach (var l in busy.Take(1).SelectMany(t => t.Split('\n').Skip(1)).Where(l => l.Trim() != "").Take(7)) { Console.WriteLine("  " + l.Trim()); }
            }
        }
        finally { server.Kill(); }
    }
}
