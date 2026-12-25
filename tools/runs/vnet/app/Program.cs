// Three small programs in one, for ../run.py:
//   ask <host>…             looks a name up and calls it, like any .NET app would
//   server <open|closed>    a stand-in for a database or a storage account: says who has called, or refuses
//   plan                    how many addresses are in a subnet, and what fits
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

switch (args[0])
{
    case "server":
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://0.0.0.0:80");
        var app = b.Build();
        app.Run(async c =>
        {
            var from = c.Connection.RemoteIpAddress?.MapToIPv4();
            if (args[1] == "closed") { c.Response.StatusCode = 403; await c.Response.WriteAsync("Public network access is disabled."); return; }
            await c.Response.WriteAsync($"hello {from}");
        });
        await app.RunAsync();
        break;
    }
    case "ask":
    {
        // the first lookup of a process loads things; it isn't what we want to measure
        try { await Dns.GetHostEntryAsync("localhost"); } catch (SocketException) { }
        foreach (var host in args[1..])
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var t = Stopwatch.GetTimestamp();
            string answer;
            try { var e = await Dns.GetHostEntryAsync(host); answer = $"{string.Join(", ", e.AddressList.Select(a => a.ToString()))} ({e.HostName})"; }
            catch (SocketException e) { answer = $"{e.SocketErrorCode}: {e.Message}"; }
            Console.WriteLine($"  {host}\n    DNS   {Stopwatch.GetElapsedTime(t).TotalMilliseconds,6:F1} ms  {answer}");
            t = Stopwatch.GetTimestamp();
            try
            {
                using var r = await http.GetAsync($"http://{host}/");
                answer = $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { answer = $"{e.GetType().Name}: {e.Message}"; }
            Console.WriteLine($"    call  {Stopwatch.GetElapsedTime(t).TotalMilliseconds,6:F1} ms  {answer}");
        }
        break;
    }
    case "plan":
    {
        Console.WriteLine("  subnet            all  usable  instances of a plan, if scaling up needs twice as many");
        foreach (var bits in new[] { 24, 26, 27, 28, 29 })
        {
            var n = IPNetwork.Parse($"10.0.1.0/{bits}");
            var all = 1 << (32 - n.PrefixLength);
            Console.WriteLine($"  {n,-15} {all,5} {all - 5,7}  {(all - 5) / 2,3}");
        }

        (string Name, IPNetwork Net)[] nets =
        [
            ("shop", IPNetwork.Parse("10.0.0.0/16")), ("stock (also “the first suggestion”)", IPNetwork.Parse("10.0.0.0/16")),
            ("office", IPNetwork.Parse("10.0.128.0/17")), ("payments", IPNetwork.Parse("10.1.0.0/16")),
        ];
        Console.WriteLine("\n  can the shop be connected with …?");
        foreach (var (name, net) in nets[1..])
        {
            var shop = nets[0].Net;
            var overlap = shop.Contains(net.BaseAddress) || net.Contains(shop.BaseAddress);
            Console.WriteLine($"  {name,-38} {net,-15} {(overlap ? "no: the same addresses twice" : "yes")}");
        }

        Console.WriteLine("\n  who gets through? The first rule that fits decides.");
        Rule[] bad =
        [
            new(100, "DenyAll", "*", "*", false), new(200, "AllowHttps", "*", "443", true),
            new(65000, "AllowVnetInBound", "10.0.0.0/16", "*", true), new(65500, "DenyAllInBound", "*", "*", false),
        ];
        Rule[] good =
        [
            new(100, "AllowHttps", "*", "443", true), new(200, "AllowSqlFromApp", "10.0.1.0/26", "1433", true), new(300, "DenySqlFromTheRest", "10.0.0.0/16", "1433", false),
            new(65000, "AllowVnetInBound", "10.0.0.0/16", "*", true), new(65500, "DenyAllInBound", "*", "*", false),
        ];
        (string From, string Port, string What)[] packets =
        [
            ("198.51.100.7", "443", "a customer"), ("198.51.100.7", "22", "somebody tries SSH"), ("10.0.1.9", "1433", "the app asks the database"),
            ("10.0.3.5", "1433", "a test server asks the database"), ("10.0.3.5", "8080", "a test server, another port"),
        ];
        foreach (var (title, rules) in new[] { ("two rules in the wrong order", bad), ("the same, thought through", good) })
        {
            Console.WriteLine($"  {title}");
            foreach (var (from, port, what) in packets)
            {
                var looked = 0;
                var rule = rules.OrderBy(r => r.Priority).First(r => { looked++; return r.Fits(from, port); });
                Console.WriteLine($"    {what,-32} {(rule.Allow ? "in " : "out")}  {rule.Priority,5} {rule.Name}, rule {looked}");
            }
        }
        break;
    }
}

record Rule(int Priority, string Name, string From, string Port, bool Allow)
{
    public bool Fits(string from, string port) => (Port == "*" || Port == port) && (From == "*" || IPNetwork.Parse(From).Contains(IPAddress.Parse(from)));
}
