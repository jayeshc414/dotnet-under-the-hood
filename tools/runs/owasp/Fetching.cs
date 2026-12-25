using System.Net;
using System.Net.Sockets;

namespace Owasp;

/// <summary>A01 as well: the shop fetches a picture from an address the user types in, and with it things only the shop can reach.</summary>
public static class Fetching
{
    // A little internet of our own. 203.0.113.x is reserved for examples; the numbers are led to servers on this computer.
    static readonly Dictionary<string, Queue<IPAddress>> Names = [];
    static int _outside, _inside;

    static IPAddress[] Lookup(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return [ip];
        if (host == "localhost") return [IPAddress.Loopback];
        var q = Names[host]; return [q.Count > 1 ? q.Dequeue() : q.Peek()];
    }

    static async ValueTask<Stream> ConnectAsync(IPAddress ip, CancellationToken ct)
    {
        var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        await s.ConnectAsync(new IPEndPoint(IPAddress.Loopback, IsOurs(ip) ? _inside : _outside), ct);
        return new NetworkStream(s, ownsSocket: true);
    }

    static readonly IPNetwork[] Ours = [.. new[] { "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.168.0.0/16", "::1/128", "fc00::/7", "fe80::/10" }.Select(IPNetwork.Parse)];
    static bool IsOurs(IPAddress ip) { if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4(); return Ours.Any(n => n.Contains(ip)); }

    public static async Task RunAsync()
    {
        var (inside, a) = await Shop.StartAsync(_ => { }, app => app.MapGet("/{**any}", () => "the salaries"));
        var (outside, b) = await Shop.StartAsync(_ => { }, app => { app.MapGet("/cat.png", () => "a cat"); app.MapGet("/moved.png", () => Results.Redirect("http://10.0.0.5/reports")); app.MapGet("/{**any}", () => "something else"); });
        (_inside, _outside) = (a.BaseAddress!.Port, b.BaseAddress!.Port);

        (string What, string Url)[] tries =
        [
            ("an honest picture", "http://pictures.example/cat.png"),
            ("localhost", "http://localhost/reports"),
            ("127.0.0.1", "http://127.0.0.1/reports"),
            ("the same as one number", "http://2130706433/reports"),
            ("the same in IPv6", "http://[::ffff:127.0.0.1]/reports"),
            ("an address in the own network", "http://10.0.0.5/reports"),
            ("a name that points inside", "http://inside.example/reports"),
            ("a redirect to the inside", "http://pictures.example/moved.png"),
            ("a name that changes in between", "http://changes.example/reports"),
        ];
        Console.WriteLine($"  what .NET makes of the number: {new Uri("http://2130706433/reports").Host}");
        foreach (var guard in new[] { "no check", "forbidden words", "look the name up first", "check while connecting" })
        {
            var got = new List<string>(); var ok = false;
            foreach (var (what, url) in tries)
            {
                Names["pictures.example"] = new([IPAddress.Parse("203.0.113.10")]);
                Names["inside.example"] = new([IPAddress.Parse("10.0.0.5")]);
                Names["changes.example"] = new([IPAddress.Parse("203.0.113.66"), IPAddress.Parse("10.0.0.5")]);
                try { var text = await FetchAsync(guard, url); if (text == "a cat") ok = true; else if (text == "the salaries") got.Add(what); }
                catch (Exception e) when (e is HttpRequestException or InvalidOperationException) { }
            }
            Console.WriteLine($"  {guard}: the picture {(ok ? "comes" : "is missing")}, {got.Count} of {tries.Length - 1} get inside{(got.Count is > 0 and < 7 ? ": " + string.Join(", ", got) : "")}");
        }
        await inside.DisposeAsync(); await outside.DisposeAsync();
    }

    static async Task<string> FetchAsync(string guard, string url)
    {
        var uri = new Uri(url);
        if (guard == "forbidden words" && (url.Contains("localhost") || url.Contains("127.0.0.1") || url.Contains("//10."))) throw new InvalidOperationException();
        if (guard == "look the name up first" && Lookup(uri.Host).Any(IsOurs)) throw new InvalidOperationException();
        using var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (c, ct) =>
            {
                var ip = Lookup(c.DnsEndPoint.Host)[0];                                     // once, and this very address is used
                if (guard == "check while connecting" && IsOurs(ip)) throw new HttpRequestException("not into our own network");
                return await ConnectAsync(ip, ct);
            },
        });
        return await client.GetStringAsync(uri);
    }
}
