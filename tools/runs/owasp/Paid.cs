using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Owasp;

/// <summary>A08, Software or Data Integrity Failures: the payment provider calls and says "order 7 is paid". Is it really them?</summary>
public static class Paid
{
    record Payment(string Id, int Order, decimal Amount);
    static readonly byte[] Secret = RandomNumberGenerator.GetBytes(32);

    static string Sign(byte[] key, DateTimeOffset at, string body) => $"t={at.ToUnixTimeSeconds()},v1={Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{at.ToUnixTimeSeconds()}.{body}")))}";

    static bool IsGenuine(string header, byte[] body, DateTimeOffset now)
    {
        var parts = header.Split(',').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        if (!long.TryParse(parts.GetValueOrDefault("t"), out var t) || Math.Abs(now.ToUnixTimeSeconds() - t) > 300) return false;           // five minutes
        byte[] signed = [.. Encoding.UTF8.GetBytes($"{t}."), .. body]; var expected = HMACSHA256.HashData(Secret, signed);
        var given = parts.GetValueOrDefault("v1") ?? ""; return given.Length == 64 && CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(given));
    }

    public static async Task RunAsync()
    {
        var seen = new HashSet<string>(); var paid = new List<int>();
        var (app, client) = await Shop.StartAsync(_ => { }, app =>
        {
            app.MapPost("/careless", (Payment p) => { paid.Add(p.Order); return Results.Ok(); });
            app.MapPost("/tidied-up", async (HttpContext c) =>
            {
                using var r = new StreamReader(c.Request.Body); var p = JsonSerializer.Deserialize<Payment>(await r.ReadToEndAsync(), JsonSerializerOptions.Web)!;
                if (!IsGenuine(c.Request.Headers["X-Signature"].ToString(), JsonSerializer.SerializeToUtf8Bytes(p, JsonSerializerOptions.Web), DateTimeOffset.UtcNow)) return Results.Unauthorized();
                paid.Add(p.Order); return Results.Ok();
            });
            app.MapPost("/careful", async (HttpContext c) =>
            {
                using var m = new MemoryStream(); await c.Request.Body.CopyToAsync(m); var raw = m.ToArray();                              // exactly the bytes that came
                if (!IsGenuine(c.Request.Headers["X-Signature"].ToString(), raw, DateTimeOffset.UtcNow)) return Results.Unauthorized();
                var p = JsonSerializer.Deserialize<Payment>(raw, JsonSerializerOptions.Web)!;
                if (seen.Add(p.Id)) paid.Add(p.Order);                                                                                    // the same event only counts once
                return Results.Ok();
            });
        });
        var now = DateTimeOffset.UtcNow; const string real = """{ "id": "evt_1", "order": 7, "amount": 90.00 }""", other = """{ "id": "evt_2", "order": 8, "amount": 90.00 }""";
        (string What, string Body, string? Signature)[] calls =
        [
            ("the provider: order 7, 90 euros", real, Sign(Secret, now, real)),
            ("somebody, without a signature", other, null),
            ("somebody, signed with another key", other, Sign(RandomNumberGenerator.GetBytes(32), now, other)),
            ("the real signature under another text", other, Sign(Secret, now, real)),
            ("a real one, from yesterday", other, Sign(Secret, now.AddDays(-1), other)),
            ("the first one, a second time", real, Sign(Secret, now, real)),
        ];
        foreach (var path in new[] { "careless", "tidied-up", "careful" })
        {
            paid.Clear(); seen.Clear(); var answers = new List<string>();
            foreach (var (what, body, signature) in calls)
            {
                using var r = new HttpRequestMessage(HttpMethod.Post, "/" + path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (signature is not null) r.Headers.Add("X-Signature", signature);
                using var a = await client.SendAsync(r); answers.Add($"{what}: {(int)a.StatusCode}");
            }
            Console.WriteLine($"  /{path}: marked as paid {paid.Count} times (orders {string.Join(", ", paid)})\n    {string.Join("\n    ", answers)}");
        }
        await app.DisposeAsync();
    }
}
