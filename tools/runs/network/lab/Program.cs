// Both ends of a line: `lab server …` runs behind it (10.77.0.2), everything else in front of it (10.77.0.1). See ../run.sh.
using System.Diagnostics;
using NetworkLab;

if (args is ["prepare"]) { Certificates.For("api.lab"); Certificates.For("shop.lab"); Certificates.For("evil.lab"); Certificates.For("api.lab", -30, -1, "expired"); Certificates.For("api.lab", 1, 90, "early"); Certificates.For("billing", client: true); Certificates.Short(TimeSpan.FromSeconds(12)); Certificates.WriteLive(); Certificates.WithAddress(); return; }
if (args is ["server", ..]) { await Servers.RunAsync(args[1..]); return; }
if (args is ["shop", ..]) { await Shop.RunAsync(args[1..]); return; }
if (args is ["behind", ..]) { await Behind.RunAsync(args[1..]); return; }
var jobs = new Dictionary<string, Func<string[], Task>>
{
    ["steps"] = Journey.StepsAsync, ["calls"] = Journey.CallsAsync, ["sizes"] = Journey.SizesAsync, ["reuse"] = Journey.ReuseAsync,
    ["move"] = Names.MoveAsync, ["lookups"] = Names.LookupsAsync, ["errors"] = Names.ErrorsAsync,
    ["certificates"] = Tls.ErrorsAsync, ["handshake"] = Tls.HandshakeAsync, ["listener"] = Tls.ListenerAsync, ["renew"] = Tls.RenewAsync, ["fade"] = Tls.FadeAsync, ["midnight"] = Tls.MidnightAsync, ["reader"] = Tls.ReaderAsync,
    ["many"] = Versions.ManyAsync, ["first"] = Versions.FirstAsync, ["line"] = Versions.LineAsync, ["choice"] = Versions.ChoiceAsync, ["loss"] = Versions.LossAsync, ["streams"] = Versions.StreamsAsync,
    ["ports"] = Clients.PortsAsync, ["cookies"] = Clients.CookiesAsync, ["limits"] = Clients.LimitsAsync, ["large"] = Clients.LargeAsync, ["forgotten"] = Clients.ForgottenAsync, ["crowd"] = Clients.CrowdAsync, ["defaults"] = Clients.DefaultsAsync, ["patience"] = Clients.PatienceAsync, ["rush"] = Clients.RushAsync,
    ["caller"] = Behind.CallerAsync, ["gateway"] = Behind.GatewayAsync, ["balance"] = Behind.BalanceAsync, ["idle"] = Behind.IdleAsync, ["company"] = Behind.CompanyAsync, ["customer"] = Behind.CustomerAsync, ["ask"] = Behind.AskAsync,
    ["upgrade"] = Open.UpgradeAsync, ["quiet"] = Open.QuietAsync, ["events"] = Open.EventsAsync, ["cut"] = Open.CutAsync, ["return"] = Open.ReturnAsync, ["deploy"] = Open.DeployAsync,
};
if (args.Length == 0 || !jobs.TryGetValue(args[0], out var job)) { Console.WriteLine("jobs: " + string.Join(", ", jobs.Keys)); return; }
await job(args[1..]);

namespace NetworkLab
{
    static class Tell
    {
        public static double Ms(this Stopwatch w) => w.Elapsed.TotalMilliseconds;
        public static void Line(string text) => Console.WriteLine(text);
    }
}
