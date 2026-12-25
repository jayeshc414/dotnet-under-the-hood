using System.Diagnostics;
using PactNet.Verifier;

namespace Contracts;

/// <summary>Two teams want to rename a field. Who may go to production, and when? The broker knows who runs where, and who has been tested with whom.</summary>
public static class Broker
{
    static readonly Uri At = new("http://127.0.0.1:9292");

    public static async Task RunAsync()
    {
        await DockerAsync("rm", "-f", "uth-broker"); await DockerAsync("run", "-d", "--rm", "--name", "uth-broker", "-p", "9292:9292", "-e", "PACT_BROKER_DATABASE_URL=sqlite:////tmp/pact.sqlite3", "-e", "PACT_BROKER_PORT=9292", "pactfoundation/pact-broker:latest");
        try
        {
            using var h = new HttpClient(new SocketsHttpHandler { UseProxy = false }); var w = Stopwatch.StartNew(); while (true) { try { if ((await h.GetAsync(At)).IsSuccessStatusCode) break; } catch (HttpRequestException) { } if (w.Elapsed.TotalSeconds > 60) throw new TimeoutException("no broker"); await Task.Delay(250); }
            Console.WriteLine($"    the broker answers after {w.Elapsed.TotalSeconds:0.0} s"); await CliAsync("create-environment", "--name", "production", "--production");

            // the first state: both in production, and they fit
            await PublishAsync("shop-1", "stock"); Verify("stock-1", "nothing"); await DeployedAsync("Stock", "stock-1"); await DeployedAsync("Shop", "shop-1");

            // the stock team renames at once
            Verify("stock-2", "stock is renamed"); await AskAsync("Stock", "stock-2");
            // the shop wants to go first, with the new name
            await PublishAsync("shop-2", "available"); Verify("stock-1", "nothing"); Verify("stock-1", "nothing", pending: true); await AskAsync("Shop", "shop-2");
            // the way out: the stock service sends both names
            Verify("stock-3", "both names"); await AskAsync("Stock", "stock-3"); await DeployedAsync("Stock", "stock-3");
            await AskAsync("Shop", "shop-2"); await DeployedAsync("Shop", "shop-2");
            // and now the old name can go
            Verify("stock-4", "stock is renamed"); await AskAsync("Stock", "stock-4"); await DeployedAsync("Stock", "stock-4");
        }
        finally { await DockerAsync("rm", "-f", "uth-broker"); }
    }

    static async Task PublishAsync(string version, string field)
    {
        var folder = Path.GetFullPath($"work/broker-{version}"); await ShopContract.WriteAsync(folder, field: field);
        var (code, text) = await DockerAsync("run", "--rm", "--network", "host", "-e", "PACT_DO_NOT_TRACK=true", "-v", $"{folder}:/pacts", "pactfoundation/pact-cli:latest", "publish", "/pacts", "--broker-base-url", At.ToString(), "--consumer-app-version", version, "--branch", "main");
        Console.WriteLine($"    {version} publishes its contract (needs “{field}”): {(code == 0 ? "ok" : text)}");
    }

    static void Verify(string version, string change, bool pending = false)
    {
        var (app, at) = Stock.StartAsync(change).GetAwaiter().GetResult(); var text = new Changes.Lines(); using var v = new PactVerifier("Stock", new PactVerifierConfig { LogLevel = PactNet.PactLogLevel.None, Outputters = [text] }); string said;
        try
        {
            v.WithHttpEndpoint(at).WithPactBrokerSource(At, o => o.ConsumerVersionSelectors(new ConsumerVersionSelector { MainBranch = true }, new ConsumerVersionSelector { DeployedOrReleased = true }).PublishResults(version, r => r.ProviderBranch("main")).WithPending(pending)).WithProviderStateUrl(new Uri(at, "/provider-states")).Verify(); said = "all contracts are green";
        }
        catch (PactNet.Exceptions.PactVerificationFailedException) { said = "RED: " + string.Join(" / ", Changes.Reasons(text.All)); }
        app.DisposeAsync().AsTask().GetAwaiter().GetResult(); Console.WriteLine($"    {version} ({change}) checks the contracts{(pending ? ", new wishes are only reported" : "")}: {said}");
    }

    static IPactBrokerOptions WithPending(this IPactBrokerOptions o, bool pending) => pending ? o.EnablePending().ProviderBranch("main") : o;

    static async Task DeployedAsync(string who, string version) { await CliAsync("record-deployment", "--pacticipant", who, "--version", version, "--environment", "production"); Console.WriteLine($"    {version} is in production"); }

    static async Task AskAsync(string who, string version)
    {
        var w = Stopwatch.StartNew(); var (code, text) = await CliAsync("can-i-deploy", "--pacticipant", who, "--version", version, "--to-environment", "production");
        Console.WriteLine($"    can-i-deploy {version}? exit code {code} ({w.Elapsed.TotalSeconds:0.0} s)\n{string.Join('\n', text.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("VERIFICATION RESULTS") && !l.Contains("http://")).Select(l => "        " + l))}");
    }

    static Task<(int, string)> CliAsync(params string[] args) => DockerAsync(["run", "--rm", "--network", "host", "pactfoundation/pact-cli:latest", "pact-broker", args[0], "--broker-base-url", At.ToString(), .. args[1..]]);
    static async Task<(int, string)> DockerAsync(params string[] args)
    {
        using var p = Process.Start(new ProcessStartInfo("docker", args) { RedirectStandardOutput = true, RedirectStandardError = true })!; var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); return (p.ExitCode, System.Text.RegularExpressions.Regex.Replace(await o + await e, "\x1b\\[[0-9;]*m", ""));
    }
}
