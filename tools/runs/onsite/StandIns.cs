using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

/// <summary>Everybody who can stand between your program and the one it wants to talk to.</summary>
static class StandIns
{
    static readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public static X509Certificate2 Authority(string name)
    {
        var r = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256); r.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return r.CreateSelfSigned(DateTimeOffset.Now.AddYears(-3), DateTimeOffset.Now.AddYears(5));
    }
    public static X509Certificate2 For(string host, X509Certificate2 by, DateTimeOffset? from = null)
    {
        using var own = ECDsa.Create(ECCurve.NamedCurves.nistP256); var r = new CertificateRequest($"CN={host}", own, HashAlgorithmName.SHA256); var names = new SubjectAlternativeNameBuilder(); names.AddDnsName(host); r.CertificateExtensions.Add(names.Build());
        var start = from ?? DateTimeOffset.Now.AddDays(-30); using var signed = r.Create(by, start, start.AddDays(90), RandomNumberGenerator.GetBytes(8));
        return X509CertificateLoader.LoadPkcs12(signed.CopyWithPrivateKey(own).Export(X509ContentType.Pfx), null);
    }

    static void Listen(string ip, int port, Func<TcpClient, Task> with) { var l = new TcpListener(IPAddress.Parse(ip), port); l.Start(); _ = Task.Run(async () => { while (true) { var c = await l.AcceptTcpClientAsync(); _ = Task.Run(async () => { try { using (c) { await with(c); } } catch (Exception e) when (e is IOException or SocketException or System.Security.Authentication.AuthenticationException) { } }); } }); }
    static async Task HeadAsync(Stream s) { var b = new byte[1]; var last = 0; while (last != 0x0D0A0D0A && await s.ReadAsync(b) == 1) { last = (last << 8) | b[0]; } }
    static Task SayAsync(Stream s, string status, string type, string body, string more = "") => s.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\n{more}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}")).AsTask();

    public static void Web(string ip, int port, string status, string type, string body, string more = "") => Listen(ip, port, async c => { var s = c.GetStream(); await HeadAsync(s); await SayAsync(s, status, type, body, more); });
    static readonly List<TcpClient> held = [];
    public static void Silent(string ip, int port) => Listen(ip, port, async c => { lock (held) { held.Add(c); } await Task.Delay(Timeout.Infinite); });   // takes the call, and never says a word
    public static void Greets(string ip, int port, string line) => Listen(ip, port, async c => { await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n")); await Task.Delay(1000); });
    public static void Tls(string ip, int port, X509Certificate2 cert, string body, Func<string>? more = null) => Listen(ip, port, async c => { using var s = new SslStream(c.GetStream()); await s.AuthenticateAsServerAsync(cert); await HeadAsync(s); await SayAsync(s, "200 OK", "application/json", body, more?.Invoke() ?? ""); await s.ShutdownAsync(); });

    /// <summary>A name server that knows some names, and says "no such name" to everything else.</summary>
    public static void Names(string ip, Dictionary<string, string> known)
    {
        var u = new UdpClient(new IPEndPoint(IPAddress.Parse(ip), 53)); _ = Task.Run(async () =>
        {
            while (true)
            {
                var q = await u.ReceiveAsync(); var b = q.Buffer; var i = 12; var name = new List<string>(); while (b[i] > 0) { name.Add(Encoding.ASCII.GetString(b, i + 1, b[i])); i += b[i] + 1; }
                var type = b[i + 2]; var yes = known.TryGetValue(string.Join('.', name), out var to); byte[] a = [.. b[..2], 0x81, (byte)(yes ? 0x80 : 0x83), 0, 1, 0, (byte)(yes && type == 1 ? 1 : 0), 0, 0, 0, 0, .. b[12..(i + 5)]];
                if (yes && type == 1) { a = [.. a, 0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, .. IPAddress.Parse(to!).GetAddressBytes()]; }
                await u.SendAsync(a, q.RemoteEndPoint);
            }
        });
    }
}
