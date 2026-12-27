using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

/// <summary>One day, one question: is the old interface fast enough, and does it do what its handbook says? Against a stand-in.</summary>
static class Spike
{
    static async Task<(WebApplication App, HttpClient Http)> Old()
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0");
        var app = b.Build(); var busy = 0;
        // Works on four calls at a time and turns the fifth away. 180 ms for one article, 400 ms for a hundred.
        async Task<IResult> Work(int ms, Func<object> answer)
        {
            if (Interlocked.Increment(ref busy) > 4) { Interlocked.Decrement(ref busy); return Results.StatusCode(503); }
            try { await Task.Delay(ms); return Results.Json(answer()); } finally { Interlocked.Decrement(ref busy); }
        }
        app.MapGet("/price/{no}", (string no) => Work(180, () => new { no, price = "12,40" }));
        app.MapPost("/prices", (string[] nos) => Work(400, () => nos.Select(n => new { no = n, price = "12,40" })));
        // The interface as it is today; the handbook is from 2014.
        app.MapGet("/api/customers/{id}", (int id) => Results.Json(new { id, name = "Miller", customerGroup = "B" }));
        app.MapGet("/api/articles", () => Results.Json(new[] { new { no = "AB-1000", name = "Filter", price = "12,40", unit = "PCE" } }));
        app.MapGet("/api/articles/{no}", (string no) => Results.Json(new { no, name = "Filter", price = "12,40", unit = "PCE" }));
        app.MapGet("/api/orders/{id}", (int id) => Results.Json(new { id, customer = 10042, date = "03.04.2026", status = 7, lines = 3 }));
        app.MapGet("/api/warehouses", () => Results.Json(new[] { new { id = 1, name = "North" } }));
        app.MapGet("/api/stock/{no}", (string no) => Results.Json(new { no, warehouse = 1, quantity = 14 }));
        app.MapGet("/api/invoices/{id}", (int id) => Results.StatusCode(401));
        app.MapGet("/api/me", () => Results.Json(new { user = "portal", role = "read" }));
        await app.StartAsync();
        return (app, new HttpClient { BaseAddress = new Uri(app.Urls.First()), Timeout = TimeSpan.FromSeconds(10) });
    }

    public static async Task Run()
    {
        var (app, http) = await Old(); const int articles = 48_000;
        try
        {
            await http.GetAsync("/price/AB-1");
            var clock = Stopwatch.StartNew(); for (var i = 0; i < 40; i++) { (await http.GetAsync($"/price/AB-{i}")).EnsureSuccessStatusCode(); }
            var each = clock.Elapsed.TotalSeconds / 40;
            Console.WriteLine($"one after the other: 40 calls in {clock.Elapsed.TotalSeconds:0.0} s, {each * 1000:0} ms each; all {articles:N0} would take {TimeSpan.FromSeconds(each * articles):h\\:mm} hours");
            foreach (var wide in new[] { 4, 16 })
            {
                clock.Restart(); int ok = 0, no = 0;
                await Parallel.ForEachAsync(Enumerable.Range(0, 160), new ParallelOptions { MaxDegreeOfParallelism = wide }, async (i, ct) => { using var a = await http.GetAsync($"/price/AB-{i}", ct); if (a.IsSuccessStatusCode) { Interlocked.Increment(ref ok); } else { Interlocked.Increment(ref no); } });
                Console.WriteLine($"{wide} at a time: 160 calls in {clock.Elapsed.TotalSeconds:0.0} s, {ok} good, {no} turned away with 503" + (no == 0 ? $"; all of them would take {TimeSpan.FromSeconds(clock.Elapsed.TotalSeconds / 160 * articles):h\\:mm} hours" : ""));
            }
            clock.Restart(); for (var i = 0; i < 5; i++) { (await http.PostAsJsonAsync("/prices", Enumerable.Range(i * 100, 100).Select(n => $"AB-{n}"))).EnsureSuccessStatusCode(); }
            Console.WriteLine($"a hundred at once: 5 calls in {clock.Elapsed.TotalSeconds:0.0} s; {articles / 100} calls would take {TimeSpan.FromSeconds(clock.Elapsed.TotalSeconds / 5 * articles / 100):m\\:ss} minutes");
        }
        finally { await app.StopAsync(); }
    }

    record Page(string Call, params (string Field, JsonValueKind Kind)[] Fields);
    static readonly Page[] Handbook =
    [
        new("/api/me", ("user", JsonValueKind.String)), new("/api/customers/10042", ("id", JsonValueKind.Number), ("name", JsonValueKind.String), ("group", JsonValueKind.String)),
        new("/api/articles", ("no", JsonValueKind.String), ("name", JsonValueKind.String), ("price", JsonValueKind.Number)), new("/api/articles/AB-1000", ("no", JsonValueKind.String), ("price", JsonValueKind.Number)),
        new("/api/articles/AB-1000/pictures"), new("/api/stock/AB-1000", ("quantity", JsonValueKind.Number)), new("/api/warehouses", ("id", JsonValueKind.Number)),
        new("/api/orders/700001", ("id", JsonValueKind.Number), ("customer", JsonValueKind.Number), ("status", JsonValueKind.String)), new("/api/orders/700001/lines"), new("/api/invoices/1", ("id", JsonValueKind.Number)),
    ];

    /// <summary>Every call in the handbook, tried out: what does it say, what comes back?</summary>
    public static async Task Doc()
    {
        var (app, http) = await Old(); int good = 0;
        try
        {
            foreach (var page in Handbook)
            {
                using var a = await http.GetAsync(page.Call); string verdict;
                if (!a.IsSuccessStatusCode) { verdict = $"{(int)a.StatusCode} {(a.StatusCode == System.Net.HttpStatusCode.NotFound ? "doesn't exist (any more)" : "not with this account")}"; }
                else
                {
                    var json = await a.Content.ReadFromJsonAsync<JsonElement>(); var one = json.ValueKind == JsonValueKind.Array ? json[0] : json;
                    var off = page.Fields.Select(f => !one.TryGetProperty(f.Field, out var v) ? $"no '{f.Field}', but {string.Join(", ", one.EnumerateObject().Select(p => p.Name))}" : v.ValueKind != f.Kind ? $"'{f.Field}' is {v.GetRawText()}, should be a {f.Kind.ToString().ToLowerInvariant()}" : null).OfType<string>().ToList();
                    verdict = off.Count == 0 ? "as described" : string.Join("; ", off); if (off.Count == 0) { good++; }
                }
                Console.WriteLine($"{page.Call,-34} {verdict}");
            }
            Console.WriteLine($"{Handbook.Length} calls in the handbook, {good} as described");
            // A price as text: what comes out depends on whose computer reads it.
            foreach (var culture in new[] { "de-DE", "en-US", "en-IN" })
            {
                Console.WriteLine($"decimal.Parse(\"12,40\")   on a computer set to {culture}: {decimal.Parse("12,40", CultureInfo.GetCultureInfo(culture)).ToString(CultureInfo.InvariantCulture)}");
            }
            foreach (var text in new[] { "12,40", "1240,00", "1.240,00", "12.40", "" })
            {
                Console.WriteLine($"Theirs.Price(\"{text}\")".PadRight(28) + Try(() => Theirs.Price(text)) + "   with a comma turned into a point: " + Try(() => decimal.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture)));
            }

            static string Try(Func<decimal> read) { try { return read().ToString(CultureInfo.InvariantCulture); } catch (FormatException) { return "refused"; } }
        }
        finally { await app.StopAsync(); }
    }
}

/// <summary>The only place that knows how the old system writes things.</summary>
static class Theirs
{
    static readonly CultureInfo House = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>"12,40": digits, one comma, nothing else. Anything different is refused, not guessed.</summary>
    public static decimal Price(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, House);
}
