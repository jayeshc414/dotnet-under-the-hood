using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PactNet;
using PactNet.Matchers;
using PactNet.Verifier;

namespace Contracts;

public static class Details
{
    /// <summary>The same contract twice: once with the values from the example, once with types.</summary>
    public static async Task ExactAsync()
    {
        var types = await ShopContract.WriteAsync(Path.GetFullPath("work/types")); var exact = await ShopContract.WriteAsync(Path.GetFullPath("work/exact"), exact: true);
        foreach (var lamps in new[] { 12, 11 })
        {
            var (app, at) = await Stock.StartAsync(lamps: lamps); await using var _ = app;
            var a = Changes.Verify(exact, at); var b = Changes.Verify(types, at);
            Console.WriteLine($"    {lamps} lamps in stock: exact values {(a.Ok ? "green" : "RED")}, types {(b.Ok ? "green" : "RED")}{string.Concat(a.Why.Select(w => $"\n        {w}"))}");
        }
        var body = JsonDocument.Parse(await File.ReadAllTextAsync(types.FullName)).RootElement.GetProperty("interactions").EnumerateArray().First(i => i.GetProperty("description").GetString() == "a product that exists"); Console.WriteLine($"    the file: {types.Length} bytes; one interaction:\n{JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true })}");
    }

    /// <summary>“Product 7 exists”. The provider has to make it true first.</summary>
    public static async Task StatesAsync()
    {
        var pact = await ShopContract.WriteAsync(Path.GetFullPath("work/states"));
        foreach (var with in new[] { false, true }) { var (app, at) = await Stock.StartAsync(states: with); await using var _ = app; var r = Changes.Verify(pact, at, states: with); Console.WriteLine($"    the stock service {(with ? "makes the state" : "doesn't know the states")}: {(r.Ok ? "green" : "RED")}{string.Concat(r.Why.Select(w => $"\n        {w}"))}"); }
    }

    public static async Task TimesAsync()
    {
        var w = Stopwatch.StartNew(); await ShopContract.WriteAsync(Path.GetFullPath("work/warm")); Console.WriteLine($"    the first contract with two examples: {w.ElapsedMilliseconds} ms");
        var times = new List<double>(); FileInfo pact = null!; for (var i = 0; i < 10; i++) { w.Restart(); pact = await ShopContract.WriteAsync(Path.GetFullPath("work/times")); times.Add(w.Elapsed.TotalMilliseconds); } times.Sort(); Console.WriteLine($"    the shop's side, both examples: {times[5]:0} ms ({times[0]:0} to {times[^1]:0})");
        w.Restart(); var (app, at) = await Stock.StartAsync(); await using var _ = app; Console.WriteLine($"    start the stock service on a port: {w.ElapsedMilliseconds} ms");
        times.Clear(); for (var i = 0; i < 10; i++) { w.Restart(); if (!Changes.Verify(pact, at).Ok) throw new Exception("red"); times.Add(w.Elapsed.TotalMilliseconds); } times.Sort(); Console.WriteLine($"    the stock service's side, both examples: {times[5]:0} ms ({times[0]:0} to {times[^1]:0})");
    }

    sealed class Factory : WebApplicationFactory<Program> { protected override void ConfigureWebHost(IWebHostBuilder b) => b.UseContentRoot(AppContext.BaseDirectory); }

    /// <summary>The README of PactNet says WebApplicationFactory can't be used, because it has no port. Since .NET 10 it can have one.</summary>
    public static async Task FactoryAsync()
    {
        var pact = await ShopContract.WriteAsync(Path.GetFullPath("work/factory"));
        await using (var plain = new Factory()) { using var c = plain.CreateClient(); var there = (await c.GetAsync("/products/7")).StatusCode; var r = Changes.Verify(pact, c.BaseAddress!); Console.WriteLine($"    in memory: the own client gets {there}, Pact on {c.BaseAddress}: {(r.Ok ? "green" : "RED")} {string.Join(' ', r.Why)}"); }
        await using var factory = new Factory(); factory.UseKestrel(0); factory.StartServer(); var at = factory.ClientOptions.BaseAddress;
        var k = Changes.Verify(pact, at); Console.WriteLine($"    UseKestrel(0): Pact on {at}: {(k.Ok ? "green" : "RED")} {string.Join(' ', k.Why)}");
    }

    public record OrderPlaced(int OrderId, string Email, decimal Total);
    public record OrderPlacedV2(int OrderId, string CustomerEmail, decimal Total);

    /// <summary>A message has no address and no status. But it has a shape, and somebody relies on it.</summary>
    public static async Task MessagesAsync()
    {
        var folder = Path.GetFullPath("work/messages"); Directory.CreateDirectory(folder); var file = new FileInfo($"{folder}/Mail-Orders.json"); if (file.Exists) file.Delete(); var web = new JsonSerializerOptions(JsonSerializerDefaults.Web); var mails = new List<string>();
        Pact.V4("Mail", "Orders", new PactConfig { PactDir = folder, LogLevel = PactLogLevel.None, DefaultJsonSettings = web }).WithMessageInteractions()
            .ExpectsToReceive("an order was placed").WithJsonContent(new { orderId = Match.Integer(1001), email = Match.Regex("ada@shop.example", ".+@.+") })
            .Verify<OrderPlaced>(m => mails.Add($"to {m.Email}: thank you for order {m.OrderId}"));
        Console.WriteLine($"    the mail service: {mails.Single()}");
        foreach (var (name, make) in new (string, Func<object>)[] { ("as before", () => new OrderPlaced(1001, "ada@shop.example", 149.70m)), ("email renamed", () => new OrderPlacedV2(1001, "ada@shop.example", 149.70m)) })
        {
            var text = new Changes.Lines(); using var v = new PactVerifier("Orders", new PactVerifierConfig { LogLevel = PactLogLevel.None, Outputters = [text] }); string said;
            try { v.WithMessages(s => s.Add("an order was placed", make), web).WithFileSource(file).Verify(); said = "green"; } catch (PactNet.Exceptions.PactVerificationFailedException) { said = "RED\n        " + string.Join("\n        ", Changes.Reasons(text.All)); }
            Console.WriteLine($"    the order service, {name}: {said}");
        }
        await Task.CompletedTask;
    }
}
