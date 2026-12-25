using System.Diagnostics;
using System.Net;

namespace Background;

/// <summary>A background service meets one bad order. What happens to it, and to the rest of the app?</summary>
public static class Throws
{
    public static async Task RunAsync()
    {
        var port = 18500;
        foreach (var way in new[] { "as it comes", "ignore", "careful" })
        {
            port++; var mails = Path.Combine(Path.GetTempPath(), $"uth-mails-{port}.txt"); File.WriteAllText(mails, "");
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["bad-order", way, port.ToString(), mails]) { RedirectStandardOutput = true })!; var log = p.StandardOutput.ReadToEndAsync();
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            await Lost.ReadyAsync(client); var answers = new List<string>();
            for (var id = 1; id <= 20; id++) { try { using var r = await client.PostAsync($"/orders/{id}", null); answers.Add(((int)r.StatusCode).ToString()); } catch (HttpRequestException) { answers.Add("nobody there"); } await Task.Delay(100); }
            var gone = p.HasExited; if (!gone) p.Kill(); await p.WaitForExitAsync();
            Console.WriteLine($"  {way}: 20 orders, {string.Join(", ", answers.GroupBy(x => x).Select(g => $"{g.Count()} x {g.Key}"))}; mails sent {File.ReadAllLines(mails).Length}{(gone ? $"; the process has ended, exit code {p.ExitCode}" : "; the process is still there")}");
            foreach (var l in (await log).Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(2)) Console.WriteLine($"    {l[..Math.Min(l.Length, 330)]}");
            File.Delete(mails);
        }
    }

    class Basket : IDisposable { bool _gone; public string Read() => _gone ? throw new ObjectDisposedException(nameof(Basket)) : "3 things"; public void Dispose() => _gone = true; }

    /// <summary>The service belongs to the request. When the task gets round to it, the request is over.</summary>
    public static async Task ScopedAsync()
    {
        int ok = 0, failed = 0, heard = 0; var log = new Lines(); TaskScheduler.UnobservedTaskException += (_, e) => { heard += e.Exception.InnerExceptions.Count; };
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.Logging.AddProvider(log); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0)); b.Services.AddScoped<Basket>();
        var app = b.Build();
        app.MapPost("/orders", (Basket basket) => { _ = Task.Run(async () => { await Task.Delay(50); try { basket.Read(); Interlocked.Increment(ref ok); } catch { Interlocked.Increment(ref failed); throw; } }); return Results.Accepted(); });
        await app.StartAsync(); using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.First()) };
        var accepted = 0; for (var i = 0; i < 100; i++) { using var r = await client.PostAsync("/orders", null); if (r.IsSuccessStatusCode) accepted++; }
        await Task.Delay(300); var lines = log.All.Count(l => l.Contains("ObjectDisposed")); GC.Collect(); GC.WaitForPendingFinalizers();
        Console.WriteLine($"  {accepted} x 202, {ok} tasks finished, {failed} failed with ObjectDisposedException; lines about it in the log: {lines}; TaskScheduler.UnobservedTaskException, after a garbage collection: {heard}");
        await app.DisposeAsync();
    }
}

public class Lines : ILoggerProvider
{
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> All = [];
    public ILogger CreateLogger(string category) => new One(category, All);
    public void Dispose() { }
    class One(string category, System.Collections.Concurrent.ConcurrentQueue<string> all) : ILogger
    {
        public IDisposable? BeginScope<T>(T state) where T : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> text) => all.Enqueue($"{level}: {category}: {text(state, e).Replace("\n", " ")}{(e is null ? "" : " / " + e.GetType().Name + ": " + e.Message)}");
    }
}
