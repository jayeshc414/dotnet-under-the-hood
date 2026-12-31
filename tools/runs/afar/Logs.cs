using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>A made-up week in the log of an ordering portal: one line of JSON for each event, UTC, with things in it that must never leave the house.</summary>
static class Logs
{
    public static readonly DateTime Start = new(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc), End = new(2026, 10, 6, 8, 20, 0, DateTimeKind.Utc);   // Wednesday to Tuesday, 10:20 at the customer's
    public const string TheTrace = "7c1e4b90d2f84a36", TheUser = "buyer312@shop.example";

    /// <summary>What's in there by accident: the kind, and the text to look for.</summary>
    public static readonly (string Kind, string Text)[] Planted =
    [
        ("e-mail address of a buyer", "buyer312@shop.example"), ("e-mail address in an error of the database", "service@harms.example"), ("password for the database", "2009!"), ("token of the price service", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJwb3J0YWwifQ"),
        ("key in an address", "9f3cbb71e0a24d5f"), ("cookie of somebody who's signed in", "CfDJ8Nq0rT7"), ("user name and password as Basic", "cG9ydGFsOldpbnRlcg"), ("link for a new password", "reset-551c90"), ("bank account", "DE89 3704 0044 0532 0130 00"),
        ("phone number", "0171 555 0142"), ("name of a person, in a remark", "Petersen"), ("street of a customer", "Deichweg 4"), ("name of a customer", "Harms Landhandel"), ("name of an employee, in a path", "h.petersen"),
    ];
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Make(string folder)
    {
        var random = new Random(42); var file = Path.Combine(folder, "portal.log"); using var log = new StreamWriter(file, false, new UTF8Encoding(false)); var lines = new List<(DateTime At, string Text)>(); var secret = 0;
        void Add(DateTime at, string level, string text, string trace, params (string, object)[] more)
        {
            var all = new Dictionary<string, object> { ["t"] = at.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), ["l"] = level, ["m"] = text, ["trace"] = trace }; foreach (var (k, v) in more) { all[k] = v; }
            lines.Add((at, JsonSerializer.Serialize(all, Json)));
        }
        for (var day = Start.Date; day <= End; day = day.AddDays(1))
        {
            lines.Clear(); var visits = day.DayOfWeek switch { DayOfWeek.Sunday => 90, DayOfWeek.Saturday => 800, DayOfWeek.Monday => 14000, _ => 9000 };
            for (var i = 0; i < visits; i++)
            {
                var at = day.AddHours(5 + 11 * (random.NextDouble() + random.NextDouble()) / 2).AddMilliseconds(random.Next(1000)); var trace = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)); var user = $"buyer{random.Next(1, 900)}@shop.example"; var article = $"K-{random.Next(100, 48000):00000}";
                var kind = random.NextDouble(); var path = kind < 0.62 ? $"/api/articles/{article}" : kind < 0.93 ? "/api/articles?q=" + Words[random.Next(Words.Length)] : kind < 0.965 ? "/api/orders" : "/api/orders/" + random.Next(80000, 88300); var method = kind is >= 0.93 and < 0.965 ? "POST" : "GET"; var status = 200; var ms = random.Next(6, 90);
                Add(at, "Information", "Request started", trace, ("method", method), ("path", path), ("user", user)); Add(at.AddMilliseconds(2), "Debug", "Signed in", trace, ("user", user));
                if (method == "POST")
                {
                    status = 201; Add(at.AddMilliseconds(5), "Information", "Order received", trace, ("user", user), ("lines", random.Next(1, 30)), ("remark", Remarks[random.Next(Remarks.Length)]), ("street", secret++ % 9 == 0 ? "Deichweg 4" : "Lindenstr. " + random.Next(1, 90)), ("customer", secret % 9 == 0 ? "Harms Landhandel" : "customer " + random.Next(1, 700)));
                    for (var n = 0; n < 3; n++) { Add(at.AddMilliseconds(7 + n), "Debug", "Price found", trace, ("article", $"K-{random.Next(100, 48000):00000}"), ("price", Math.Round(random.NextDouble() * 200, 2))); }
                    Add(at.AddMilliseconds(ms), "Information", "Order written", trace, ("order", random.Next(88300, 90000)));
                }
                if (random.NextDouble() < 0.004)
                {
                    status = 502; ms = 5000 + random.Next(200); Add(at.AddMilliseconds(ms - 1), "Error", "The price service didn't answer", trace, ("url", "https://prices.corp.example/v2/prices?key=9f3cbb71e0a24d5f"), ("request", "GET /v2/prices\r\nAuthorization: Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJwb3J0YWwifQ.x1\r\nCookie: .AspNetCore.Cookies=CfDJ8Nq0rT7aP"),
                        ("error", "System.Threading.Tasks.TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 5 seconds elapsing.\n   at Portal.Prices.Client.GetAsync(String article)"));
                }
                else if (random.NextDouble() < 0.0016)
                {
                    status = 500; Add(at.AddMilliseconds(ms - 1), "Error", "The database refused", trace, ("error", (secret++ % 3) switch
                    {
                        0 => "Portal.Data.DatabaseException: Can't connect with Server=sql07;Database=portal;User Id=portal;Password=\"Winter;2009!\"\n   at Portal.Data.Db.OpenAsync() in Db.cs:line 31",
                        1 => "Microsoft.Data.SqlClient.SqlException (0x80131904): Cannot insert duplicate key row in object 'dbo.Buyers' with unique index 'IX_Email'. The duplicate key value is (service@harms.example).\n   at Portal.Buyers.SaveAsync(Buyer b)",
                        _ => "System.IO.FileNotFoundException: Could not find file 'C:\\Users\\h.petersen\\Desktop\\prices.csv'.\n   at Portal.Import.PriceFile.ReadAsync(String file)",
                    }));
                }
                Add(at.AddMilliseconds(ms), status >= 500 ? "Error" : "Information", "Request finished", trace, ("status", status), ("ms", ms));
            }
            Add(day.AddHours(3), "Information", "Nightly mail sent", "nightly", ("smtp", "AUTH PLAIN Basic cG9ydGFsOldpbnRlcg=="), ("body", "Your new password: https://portal.corp.example/reset?code=reset-551c90")); Add(day.AddHours(3.2), "Information", "Direct debits written", "nightly", ("sample", "Harms Landhandel DE89 3704 0044 0532 0130 00"));
            if (day == End.Date) { TheRequest(Add); foreach (var (h, m, who) in new[] { (5, 24, 71), (5, 26, 71), (6, 2, 404), (7, 31, 583), (7, 58, 583), (8, 3, 19) }) { Others(Add, day.AddHours(h).AddMinutes(m).AddMilliseconds(random.Next(60000)), $"buyer{who}@shop.example"); } }
            foreach (var (_, text) in lines.Where(l => l.At <= End).OrderBy(l => l.At)) { log.WriteLine(text); }
        }
        return file;
    }

    /// <summary>The one that the photo is about: an article that's been in the list since this morning, without a price.</summary>
    static void TheRequest(Action<DateTime, string, string, string, (string, object)[]> add)
    {
        var at = new DateTime(2026, 10, 6, 8, 11, 38, 204, DateTimeKind.Utc); void Add(int ms, string level, string text, params (string, object)[] more) => add(at.AddMilliseconds(ms), level, text, TheTrace, more);
        Add(0, "Information", "Request started", ("method", "POST"), ("path", "/api/orders"), ("user", TheUser)); Add(2, "Debug", "Signed in", ("user", TheUser)); Add(5, "Information", "Order received", ("user", TheUser), ("lines", 3), ("remark", "Please call Mrs Petersen before, 0171 555 0142"), ("street", "Deichweg 4"), ("customer", "Harms Landhandel"));
        Add(7, "Debug", "Price found", ("article", "K-20418"), ("price", 12.4)); Add(8, "Debug", "Price found", ("article", "K-07311"), ("price", 3.1)); Add(9, "Warning", "No price", ("article", "K-48077"), ("importedAt", "2026-10-06T00:14:09Z"));
        Add(11, "Error", "The order couldn't be added up", ("error", "System.InvalidOperationException: Nullable object must have a value.\n   at Portal.Orders.Invoice.Total(Order order) in Invoice.cs:line 21\n   at Portal.Orders.OrdersEndpoint.PostAsync(Order order) in OrdersEndpoint.cs:line 48")); Add(12, "Error", "Request finished", ("status", 500), ("ms", 12));
    }

    /// <summary>The same mistake, before: four others, six times. They haven't sent a photo.</summary>
    static void Others(Action<DateTime, string, string, string, (string, object)[]> add, DateTime at, string user)
    {
        var trace = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)); void Add(int ms, string level, string text, params (string, object)[] more) => add(at.AddMilliseconds(ms), level, text, trace, more);
        Add(0, "Information", "Request started", ("method", "POST"), ("path", "/api/orders"), ("user", user)); Add(2, "Debug", "Signed in", ("user", user)); Add(5, "Information", "Order received", ("lines", 1), ("remark", ""), ("street", "Lindenstr. 8"), ("customer", "customer 12"));
        Add(8, "Warning", "No price", ("article", "K-48077"), ("importedAt", "2026-10-06T00:14:09Z")); Add(9, "Error", "The order couldn't be added up", ("error", "System.InvalidOperationException: Nullable object must have a value.\n   at Portal.Orders.Invoice.Total(Order order) in Invoice.cs:line 21\n   at Portal.Orders.OrdersEndpoint.PostAsync(Order order) in OrdersEndpoint.cs:line 48"));
        Add(10, "Error", "Request finished", ("status", 500), ("ms", 10));
    }

    static readonly string[] Words = ["bolt", "filter", "belt", "seal", "bearing", "chain", "hose", "blade", "pump", "lamp"];
    static readonly string[] Remarks = ["", "", "", "Please deliver before noon", "Ring twice", "Please call Mrs Petersen before, 0171 555 0142", "Same as last month", "#4 and #5; --rush", "Behind the barn, not at the house"];
}
