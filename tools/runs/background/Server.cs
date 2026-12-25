using System.Net;
using System.Threading.Channels;
using Hangfire;
using Hangfire.SqlServer;

namespace Background;

/// <summary>
/// A shop that takes orders and sends a mail for each: in the request, forgotten, through a queue in memory, or through Hangfire.
/// A mail is a line in a file. It takes 20 ms, and the mail server takes one at a time.
/// </summary>
public static class Server
{
    static string _mails = "";
    static readonly SemaphoreSlim MailServer = new(1);

    public static Task SendAsync(int order) => SendAsync(order, CancellationToken.None);

    static async Task SendAsync(int order, CancellationToken stop)
    {
        await MailServer.WaitAsync(stop);
        try { await Task.Delay(20, stop); File.AppendAllText(_mails, $"{order}\n"); } finally { MailServer.Release(); }
    }

    public static async Task RunAsync(string[] a)
    {
        var (way, port, mails, cs) = (a[1], int.Parse(a[2]), a[3], a[4]); _mails = mails;
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, port));
        var queue = Channel.CreateBounded<int>(1000); b.Services.AddSingleton(queue);
        if (way == "queue, work can be cancelled") b.Services.AddHostedService<GivesUp>();
        if (way.StartsWith("queue, finishes")) b.Services.AddHostedService<Finishes>();
        if (way.EndsWith("1 s to stop")) b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(1));          // 30 s unless you say so
        if (way == "hangfire")
        {
            b.Services.AddHangfire(h => h.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UseSqlServerStorage(cs, new SqlServerStorageOptions { SlidingInvisibilityTimeout = TimeSpan.FromSeconds(4), QueuePollInterval = TimeSpan.Zero }));
            b.Services.AddHangfireServer(o => { o.WorkerCount = 1; o.ServerTimeout = TimeSpan.FromSeconds(8); o.HeartbeatInterval = TimeSpan.FromSeconds(2); });
        }
        var app = b.Build();
        app.MapGet("/ready", () => "ok");
        app.MapPost("/orders/{id:int}", async (int id, HttpContext c) =>
        {
            switch (way)
            {
                case "in the request": await SendAsync(id); break;
                case "forgotten": _ = SendAsync(id); break;
                case "hangfire": c.RequestServices.GetRequiredService<IBackgroundJobClient>().Enqueue(() => SendAsync(id)); break;
                default: await queue.Writer.WriteAsync(id); break;
            }
            return Results.Accepted();
        });
        await app.RunAsync();
    }

    /// <summary>What most examples look like: the token goes everywhere, so the mail that's being sent is broken off, and with it the loop.</summary>
    class GivesUp(Channel<int> queue) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop) { await foreach (var id in queue.Reader.ReadAllAsync(stop)) await SendAsync(id, stop); }
    }

    /// <summary>No new work after the signal, but what's already there is finished.</summary>
    class Finishes(Channel<int> queue) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            using var _ = stop.Register(() => queue.Writer.TryComplete());
            await foreach (var id in queue.Reader.ReadAllAsync(CancellationToken.None)) await SendAsync(id);
        }
    }

    /// <summary>A shop whose background service meets one bad order.</summary>
    public static async Task BadOrderAsync(string[] a)
    {
        var (way, port, mails) = (a[1], int.Parse(a[2]), a[3]); _mails = mails; var queue = Channel.CreateUnbounded<int>();
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.Logging.AddSimpleConsole(o => o.SingleLine = true).SetMinimumLevel(LogLevel.Error); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, port));
        if (way == "ignore") b.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
        b.Services.AddHostedService(_ => new Mails(queue, careful: way == "careful"));
        var app = b.Build(); app.MapGet("/ready", () => "ok"); app.MapPost("/orders/{id:int}", (int id) => { queue.Writer.TryWrite(id); return Results.Accepted(); });
        await app.RunAsync();
    }

    class Mails(Channel<int> queue, bool careful) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            await foreach (var id in queue.Reader.ReadAllAsync(stop))
            {
                if (!careful) { Write(id); continue; }
                try { Write(id); } catch (Exception e) when (e is not OperationCanceledException) { /* log it, put it aside, go on */ }
            }
        }
        static void Write(int id) { if (id == 3) throw new FormatException("order 3 has no address"); File.AppendAllText(_mails, $"{id}\n"); }
    }
}
