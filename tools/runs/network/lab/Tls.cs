using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace NetworkLab;

/// <summary>Behind the lesson "TLS and certificates". The server side is <see cref="ServeAsync"/>: one port for every kind of certificate.</summary>
static class Tls
{
    /// <summary>5100 fine · 5101 expired yesterday · 5102 wrong name · 5103 the one in between is missing · 5104 made by the server itself · 5105 asks for the client's certificate · 5106 valid from tomorrow.</summary>
    public static void Configure(KestrelServerOptions o)
    {
        var chain = new X509Certificate2Collection(Certificates.Between());
        void On(int port, X509Certificate2 cert, bool withChain = true, bool asks = false) => o.ListenAnyIP(port, l => l.UseHttps(h =>
        {
            h.ServerCertificate = cert; if (withChain) { h.ServerCertificateChain = chain; }
            if (asks) { h.ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.RequireCertificate; h.ClientCertificateValidation = (c, _, _) => c.Issuer == Certificates.Between().Subject; }
        }));
        On(5100, Certificates.For("api.lab")); On(5101, Certificates.For("api.lab", -30, -1, "expired")); On(5102, Certificates.For("shop.lab")); On(5103, Certificates.For("api.lab"), withChain: false);
        On(5104, SelfMade()); On(5105, Certificates.For("api.lab"), asks: true); On(5106, Certificates.For("api.lab", 1, 90, "early"));
        On(5108, Certificates.Short(TimeSpan.Zero)); On(5109, Certificates.WithAddress(), withChain: false);
    }

    static async Task<X509Certificate2?> ShownAsync(int port)
    {
        using var tcp = new TcpClient(); await tcp.ConnectAsync("10.77.0.2", port); using var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await tls.AuthenticateAsClientAsync("api.lab"); return tls.RemoteCertificate is { } c ? new X509Certificate2(c) : null;
    }

