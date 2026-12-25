using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Versions;

/// <summary>The API changes, the clients stay as they are. Who notices, and how?</summary>
public static class Changes
{
    enum Status { InStock, SoldOut }
    record Product(int Id, string Name, decimal Price, Status Status, DateTime Updated, string[] Tags);

    static readonly JsonSerializerOptions Usual = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    static readonly JsonSerializerOptions Strict = new(Usual) { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    const string First = """[{"id":7,"name":"Lamp","price":90.5,"status":"InStock","updated":"2026-12-25T10:00:00","tags":["new"]}]""";

    static readonly (string What, string Json)[] Answers =
    [
        ("a new field: color", First.Replace("}]", ",\"color\":\"red\"}]")),
        ("name is called title now", First.Replace("name", "title")),
        ("price is gone", First.Replace("\"price\":90.5,", "")),
        ("price is a text", First.Replace("90.5", "\"90.50\"")),
        ("price can be null", First.Replace("90.5", "null")),
        ("price in cents", First.Replace("90.5", "9050")),
        ("a new status: Returned", First.Replace("InStock", "Returned")),
        ("updated is UTC now, and says so", First.Replace("10:00:00", "09:00:00Z")),
        ("id is a GUID now", First.Replace(":7,", ":\"0198f2c4-7a1e-7c3d-9b52-6f0e8d4c2a17\",")),
        ("no tags is null, not []", First.Replace("[\"new\"]", "null")),
        ("a list with a frame around it", $$"""{"items":{{First}},"total":1}"""),
        ("sorted the other way round", First.Replace("[{", """[{"id":3,"name":"Desk","price":60,"status":"SoldOut","updated":"2026-12-24T10:00:00","tags":[]},{""")),
    ];

    static string Show(string json, JsonSerializerOptions o)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Product[]>(json, o)![0];
            return string.Create(CultureInfo.InvariantCulture, $"{p.Id} {p.Name}: {p.Price:0.00} euros, {(p.Status == Status.InStock ? "in stock" : "sold out")}, {p.Updated:HH:mm}, {p.Tags.Length} tags");
        }
        catch (Exception e) { return $"!{e.GetType().Name}: {e.Message.Split('.')[0]}"; }
    }

    public static async Task RunAsync()
    {
        using var node = Process.Start(new ProcessStartInfo("node", Path.Combine(AppContext.BaseDirectory, "old-page.mjs")) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        foreach (var json in Answers.Select(a => a.Json).Prepend(First)) await node.StandardInput.WriteLineAsync(json);
        node.StandardInput.Close(); var page = (await node.StandardOutput.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var right = Show(First, Usual); Console.WriteLine($"  before: {right}");
        var sum = new Dictionary<string, int[]> { ["C#"] = new int[3], ["C#, strict"] = new int[3], ["JavaScript"] = new int[3] };
        for (var i = 0; i < Answers.Length; i++)
        {
            var (what, json) = Answers[i]; Console.WriteLine($"  {what}");
            foreach (var (who, shown) in new[] { ("C#", Show(json, Usual)), ("C#, strict", Show(json, Strict)), ("JavaScript", page[i + 1]) })
            {
                var kind = shown == right ? 0 : shown[0] == '!' ? 2 : 1; sum[who][kind]++;
                Console.WriteLine($"    {who}: {(kind == 0 ? "fine" : kind == 1 ? "SILENT  " + shown : "error  " + shown[1..Math.Min(shown.Length, 130)])}");
            }
        }
        foreach (var (who, n) in sum) Console.WriteLine($"  {who}: {n[0]} fine, {n[1]} wrong without a word, {n[2]} with an error");
    }
}
