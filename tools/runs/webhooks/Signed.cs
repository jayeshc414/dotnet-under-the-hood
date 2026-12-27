using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using StandardWebhooks;

/// <summary>The scheme of Standard Webhooks: v1, a comma, then the HMAC-SHA256 of "id.time.body" in base64.</summary>
static class Signature
{
    public static string Sign(byte[] secret, string id, long time, ReadOnlySpan<byte> body)
    {
        using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, secret);
        h.AppendData(Encoding.UTF8.GetBytes($"{id}.{time}.")); h.AppendData(body);
        return "v1," + Convert.ToBase64String(h.GetHashAndReset());
    }
    /// <summary>There may be several signatures, with a space between them: that's how a secret is changed without an outage.</summary>
    public static bool Check(byte[] secret, string id, long time, ReadOnlySpan<byte> body, string header)
    {
        var mine = Encoding.ASCII.GetBytes(Sign(secret, id, time, body)); var ok = false;
        foreach (var one in header.Split(' ')) { ok |= CryptographicOperations.FixedTimeEquals(mine, Encoding.ASCII.GetBytes(one)); }
        return ok;
    }
}

record Shipped(string Type, int Order, string Article, decimal Weight, string Carrier);

static class Signed
{
    static readonly byte[] secret = RandomNumberGenerator.GetBytes(32);
    static readonly JsonSerializerOptions web = new(JsonSerializerDefaults.Web);

    public static void Run()
    {
        // What a sender in another language writes: ü stays ü, & stays &. JSON.stringify does it like that.
        var theirs = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var rnd = new Random(7); string[] names = ["Lager", "Kühler", "Stoßdämpfer", "Dichtung", "Keilriemen", "Filter", "Sitz", "Gummimatte", "Federring", "Ölfilter"]; string[] carriers = ["Nord Express", "Meyer & Sohn", "Parcel One", "City Bike"];
        var events = Enumerable.Range(0, 1000).Select(i => new Shipped("order.shipped", 4700 + i, $"{names[rnd.Next(names.Length)]} {rnd.Next(10, 999)}", rnd.Next(1, 4000) / 10m, carriers[rnd.Next(carriers.Length)])).ToList();
        int raw = 0, again = 0, field = 0; string? shown = null;
        for (var i = 0; i < events.Count; i++)
        {
            var id = $"msg_{i}"; var time = 1_777_881_600L + i;
            var body = JsonSerializer.SerializeToUtf8Bytes(events[i], theirs); var header = Signature.Sign(secret, id, time, body);
            if (Signature.Check(secret, id, time, body, header)) { raw++; }
            var back = JsonSerializer.SerializeToUtf8Bytes(JsonSerializer.Deserialize<Shipped>(body, web), web);
            if (Signature.Check(secret, id, time, back, header)) { again++; } else { shown ??= $"came:    {Encoding.UTF8.GetString(body)}\nwritten: {Encoding.UTF8.GetString(back)}"; }
            // One day, they add a field.
            var more = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body)[..^1] + ",\"parcels\":1}"); header = Signature.Sign(secret, id, time, more);
            back = JsonSerializer.SerializeToUtf8Bytes(JsonSerializer.Deserialize<Shipped>(more, web), web);
            if (Signature.Check(secret, id, time, back, header)) { field++; }
        }
        Console.WriteLine(shown);
        Console.WriteLine($"1,000 real messages. Checked over the bytes that came: {raw} accepted. Over what we wrote again: {again}. After they've added a field: {field}.");

        // Is it really the scheme of the standard? Its own library has to accept what we've signed.
        var b = Encoding.UTF8.GetBytes("""{"type":"order.shipped","article":"Kühler 568"}"""); var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        new StandardWebhook(Convert.ToBase64String(secret)).Verify(Encoding.UTF8.GetString(b), new HeaderDictionary { ["webhook-id"] = "msg_1", ["webhook-timestamp"] = $"{now}", ["webhook-signature"] = Signature.Sign(secret, "msg_1", now, b) });
        Console.WriteLine("the library of the standard accepts our signature");

        // Changing the secret: 20 customers, 6 of them have already put in the new one.
        var next = RandomNumberGenerator.GetBytes(32); var customers = Enumerable.Range(0, 20).Select(i => i < 6 ? next : secret).ToList();
        int Works(params byte[][] keys) => customers.Count(c => Signature.Check(c, "msg_1", now, b, string.Join(' ', keys.Select(k => Signature.Sign(k, "msg_1", now, b)))));
        Console.WriteLine($"a new secret, and 6 of 20 have put it in: signed only with the old one {Works(secret)} work, only with the new one {Works(next)}, with both {Works(secret, next)}");
    }

    public static void Old()
    {
        // A letter with a right signature that somebody has kept.
        var body = Encoding.UTF8.GetBytes("""{"type":"order.released","order":4711}"""); var written = new DateTimeOffset(2026, 5, 4, 9, 0, 0, TimeSpan.Zero);
        var header = Signature.Sign(secret, "msg_1", written.ToUnixTimeSeconds(), body);
        foreach (var (what, clock) in new[] { ("at once", written.AddSeconds(1)), ("a retry, sent again after 4 minutes with the old time", written.AddMinutes(4)), ("kept, and sent again the next day", written.AddDays(1)), ("at once, but our clock is 7 minutes fast", written.AddMinutes(7)) })
        {
            var signature = Signature.Check(secret, "msg_1", written.ToUnixTimeSeconds(), body, header);
            Console.WriteLine($"{what,-55} signature {(signature ? "right" : "wrong")}, within 5 minutes: {((clock - written).Duration() <= TimeSpan.FromMinutes(5) ? "yes" : "no, 401")}");
        }
        // And if somebody writes a new time on it?
        Console.WriteLine($"kept, with today's time written on it: signature {(Signature.Check(secret, "msg_1", written.AddDays(1).ToUnixTimeSeconds(), body, header) ? "right" : "wrong, because the time is signed, too")}");
    }
}
