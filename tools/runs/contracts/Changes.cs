using System.Diagnostics;
using System.Net;
using System.Text;
using PactNet.Infrastructure.Outputters;
using PactNet.Verifier;

namespace Contracts;

/// <summary>Thirteen changes in the stock service. Five ways to test, and what the customer really sees.</summary>
public static class Changes
{
    public static readonly string[] All = ["stock is renamed", "another address", "stock may be null", "the price in cents", "200 instead of 404", "a tenant is required", "stock counts the reserved ones", "a new status: preorder", "three seconds slower", "both names", "colour is new", "warehouse is removed", "updated without the time"];

    public static async Task RunAsync()
    {
        var folder = Path.GetFullPath("work"); var pact = await ShopContract.WriteAsync(folder); await using (var old = (await Stock.StartAsync()).App) await File.WriteAllTextAsync($"{folder}/old.json", await Description(old));
        Console.WriteLine($"    {"the change",-32}{"what the customer sees",-46}{"really",-9}{"the mock",-10}{"OpenAPI",-12}{"contract",-10}{"together",-9}");
        int real = 0; var found = new int[4]; var alarm = new int[4]; var good = "Lamp, 49.90 €, 12 in stock | not found | Sofa, 49.90 €, 12 in stock";
        foreach (var change in All)
        {
            // what it really does: the shop and the new stock service, with everything the customers look at
            var (app, at) = await Stock.StartAsync(change); await Fill(at); var page = $"{await Page(at, 7)} | {await Page(at, 999)} | {(await Page(at, 8)).Replace("Lamp", "Sofa")}"; var broken = page != good;
            var mock = await MockAsync(); var together = await Page(at, 7) == "Lamp, 49.90 €, 12 in stock" && await Page(at, 999) == "not found";      // the test knows product 7 and 999
            await File.WriteAllTextAsync($"{folder}/new.json", await Description(app)); var open = await OasdiffAsync(folder); var (contract, why) = Verify(pact, at); await app.DisposeAsync();
            bool[] ok = [mock, open.Count == 0, contract, together]; if (broken) real++; for (var i = 0; i < 4; i++) if (!ok[i]) { if (broken) found[i]++; else alarm[i]++; }
            Console.WriteLine($"    {change,-32}{page.Split(" | ").Zip(good.Split(" | ")).FirstOrDefault(z => z.First != z.Second).First ?? "all fine",-46}{(broken ? "BROKEN" : "fine"),-9}{Say(mock),-10}{Say(open.Count == 0),-12}{Say(contract),-10}{Say(together),-9}");
            foreach (var o in open) Console.WriteLine($"        OpenAPI:  {o}"); foreach (var w in why) Console.WriteLine($"        contract: {w}");
        }
        Console.WriteLine($"    really broken: {real} of {All.Length}. Found by the mock {found[0]}, OpenAPI {found[1]}, the contract {found[2]}, both together {found[3]}. False alarms: {alarm[0]}, {alarm[1]}, {alarm[2]}, {alarm[3]}");
        static string Say(bool green) => green ? "green" : "RED";
    }

    static async Task Fill(Uri at) { using var h = Http(at); foreach (var id in new[] { 7, 8 }) await h.PostAsync($"/fill/{id}", null); }
    static async Task<string> Page(Uri at, int id) { try { return await StockClient.For(at).PageAsync(id); } catch (Exception e) { return $"error page: {(e is TaskCanceledException ? "no answer in time" : e is System.Text.Json.JsonException ? "can't read it" : e.Message.Contains("400") ? "400" : e.Message)}"; } }
    static HttpClient Http(Uri at) => new(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = at };
    static async Task<string> Description(WebApplication app) { using var h = Http(new Uri(app.Urls.First())); var t = await h.GetStringAsync("/openapi/v1.json"); return System.Text.RegularExpressions.Regex.Replace(t, @"http://127\.0\.0\.1:\d+/?", "http://stock/"); }

    /// <summary>The test that nearly every team has: the client against an answer that somebody has typed in once.</summary>
    public static async Task<bool> MockAsync()
    {
        var shop = new StockClient(new HttpClient(new Typed(r => r.RequestUri!.AbsolutePath == "/products/7" ? new(HttpStatusCode.OK) { Content = new StringContent("""{"id":7,"name":"Lamp","stock":12,"price":49.90,"status":"available"}""", Encoding.UTF8, "application/json") } : new(HttpStatusCode.NotFound))) { BaseAddress = new("http://stock") });
        return await shop.PageAsync(7) == "Lamp, 49.90 €, 12 in stock" && await shop.PageAsync(999) == "not found";
    }
    sealed class Typed(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop) => Task.FromResult(answer(r)); }

    /// <summary>The stock service, the real one, against the contract of the shop.</summary>
    public static (bool Ok, string[] Why) Verify(FileInfo pact, Uri at, Action<IPactVerifier>? more = null, bool states = true)
    {
        var text = new Lines(); using var v = new PactVerifier("Stock", new PactVerifierConfig { LogLevel = PactNet.PactLogLevel.None, Outputters = [text] });
        try { var s = v.WithHttpEndpoint(at).WithFileSource(pact); if (states) s = s.WithProviderStateUrl(new Uri(at, "/provider-states")); s.Verify(); return (true, []); }
        catch (PactNet.Exceptions.PactVerificationFailedException) { return (false, Reasons(text.All)); }
    }
    public static string[] Reasons(string all) => [.. all.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, "\x1b\\[[0-9;]*m", "").Trim()).Where(l => l.Contains("->") || l.StartsWith("expected ") || l.StartsWith("Expected ") || l.Contains("Request Failed")).Distinct().Take(3)];
    public sealed class Lines : IOutput { readonly StringBuilder _b = new(); public string All => _b.ToString(); public void WriteLine(string line) => _b.AppendLine(line); }

    static async Task<List<string>> OasdiffAsync(string folder)
    {
        using var p = Process.Start(new ProcessStartInfo("docker", ["run", "--rm", "-v", $"{folder}:/d", "tufin/oasdiff", "breaking", "/d/old.json", "/d/new.json", "--format", "singleline"]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var t = await p.StandardOutput.ReadToEndAsync(); await p.WaitForExitAsync(); return [.. t.Split('\n').Where(l => l.StartsWith("error") || l.StartsWith("warning")).Select(l => l.Replace(" at /d/new.json, in API", "").Trim())];
    }
}
