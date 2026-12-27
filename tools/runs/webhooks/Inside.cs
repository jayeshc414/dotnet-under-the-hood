using System.Net;
using System.Net.Sockets;

/// <summary>The address of a webhook comes from a customer. What if it points into our own network? (127.0.0.2 plays the internet here, 127.0.0.1 is inside.)</summary>
static class Inside
{
    public static async Task Run()
    {
        var reset = 0; var port = 0;
        var (admin, inside) = await Host.Start(a => a.MapPost("/admin/reset", () => { reset++; return "all caches emptied, 3 nodes: 10.0.0.4, 10.0.0.5, 10.0.0.6"; })); await using var _1 = admin; port = inside.Port;
        var (web, outside) = await Host.Start(a => { a.MapPost("/hooks", () => "thanks"); a.MapPost("/moved", () => Results.Redirect($"http://127.0.0.1:{port}/admin/reset", permanent: false, preserveMethod: true)); }, "127.0.0.2"); await using var _2 = web;
        (string, Uri)[] customers = [("a normal one", new(outside, "hooks")), ("points inside", new(inside, "admin/reset")), ("with a name", new($"http://localhost:{port}/admin/reset")), ("goes there and is sent inside", new(outside, "moved"))];

        static bool Ours(IPAddress a) { var b = a.MapToIPv4().GetAddressBytes(); return !a.Equals(IPAddress.Parse("127.0.0.2")) && (IPAddress.IsLoopback(a) || b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)); }
        using var trusting = new HttpClient();
        using var careful = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            // Not the name is checked, but the address that's really called, at the moment of the connection.
            ConnectCallback = async (c, ct) =>
            {
                var all = await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, ct); if (all.Any(Ours)) { throw new HttpRequestException($"{c.DnsEndPoint.Host} is inside our network"); }
                var s = new Socket(SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync(all, c.DnsEndPoint.Port, ct); return new NetworkStream(s, ownsSocket: true);
            },
        });
        foreach (var (name, http) in new[] { ("HttpClient as it is", trusting), ("with a look at the address", careful) })
        {
            Console.WriteLine($"{name}:"); reset = 0;
            foreach (var (who, url) in customers)
            {
                string answer; try { using var r = await http.PostAsync(url, null); answer = $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}"; } catch (HttpRequestException e) { answer = $"refused: {e.Message}"; }
                Console.WriteLine($"  {who,-30} {answer.Replace($"{port}", "8500")}");
            }
            Console.WriteLine($"  our own caches emptied: {reset} times");
        }
    }
}