    /// <summary>The files of the certificate are replaced after five seconds. 5100 has loaded it in code when it started, 5107 has the path in its configuration.</summary>
    public static async Task RenewAsync(string[] args)
    {
        var w = Stopwatch.StartNew(); var last = new Dictionary<int, string>(); var renewed = false;
        while (w.Elapsed < TimeSpan.FromSeconds(args is [var s] ? int.Parse(s) : 20))
        {
            if (!renewed && w.Elapsed > TimeSpan.FromSeconds(5)) { renewed = true; Certificates.WriteLive(); Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  the files are replaced"); }
            foreach (var (port, how) in new[] { (5100, "loaded in code"), (5107, "path in the configuration"), (5110, "path, as a secret in a pod") }) { string id; try { id = (await ShownAsync(port))!.SerialNumber[..6]; } catch (SocketException) { continue; } if (last.GetValueOrDefault(port) != id) { last[port] = id; Tell.Line($"{w.Elapsed.TotalSeconds,5:0.0} s  {how}: certificate {id}"); } }
            await Task.Delay(500);
        }
    }

    /// <summary>A certificate that runs out while two clients are busy: one keeps its connection, the other opens a new one each time.</summary>
    public static async Task MidnightAsync(string[] args)
    {
        using var keeps = new HttpClient(Journey.Handler()); var ends = (await ShownAsync(5108))!.NotAfter.ToUniversalTime(); var last = new Dictionary<string, string>();
        while (DateTime.UtcNow < ends.AddSeconds(12))
        {
            foreach (var name in new[] { "keeps its connection", "a new connection each time" })
            {
                string r; try { if (name[0] == 'k') { r = await keeps.GetStringAsync("https://api.lab:5108/"); } else { using var c = new HttpClient(Journey.Handler()); r = await c.GetStringAsync("https://api.lab:5108/"); } } catch (Exception e) { r = Text(e); }
                if (last.GetValueOrDefault(name) != r) { last[name] = r; Tell.Line($"{(DateTime.UtcNow - ends).TotalSeconds,6:0.0} s  {name}: {r}"); }
            }
            await Task.Delay(500);
        }
        Tell.Line($"{(DateTime.UtcNow - ends).TotalSeconds,6:0.0} s  end");
    }

    /// <summary>A hundred partners, each of which renews its connections now and then. How many still get through after the end of the certificate?</summary>
    public static async Task FadeAsync(string[] args)
    {
        var ends = (await ShownAsync(5108))!.NotAfter.ToUniversalTime(); var random = new Random(1); var good = new int[40]; var last = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        await Task.WhenAll(Enumerable.Range(0, 100).Select(async i =>
        {
            using var c = new HttpClient(Journey.Handler(h => h.PooledConnectionLifetime = TimeSpan.FromSeconds(2 + random.NextDouble() * 22)));
            while (DateTime.UtcNow < ends.AddSeconds(26))
            {
                var slot = (int)Math.Floor(((DateTime.UtcNow - ends).TotalSeconds + 6) / 2); try { await c.GetStringAsync("https://api.lab:5108/"); if (slot is >= 0 and < 40) { Interlocked.Increment(ref good[slot]); } } catch (HttpRequestException e) { last.AddOrUpdate(e.InnerException?.Message ?? e.Message, 1, (_, n) => n + 1); }
                await Task.Delay(500);
            }
        }));
        Tell.Line($"answers in 2 seconds, from 6 s before the end: {string.Join(", ", good.Take(16))}"); foreach (var (text, n) in last) { Tell.Line($"{n}x {text}"); }
    }

    static X509Certificate2 SelfMade()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048); var r = new CertificateRequest("CN=api.lab", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("api.lab"); r.CertificateExtensions.Add(san.Build()); using var c = r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pfx), null);
    }

    /// <summary>What .NET says about each of them.</summary>
    public static async Task ErrorsAsync(string[] args)
    {
        foreach (var (what, port) in new[] { ("fine", 5100), ("expired", 5101), ("valid from tomorrow", 5106), ("another name", 5102), ("one is missing in between", 5103), ("missing, but with address", 5109), ("made by the server itself", 5104), ("asks who you are", 5105) })
        {
            var seen = SslPolicyErrors.None; var chain = "";
            using var client = new HttpClient(Journey.Handler(h => h.SslOptions.RemoteCertificateValidationCallback = (_, _, c, e) => { seen = e; chain = c is null ? "" : string.Join(", ", c.ChainStatus.Select(s => s.Status)); return e == SslPolicyErrors.None; }));
            string result; try { result = await client.GetStringAsync($"https://api.lab:{port}/"); } catch (Exception e) { result = Text(e); }
            using var plain = new HttpClient(Journey.Handler()); string message; try { message = await plain.GetStringAsync($"https://api.lab:{port}/"); } catch (Exception e) { message = Text(e); }
            Tell.Line($"{what,-26} {seen} [{chain}]\n{"",27}{message}"); if (result != message && !message.Contains("RemoteCertificate")) { Tell.Line($"{"",27}(with a callback: {result})"); }
        }
        using (var plain = new HttpClient(Journey.Handler())) { Tell.Line($"the missing certificate was fetched {await plain.GetStringAsync("http://api.lab:5000/fetched")} times"); }
        using var known = new HttpClient(Journey.Handler(h => h.SslOptions.ClientCertificates = [Certificates.For("billing", client: true)])); Tell.Line($"asks who you are, with a certificate for billing: {await known.GetStringAsync("https://api.lab:5105/")}");
    }

    /// <summary>TLS 1.2 against 1.3, and coming back a second time: trips and bytes until the first answer.</summary>
    public static async Task HandshakeAsync(string[] args)
    {
        foreach (var version in new[] { SslProtocols.Tls12, SslProtocols.Tls13 })
        {
            var options = Journey.Handler().SslOptions; options.TargetHost = "api.lab"; options.EnabledSslProtocols = version;
            foreach (var visit in new[] { "warm-up", "first", "again" })
            {
                // NoDelay like HttpClient; without it the question waits until the last packet is confirmed.
                using var tcp = new TcpClient { NoDelay = true }; await tcp.ConnectAsync("10.77.0.2", 5100); await Task.Delay(50); using var counted = new Counted(tcp.GetStream()); using var tls = new SslStream(counted);
                if (visit == "first") { options.TargetHost = "API.lab"; }                                    // another spelling, so nothing is remembered yet
                var w = Stopwatch.StartNew(); await tls.AuthenticateAsClientAsync(options); var agreed = w.Ms(); var (up, down) = (counted.Up, counted.Down);
                await tls.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: api.lab\r\nConnection: close\r\n\r\n")); await tls.ReadAtLeastAsync(new byte[4000], 1); if (visit != "warm-up") { Tell.Line($"{version} {visit,-6}: key agreed after {agreed,4:0} ms, first answer after {w.Ms(),4:0} ms; {up} bytes there, {down} bytes back; {tls.NegotiatedCipherSuite}"); }
                await Task.Delay(100);
            }
        }
    }

    sealed class Counted(Stream inner) : Stream
    {
        public int Up, Down;
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken c = default) { var n = await inner.ReadAsync(b, c); Down += n; return n; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken c = default) { Up += b.Length; return inner.WriteAsync(b, c); }
        public override int Read(byte[] b, int o, int c) { var n = inner.Read(b, o, c); Down += n; return n; }
        public override void Write(byte[] b, int o, int c) { Up += c; inner.Write(b, o, c); }
        public override void Flush() => inner.Flush(); public override Task FlushAsync(CancellationToken c) => inner.FlushAsync(c);
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => 0; set { } }
        public override long Seek(long o, SeekOrigin s) => 0; public override void SetLength(long v) { }
    }

    static string Text(Exception e) => $"{e.GetType().Name}: {e.Message}" + (e.InnerException is { } i ? $" <- {Text(i)}" : "");

    // ---- somebody in between who only reads
    /// <summary>What can be read by somebody who passes the packets on: with HTTP, with TLS 1.2 and with TLS 1.3.</summary>
    public static async Task ReaderAsync(string[] args)
    {
        foreach (var (what, port, version) in new[] { ("HTTP", 5000, SslProtocols.None), ("TLS 1.2", 5100, SslProtocols.Tls12), ("TLS 1.3", 5100, SslProtocols.Tls13) })
        {
            var listener = new TcpListener(IPAddress.Loopback, 5300); listener.Start(); var there = new MemoryStream(); var back = new MemoryStream();
            var work = Task.Run(async () =>
            {
                using var from = await listener.AcceptTcpClientAsync(); using var to = new TcpClient(); await to.ConnectAsync("10.77.0.2", port);
                async Task Pass(Stream a, Stream b, MemoryStream copy) { var buffer = new byte[8000]; int n; try { while ((n = await a.ReadAsync(buffer)) > 0) { copy.Write(buffer, 0, n); await b.WriteAsync(buffer.AsMemory(0, n)); } } catch (IOException) { } }
                await Task.WhenAny(Pass(from.GetStream(), to.GetStream(), there), Pass(to.GetStream(), from.GetStream(), back));
            });
            using (var client = new HttpClient(Journey.Handler(h => { h.SslOptions.EnabledSslProtocols = version; h.ConnectCallback = async (_, c) => { var s = new Socket(SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync("127.0.0.1", 5300, c); return new NetworkStream(s, true); }; })))
            { client.DefaultRequestHeaders.Authorization = new("Bearer", "secret-token-of-ada"); await client.GetStringAsync($"{(version == SslProtocols.None ? "http" : "https")}://api.lab:{port}/"); }
            await work; listener.Stop(); Tell.Line($"{what}: {there.Length} bytes there, {back.Length} back\n   readable there: {Readable(there)}\n   readable back:  {Readable(back)}");
        }
        static string Readable(MemoryStream m) { var all = string.Concat(m.ToArray().Select(b => b is >= 32 and < 127 ? (char)b : '\n')); return string.Join(" | ", all.Split('\n').Where(l => l.Length > 5)); }
    }

    // ---- somebody in between, with a certificate of their own
    /// <summary>A program between client and server that opens every parcel: it only works with clients that accept any certificate.</summary>
    public static async Task ListenerAsync(string[] args)
    {
        var stop = new CancellationTokenSource(); var listener = new TcpListener(IPAddress.Loopback, 5200); listener.Start(); var heard = new List<string>();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var from = await listener.AcceptTcpClientAsync(stop.Token);
                try
                {
                    using var mine = new SslStream(from.GetStream()); await mine.AuthenticateAsServerAsync(SelfMade());
                    using var to = new TcpClient(); await to.ConnectAsync("10.77.0.2", 5100); using var theirs = new SslStream(to.GetStream(), false, (_, _, _, _) => true); await theirs.AuthenticateAsClientAsync("api.lab");
                    var buffer = new byte[8000]; var n = await mine.ReadAsync(buffer); heard.AddRange(Encoding.UTF8.GetString(buffer, 0, n).Split("\r\n").Where(l => l.StartsWith("Authorization") || l.StartsWith("GET"))); await theirs.WriteAsync(buffer.AsMemory(0, n)); n = await theirs.ReadAsync(buffer); await mine.WriteAsync(buffer.AsMemory(0, n));
                }
                catch (Exception e) { heard.Add("nothing: " + e.GetType().Name); }
            }
        });
        foreach (var careless in new[] { true, false })
        {
            heard.Clear(); using var client = new HttpClient(Journey.Handler(h => { h.ConnectCallback = async (_, c) => { var s = new Socket(SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync("127.0.0.1", 5200, c); return new NetworkStream(s, true); }; if (careless) { h.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true; } }));
            client.DefaultRequestHeaders.Authorization = new("Bearer", "secret-token-of-ada"); string got; try { got = await client.GetStringAsync("https://api.lab:5100/"); } catch (Exception e) { got = Text(e); }
            await Task.Delay(100); Tell.Line($"accepts any certificate: {careless}\n   the client gets: {got}\n   the listener hears: {string.Join(" | ", heard)}");
        }
        stop.Cancel();
    }
}
