using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using PactNet;
using PactNet.Matchers;

namespace Contracts;

// The shop. It only knows the fields it needs.
public enum Status { Available, SoldOut }
public record Lamp(int Id, string Name, int Stock, decimal Price, Status Status);

public class StockClient(HttpClient http)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    public async Task<Lamp?> FindAsync(int id)
    {
        using var r = await http.GetAsync($"/products/{id}"); if (r.StatusCode == HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode(); return await r.Content.ReadFromJsonAsync<Lamp>(Json) ?? throw new InvalidOperationException("an empty answer");
    }

    /// <summary>What the customer sees.</summary>
    public async Task<string> PageAsync(int id) => await FindAsync(id) is { } p ? $"{p.Name}, {p.Price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} €, {(p.Stock > 0 ? $"{p.Stock} in stock" : "sold out")}" : "not found";
    public static StockClient For(Uri at) => new(new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = at, Timeout = TimeSpan.FromSeconds(1) });
}

/// <summary>The shop writes down what it needs, and tests its own client with it.</summary>
public static class ShopContract
{
    public static async Task<FileInfo> WriteAsync(string folder, bool exact = false, string field = "stock", bool missing = true)
    {
        Directory.CreateDirectory(folder); var file = new FileInfo(Path.Combine(folder, "Shop-Stock.json")); if (file.Exists) file.Delete();
        var pact = Pact.V4("Shop", "Stock", new PactConfig { PactDir = folder, LogLevel = PactLogLevel.None }).WithHttpInteractions();
        object body = exact ? new Dictionary<string, object> { ["id"] = 7, ["name"] = "Lamp", [field] = 12, ["price"] = 49.90m, ["status"] = "available" }
            : new Dictionary<string, object> { ["id"] = Match.Integer(7), ["name"] = Match.Type("Lamp"), [field] = Match.Integer(12), ["price"] = Match.Decimal(49.90m), ["status"] = Match.Regex("available", "^(available|soldOut)$") };
        pact.UponReceiving("a product that exists").Given("product 7 exists").WithRequest(HttpMethod.Get, "/products/7").WillRespond().WithStatus(HttpStatusCode.OK).WithJsonBody(body);
        await pact.VerifyAsync(async c => { var got = await StockClient.For(c.MockServerUri).FindAsync(7); if (field == "stock" && got is not { Name: "Lamp", Stock: 12, Price: 49.90m, Status: Status.Available }) throw new Exception($"the shop reads {got}"); });
        if (missing)
        {
            pact = Pact.V4("Shop", "Stock", new PactConfig { PactDir = folder, LogLevel = PactLogLevel.None }).WithHttpInteractions();
            pact.UponReceiving("a product that doesn't exist").Given("product 999 doesn't exist").WithRequest(HttpMethod.Get, "/products/999").WillRespond().WithStatus(HttpStatusCode.NotFound);
            await pact.VerifyAsync(async c => { if (await StockClient.For(c.MockServerUri).FindAsync(999) is not null) throw new Exception("found something"); });
        }
        file.Refresh(); return file;
    }
}
