using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Versions;

/// <summary>The API describes itself. Two descriptions, one from the last release and one from this branch, are compared in the pipeline.</summary>
public static class Contract
{
    record OldProduct(int Id, string Name, decimal Price, string[]? Tags);
    record OldOrder(int ProductId, int Quantity);
    record NewProduct(int Id, string Title, string Price, string[]? Tags, string? Color);
    record NewOrder(int ProductId, int Quantity, string Country);

    static async Task<string> DescribeAsync(Action<WebApplication> map)
    {
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0)); b.Services.AddOpenApi(); b.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var app = b.Build(); map(app); app.MapOpenApi(); await app.StartAsync();
        using var c = new HttpClient(new HttpClientHandler { UseProxy = false }); var text = await c.GetStringAsync(app.Urls.First() + "/openapi/v1.json");
        await app.DisposeAsync(); return text;
    }

    public static async Task RunAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "uth-contract"); Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync($"{folder}/released.json", await DescribeAsync(app =>
        {
            app.MapGet("/products/{id:int}", (int id) => TypedResults.Ok(new OldProduct(id, "Lamp", 90.5m, []))); app.MapGet("/products", (int? limit) => TypedResults.Ok(new List<OldProduct>()));
            app.MapPost("/orders", (OldOrder o) => TypedResults.Created("/orders/1", o)); app.MapDelete("/orders/{id:int}", (int id) => TypedResults.NoContent());
        }));
        await File.WriteAllTextAsync($"{folder}/branch.json", await DescribeAsync(app =>
        {
            app.MapGet("/products/{id:int}", (int id) => TypedResults.Ok(new NewProduct(id, "Lamp", "90.50", [], null))); app.MapGet("/products", (int limit) => TypedResults.Ok(new List<NewProduct>()));
            app.MapPost("/orders", (NewOrder o) => TypedResults.Created("/orders/1", o)); app.MapGet("/orders/{id:int}/history", (int id) => TypedResults.Ok(new List<string>()));
        }));
        foreach (var what in new[] { "breaking", "changelog" })
        {
            var t = Stopwatch.StartNew();
            using var p = Process.Start(new ProcessStartInfo("docker", $"run --rm -v {folder}:/specs:ro tufin/oasdiff {what} /specs/released.json /specs/branch.json --fail-on ERR --format singleline") { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var text = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync();
            Console.WriteLine($"  oasdiff {what}: exit code {p.ExitCode}, {t.ElapsedMilliseconds} ms"); Console.WriteLine("    " + text.TrimEnd().Replace("\n", "\n    "));
        }
    }

    enum Status { InStock, SoldOut }
    record Product(int Id, string Name, decimal Price, Status Status, DateTime Updated, string[] Tags);

    /// <summary>The twelve changes of "changes" once more. Which of them does the description of the API show at all?</summary>
    public static async Task EachAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "uth-contract"); Directory.CreateDirectory(folder);
        var first = await DescribeAsync(app => app.MapGet("/products", () => TypedResults.Ok(new List<Product>()))); await File.WriteAllTextAsync($"{folder}/before.json", first);
        JsonObject Fields(JsonNode d) => d["components"]!["schemas"]!["Product"]!["properties"]!.AsObject(); JsonArray Required(JsonNode d) => d["components"]!["schemas"]!["Product"]!["required"]!.AsArray();
        void Remove(JsonNode d, string f) { Fields(d).Remove(f); var r = Required(d); r.Remove(r.First(x => x!.GetValue<string>() == f)); }
        void Add(JsonNode d, string f, string json) { Fields(d)[f] = JsonNode.Parse(json); Required(d).Add(f); }
        (string, Action<JsonNode>)[] changes =
        [
            ("a new field: color", d => Add(d, "color", """{"type":"string"}""")), ("name is called title now", d => { Remove(d, "name"); Add(d, "title", """{"type":"string"}"""); }), ("price is gone", d => Remove(d, "price")),
            ("price is a text", d => Fields(d)["price"] = JsonNode.Parse("""{"type":"string"}""")), ("price can be null", d => Fields(d)["price"] = JsonNode.Parse("""{"type":["null","number"],"format":"double"}""")), ("price in cents", _ => { }),
            ("a new status: Returned", d => d["components"]!["schemas"]!["Status"]!["enum"]!.AsArray().Add("Returned")), ("updated is UTC now, and says so", _ => { }), ("id is a GUID now", d => Fields(d)["id"] = JsonNode.Parse("""{"type":"string","format":"uuid"}""")),
            ("no tags is null, not []", d => Fields(d)["tags"]!["type"] = JsonNode.Parse("""["null","array"]""")), ("a list with a frame around it", d => { var c = d["paths"]!["/products"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!; var list = c["schema"]!.DeepClone(); c["schema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["items"] = list, ["total"] = new JsonObject { ["type"] = "integer" } } }; }),
            ("sorted the other way round", _ => { }),
        ];
        var found = 0;
        foreach (var (what, change) in changes)
        {
            var d = JsonNode.Parse(first)!; change(d); await File.WriteAllTextAsync($"{folder}/after.json", d.ToJsonString());
            using var p = Process.Start(new ProcessStartInfo("docker", $"run --rm -v {folder}:/specs:ro tufin/oasdiff breaking /specs/before.json /specs/after.json --fail-on ERR --format singleline") { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var text = await p.StandardOutput.ReadToEndAsync(); await p.WaitForExitAsync(); if (p.ExitCode == 1) found++;
            Console.WriteLine($"  {what}: exit code {p.ExitCode}{(text.Contains(" in API") ? ", " + text[(text.IndexOf(" in API") + 1)..].Split('\n')[0].Trim() : "")}");
        }
        Console.WriteLine($"  stopped by the pipeline: {found} of {changes.Length}");
    }
}
