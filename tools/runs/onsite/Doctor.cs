using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

/// <summary>"portal doctor": asks for everything that the program will need, before it needs it, and says what's missing in words for the people who can change it.</summary>
static class Doctor
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    sealed record Need(string What, string Where, Func<CancellationToken, Task<string>> Try);

    /// <summary>What .NET says, in the words of the people who have to do something about it.</summary>
    public static string Say(Exception e, string where, string from) => e switch
    {
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } or SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain } => $"nobody here knows the name. Network team: does {where} have an entry in your DNS?",
        HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError, StatusCode: HttpStatusCode.ProxyAuthenticationRequired } => "the proxy wants to know who we are (407). Network team: an account for this service, or an exception?",
        HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } p => $"the proxy doesn't let us through ({(int?)p.StatusCode}). Network team: please allow {where}",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError, InnerException: AuthenticationException a } => a.Message.Contains("NotTimeValid") ? "the certificate isn't valid at this time. Is the clock of this server right?" : "the certificate is from somebody whom this server doesn't know. Does your proxy open HTTPS? Then we need its root certificate",
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => "the server is there, but nobody listens on that port. Is it running? Is it another port?",
        SocketException { SocketErrorCode: SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.AccessDenied } => $"a firewall refuses it. Network team, please open: from {from} to {where}",
        HttpRequestException { InnerException: SocketException s } => Say(s, where, from),
        OperationCanceledException or TimeoutException => $"no answer within {Limit.TotalSeconds:0} seconds, not even a no. Most likely a firewall. Network team, please open: from {from} to {where}",
        InvalidOperationException x => x.Message,
        _ => $"{e.GetType().Name}: {e.Message}",
    };

    public static async Task Run()
    {
        ThreadPool.SetMinThreads(64, 64); var world = StandIns.Authority("A root that everybody knows"); var house = StandIns.Authority("Wholesaler Inspection CA");
        StandIns.Names("127.0.0.53", new() { ["sql07.corp.example"] = "10.4.2.7", ["soap.corp.example"] = "10.4.2.9", ["login.corp.example"] = "10.4.2.11", ["mail.corp.example"] = "10.4.2.12", ["time.corp.example"] = "10.4.2.13" });
        StandIns.Silent("10.4.2.7", 1433); StandIns.Tls("10.4.2.11", 443, StandIns.For("login.corp.example", house), "{}"); StandIns.Greets("10.4.2.12", 25, "220 mail.corp.example ready"); StandIns.Tls("10.4.2.13", 443, StandIns.For("time.corp.example", world), "{}", () => $"Date: {DateTimeOffset.UtcNow.AddMinutes(7).AddSeconds(12):R}\r\n");
        StandIns.Web("10.4.2.21", 3128, "407 Proxy Authentication Required", "text/html", "<h1>Who are you?</h1>", "Proxy-Authenticate: Negotiate\r\n");
        using var http = Client(world, null); using var outside = Client(world, "http://10.4.2.21:3128"); var state = Directory.CreateTempSubdirectory("portal").FullName;

        Need[] needs =
        [
            new("own folder", state, async stop => { var f = Path.Combine(state, "try"); await File.WriteAllTextAsync(f, "x", stop); File.Delete(f); return $"may write, {new DriveInfo(state).AvailableFreeSpace / 1_000_000_000} GB free"; }),
            new("database", "sql07.corp.example, TCP 1433", stop => Port("sql07.corp.example", 1433, stop)),
            new("order system", "soap.corp.example, TCP 8080", stop => Port("soap.corp.example", 8080, stop)),
            new("prices", "https://prices.example", async stop => { using var r = await outside.GetAsync("https://prices.example/", stop); return $"{(int)r.StatusCode}"; }),
            new("sign-in", "https://login.corp.example", async stop => { using var r = await http.GetAsync("https://login.corp.example/", stop); return $"{(int)r.StatusCode}"; }),
            new("mail", "mail.corp.example, TCP 25", async stop => { using var c = new TcpClient(); await c.ConnectAsync("mail.corp.example", 25, stop); using var r = new StreamReader(c.GetStream()); return (await r.ReadLineAsync(stop))!; }),
            new("printer", "print.corp.example, TCP 9100", stop => Port("print.corp.example", 9100, stop)),
            new("clock", "https://time.corp.example", async stop => { using var r = await http.GetAsync("https://time.corp.example/", stop); var off = r.Headers.Date!.Value - DateTimeOffset.UtcNow; return off.Duration() < TimeSpan.FromSeconds(30) ? "right" : throw new InvalidOperationException($"this server is {off:m\\:ss} minutes behind"); }),
        ];
        var w = Stopwatch.StartNew(); foreach (var n in needs) { await Ask(n); } var oneByOne = w.Elapsed; w.Restart(); var all = await Task.WhenAll(needs.Select(Ask)); var together = w.Elapsed;
        Console.WriteLine($"portal 1.0 as {Environment.UserName}, {DateTime.UtcNow:d MMM yyyy HH:mm} UTC\n"); foreach (var (n, ok, said) in all) { Console.WriteLine($"{(ok ? "  ok   " : "  NO   ")}{n.What,-14}{n.Where}\n       {"",-14}{said}"); }
        Console.WriteLine($"\n{all.Count(a => !a.Ok)} of {all.Length} are missing. Asked one by one: {oneByOne.TotalSeconds:0.0} s, all together: {together.TotalSeconds:0.0} s"); Directory.Delete(state, true); Environment.ExitCode = all.Count(a => !a.Ok);

        static async Task<string> Port(string host, int port, CancellationToken stop) { using var c = new TcpClient(); await c.ConnectAsync(host, port, stop); return "the port is open"; }
        static async Task<(Need, bool Ok, string Said)> Ask(Need n) { using var limit = new CancellationTokenSource(Limit); try { return (n, true, await n.Try(limit.Token)); } catch (Exception e) { return (n, false, Say(e, n.Where, "10.4.0.7")); } }
        static HttpClient Client(X509Certificate2 known, string? proxy) => new(new SocketsHttpHandler { UseProxy = proxy is not null, Proxy = proxy is null ? null : new WebProxy(proxy), SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { known }, RevocationMode = X509RevocationMode.NoCheck } } });
    }
}
