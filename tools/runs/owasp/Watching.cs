using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace Owasp;

/// <summary>A09, Security Logging and Alerting Failures: 1,000 refusals. What does the log say?</summary>
public static class Watching
{
    public static async Task RunAsync()
    {
        foreach (var (what, level, own) in new[] { ("the template's settings", LogLevel.Warning, false), ("Microsoft.AspNetCore on Information", LogLevel.Information, false), ("the template's settings, and one line for each refusal", LogLevel.Warning, true) })
        {
            var lines = new Lines(); var refusals = new Refusals();
            using var metrics = new MeterListener(); var counted = new ConcurrentDictionary<string, long>();
            metrics.InstrumentPublished = (i, l) => { if (i.Name == "aspnetcore.authorization.attempts") l.EnableMeasurementEvents(i); };
            metrics.SetMeasurementEventCallback<long>((_, v, tags, _) => { var key = ""; foreach (var t in tags) if (t.Key.EndsWith("result")) key = $"{t.Value}"; counted.AddOrUpdate(key, v, (_, x) => x + v); });
            metrics.Start();
            var (app, client) = await Shop.StartAsync(b => { b.Services.AddAuthentication("cookies").AddCookie("cookies"); if (own) b.Services.AddSingleton<IAuthorizationMiddlewareResultHandler>(refusals); }, app =>
            {
                app.MapPost("/sign-in", (HttpContext c) => c.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "nora")], "password"))));       // a real cookie this time
                app.MapGet("/admin/users/{id:int}", (int id) => new { id }).RequireAuthorization("admin");
            }, log: l => { l.SetMinimumLevel(LogLevel.Information); l.AddFilter("Microsoft.AspNetCore", level); l.AddProvider(lines); });
            using (var s = await client.PostAsync("/sign-in", null)) s.EnsureSuccessStatusCode();
            lines.All.Clear();
            var t = Stopwatch.StartNew(); var codes = new Dictionary<int, int>();
            for (var i = 0; i < 1000; i++) { using var r = await client.GetAsync($"/admin/users/{i}"); codes[(int)r.StatusCode] = codes.GetValueOrDefault((int)r.StatusCode) + 1; }
            Console.WriteLine($"  {what}: {string.Join(", ", codes.Select(c => $"{c.Value} x {c.Key}"))} in {t.Elapsed.TotalSeconds:0.0} s; {lines.All.Count:N0} lines in the log; the counter aspnetcore.authorization.attempts: {string.Join(", ", counted.Select(c => $"{c.Key} {c.Value:N0}"))}{(own ? $"; the alarm rang after {refusals.AlarmAfter} refusals" : "")}");
            foreach (var x in lines.All.Take(own ? 1 : 6)) Console.WriteLine($"    {x}");
            await app.DisposeAsync();
        }
        // a name with a line break in it, once as text and once as JSON
        const string name = "nora\ninfo: Shop.Payments[0]\n      Order 7 has been paid";
        foreach (var (what, formatter) in new[] { ("as text", ConsoleFormatterNames.Simple), ("as JSON", ConsoleFormatterNames.Json) })
        {
            using var sp = new ServiceCollection().AddLogging(l => { l.AddConsole(); l.AddSimpleConsole(); l.AddJsonConsole(); }).BuildServiceProvider();
            var w = new StringWriter(); var f = sp.GetServices<ConsoleFormatter>().First(x => x.Name == formatter);
            f.Write(new LogEntry<string>(LogLevel.Warning, "Shop.Login", 0, $"Sign-in failed for {name}", null, (s, _) => s), null, w);
            Console.WriteLine($"  a made-up user name, {what}: {w.ToString().TrimEnd().Split('\n').Length} lines\n    {w.ToString().TrimEnd().Replace("\n", "\n    ")}");
        }
    }

    /// <summary>One place that hears of every refusal.</summary>
    class Refusals : IAuthorizationMiddlewareResultHandler
    {
        readonly AuthorizationMiddlewareResultHandler _usual = new(); readonly ConcurrentDictionary<string, int> _count = []; public int AlarmAfter;

        public async Task HandleAsync(RequestDelegate next, HttpContext c, AuthorizationPolicy policy, PolicyAuthorizationResult result)
        {
            if (result.Forbidden)
            {
                var who = c.User.FindFirstValue(ClaimTypes.Name)!; var n = _count.AddOrUpdate(who, 1, (_, x) => x + 1);
                c.RequestServices.GetRequiredService<ILogger<Refusals>>().LogWarning("Refused: {User} wanted {Method} {Path} from {Address}", who, c.Request.Method, c.Request.Path, c.Connection.RemoteIpAddress);
                if (n == 20) AlarmAfter = n;
            }
            await _usual.HandleAsync(next, c, policy, result);
        }
    }

    class Lines : ILoggerProvider
    {
        public readonly ConcurrentQueue<string> All = [];
        public ILogger CreateLogger(string category) => new One(category, All);
        public void Dispose() { }
        class One(string category, ConcurrentQueue<string> all) : ILogger
        {
            public IDisposable? BeginScope<T>(T state) where T : notnull => null;
            public bool IsEnabled(LogLevel level) => true;
            public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> text) => all.Enqueue($"{level}: {category}: {text(state, e).Replace("\r", "").Replace("\n", " / ")}");
        }
    }
}
