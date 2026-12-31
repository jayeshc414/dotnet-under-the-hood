using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>Honest orders on their way through a web application firewall (ModSecurity with the OWASP Core Rule Set, lab.sh waf). The remarks are made up, but nobody in them attacks anything.</summary>
static class Waf
{
    static readonly string[] Remarks =
    [
        "Please deliver before noon", "Gate 3, ring twice", "Lorenz & Sons -- back entrance", "2 x 1/2\" nuts, 1 x 3/4\" nut", "O'Brien picks it up himself", "50 % discount as agreed?", "Price < 200, otherwise call me", "<urgent>", "Drawing: ../drawings/8871.pdf", "C:\\Orders\\2026\\May.xlsx",
        "Select the longer ones, from the last delivery", "Bolts; select grade from list where size = 8.8", "Drop table saw blades, 24 teeth", "Union, select steel, 12 mm", "Update: 5 pieces, not 3; delete the old order", "1 or 2 pieces, whatever is there", "Order 4711 or 4712 = the same", "Insert into the sleeve, then turn", "Having problems with order by phone", "Exec chair, black",
        "Script for the lathe: <script 14>", "See http://intranet/orders?id=5&page=2", "Paint: RAL 3020 (red) || RAL 5010 (blue)", "Pipe | 3 m | galvanised", "Cat flap 30x30; ping me when it's there", "Shell for bearing 6204, sort by size", "Bash plate for tractor, echo sounder", "Python hose 1/2, curl brush", "/etc/hosts washer M8", "passwd for the gate: ask Meier",
        "Kill switch, 9 pieces", "Email: anna@corp.example, tel. +49 170 5550199", "Größe wie beim letzten Mal, bitte grün", "Bitte an der Tür läuten – danke!", "{\"colour\":\"red\"}", "${name} please replace the name", "= SUM(A1:A3)", "#4 and #5; --rush", "10/12/2026 10:00", "Sleep mat; benchmark model",
    ];

    public static async Task Run()
    {
        var url = Environment.GetEnvironmentVariable("WAF") ?? "http://localhost:8099"; var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://0.0.0.0:9100"); await using var api = b.Build(); var arrived = 0;
        api.Map("/{**rest}", async (HttpContext c) => { await new StreamReader(c.Request.Body).ReadToEndAsync(); Interlocked.Increment(ref arrived); c.Response.StatusCode = 201; await c.Response.WriteAsJsonAsync(new { ok = true }); }); await api.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(url) }; var refused = new List<string>();
        foreach (var r in Remarks) { using var a = await http.PostAsync("/api/orders", new StringContent(JsonSerializer.Serialize(new { article = "AB-1005", pieces = 3, remark = r }), Encoding.UTF8, "application/json")); if (a.StatusCode == HttpStatusCode.Forbidden) { refused.Add(r); } }
        Console.WriteLine($"{refused.Count} of {Remarks.Length} orders refused, {arrived} arrived"); foreach (var r in refused) { Console.WriteLine($"   403  {r}"); }
        foreach (var m in new[] { HttpMethod.Get, HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete }) { using var q = new HttpRequestMessage(m, "/api/orders/4711") { Content = m == HttpMethod.Get || m == HttpMethod.Delete ? null : new StringContent("{}", Encoding.UTF8, "application/json") }; using var a = await http.SendAsync(q); Console.Write($"{m} {(int)a.StatusCode}  "); }
        using var attack = await http.PostAsync("/api/orders", new StringContent("""{"article":"x' OR 1=1; DROP TABLE Orders --","pieces":3,"remark":"fine"}""", Encoding.UTF8, "application/json")); Console.WriteLine($"\nan attack in the field 'article': {(int)attack.StatusCode}");
        using var seen = await http.PostAsync("/api/orders", new StringContent("""{"article":"AB-1005","remark":"<script>alert(1)</script>"}""", Encoding.UTF8, "application/json")); var body = (await seen.Content.ReadAsStringAsync()).ReplaceLineEndings(" "); Console.WriteLine($"what the caller sees: {(int)seen.StatusCode} {seen.Content.Headers.ContentType} server={seen.Headers.Server} {body[..Math.Min(150, body.Length)]}");
    }
}
