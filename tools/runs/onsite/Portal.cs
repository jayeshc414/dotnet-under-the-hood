using System.Globalization;
using System.Net;
using System.Net.Sockets;

/// <summary>The stand-in for the program that's installed at the customer's.</summary>
static class Portal
{
    /// <summary>What does the program find when it starts? Run it once by hand and once as a service.</summary>
    public static Task WhoAmI()
    {
        static void Say(string what, object? it) => Console.WriteLine($"  {what,-26}{it}");
        static string Var(string name) => Environment.GetEnvironmentVariable(name) ?? "(not there)";
        static string Writes(string folder) { try { var f = Path.Combine(folder, "try.txt"); File.WriteAllText(f, "x"); File.Delete(f); return "yes"; } catch (Exception e) { return $"no: {e.Message}"; } }
        Say("account", Environment.UserName); Say("current folder", Environment.CurrentDirectory); Say("folder of the program", AppContext.BaseDirectory);
        Say("home", Var("HOME")); Say("HTTPS_PROXY", Var("HTTPS_PROXY")); Say("LANG", Var("LANG")); Say("1234.5 is written", 1234.5.ToString("N2", CultureInfo.CurrentCulture));
        Say("reads \"12,5\" as", decimal.Parse("12,5", CultureInfo.CurrentCulture).ToString(CultureInfo.InvariantCulture)); Say("12,5 kg at 8,40", (decimal.Parse("12,5", CultureInfo.CurrentCulture) * decimal.Parse("8,40", CultureInfo.CurrentCulture)).ToString("N2", CultureInfo.InvariantCulture)); Say("may write next to itself", Writes(AppContext.BaseDirectory)); Say("finds appsettings.json", File.Exists("appsettings.json") ? "yes" : "no, looked in " + Environment.CurrentDirectory);
        return Task.CompletedTask;
    }

    public static async Task Serve()
    {
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory }); var c = b.Configuration.GetSection("Portal");
        b.Services.AddSystemd(); b.Services.AddHostedService<NeedsTheDatabase>(); if (c.GetValue<int>("CrashAfter") > 0) { b.Services.AddHostedService<Crashes>(); }
        b.Configuration.AddEnvironmentVariables("PORTAL_"); if (Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY") is { } secrets) { b.Configuration.AddKeyPerFile(secrets); }   // systemd's LoadCredential: one file for each secret
        b.WebHost.UseUrls(c["Url"] ?? "http://127.0.0.1:5080"); var app = b.Build(); app.MapGet("/health", () => "fine"); app.MapGet("/password", (IConfiguration x) => $"{x["Sql:Password"]?.Length ?? 0} characters, from {Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY") ?? "the environment"}"); await app.RunAsync();
    }

    sealed class NeedsTheDatabase(IConfiguration c) : IHostedService
    {
        public async Task StartAsync(CancellationToken stop)
        {
            if (c["Portal:Database"] is { } at) { var p = IPEndPoint.Parse(at); using var s = new Socket(SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync(p, stop); }
            await Task.Delay(TimeSpan.FromSeconds(c.GetValue("Portal:WarmUp", 0.0)), stop);   // fills its cache, for example
        }
        public Task StopAsync(CancellationToken stop) => Task.CompletedTask;
    }
    sealed class Crashes(IConfiguration c) : BackgroundService { protected override async Task ExecuteAsync(CancellationToken stop) { await Task.Delay(TimeSpan.FromSeconds(c.GetValue<int>("Portal:CrashAfter")), stop); if (c.GetValue<bool>("Portal:Honest")) { Environment.ExitCode = 1; } throw new InvalidOperationException("One order without an address"); } }

    public static async Task Listen() { var l = new TcpListener(IPAddress.Any, 1433); l.Start(); while (true) { using var x = await l.AcceptTcpClientAsync(); } }
}
