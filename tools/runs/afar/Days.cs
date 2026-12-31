using System.Net;
using System.Text.Json;

/// <summary>A day that somebody picks in a browser, and what's left of it in the database. The server's clock is set to Germany, as in the customer's data centre.</summary>
static class Days
{
    record NewOrder(DateTime DeliveryDate); record Better(DateOnly DeliveryDate); static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The server for days.mjs: it keeps the day as it has always done, and as it should.</summary>
    public static async Task Serve()
    {
        var http = new HttpListener { Prefixes = { "http://localhost:9300/" } }; http.Start(); Console.WriteLine($"server in {TimeZoneInfo.Local.Id}");
        while (true)
        {
            var c = await http.GetContextAsync(); using var body = new StreamReader(c.Request.InputStream); var json = await body.ReadToEndAsync(); string answer;
            if (c.Request.HttpMethod == "GET") { answer = "<!doctype html><input type=date id=day>"; c.Response.ContentType = "text/html"; }
            else { answer = c.Request.Url!.AbsolutePath == "/better" ? $"{JsonSerializer.Deserialize<Better>(json, Web)!.DeliveryDate:yyyy-MM-dd}" : $"{DateOnly.FromDateTime(JsonSerializer.Deserialize<NewOrder>(json, Web)!.DeliveryDate.ToLocalTime()):yyyy-MM-dd}"; Console.WriteLine($"   POST {c.Request.Url.AbsolutePath} {json}  ->  {answer}"); }
            await c.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(answer)); c.Response.Close();
        }
    }

    public static Task Run()
    {
        var zones = TimeZoneInfo.GetSystemTimeZones().Where(z => z.Id.Contains('/')).ToArray();
        foreach (var server in new[] { "Europe/Berlin", "UTC", "Asia/Kolkata" })
        {
            var here = TimeZoneInfo.FindSystemTimeZoneById(server); int never = 0, sometimes = 0, always = 0; var examples = new List<string>();
            foreach (var z in zones) { var wrong = Enumerable.Range(0, 365).Count(i => Kept(new DateTime(2026, 1, 1).AddDays(i), z, here) != new DateTime(2026, 1, 1).AddDays(i)); if (wrong == 0) { never++; } else if (wrong == 365) { always++; } else { sometimes++; if (examples.Count < 6) { examples.Add($"{z.Id} on {wrong} days"); } } }
            Console.WriteLine($"server in {server}: of {zones.Length} time zones, {never} are always right, {always} always wrong, {sometimes} sometimes{(examples.Count > 0 ? ": " + string.Join(", ", examples) : "")}");
        }
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); foreach (var id in new[] { "Europe/Berlin", "Europe/London", "America/New_York", "Europe/Helsinki", "Asia/Kolkata", "Asia/Tokyo", "Australia/Sydney" }) { var day = new DateTime(2026, 10, 5); var z = TimeZoneInfo.FindSystemTimeZoneById(id); Console.WriteLine($"   5 October in {id,-17} is sent as {TimeZoneInfo.ConvertTimeToUtc(day, z):yyyy-MM-ddTHH:mm}Z and kept as {Kept(day, z, berlin):d MMMM}"); }
        foreach (var sent in new[] { "2026-10-05", "2026-10-04T18:30:00.000Z" }) { string what; try { what = $"{JsonSerializer.Deserialize<Better>($$"""{"deliveryDate":"{{sent}}"}""", Web)!.DeliveryDate:yyyy-MM-dd}"; } catch (JsonException e) { what = "refused: " + e.Message.Split(". Path")[0]; } Console.WriteLine($"   the new server gets \"{sent}\": {what}"); }
        Repair(); return Task.CompletedTask;
    }
    static DateTime Kept(DateTime day, TimeZoneInfo there, TimeZoneInfo server) { var at = there.IsInvalidTime(day) ? day.AddHours(1) : day; return TimeZoneInfo.ConvertTimeFromUtc(TimeZoneInfo.ConvertTimeToUtc(at, there), server).Date; }

    /// <summary>Two weeks in the branch in India, made up: three people order. From Thursday of the first week on, two of them type a day more, so that it comes out right.</summary>
    static void Repair()
    {
        var random = new Random(11); var orders = new List<(string Who, DateTime At, DateTime Meant, DateTime Kept)>(); static DateTime Workday(DateTime d) => d.DayOfWeek == DayOfWeek.Sunday ? d.AddDays(1) : d;
        for (var day = new DateTime(2026, 9, 28); day <= new DateTime(2026, 10, 9); day = day.AddDays(1)) { if (day.DayOfWeek == DayOfWeek.Sunday) { continue; } foreach (var who in new[] { "Ravi", "Asha", "Meera" }) { for (var n = random.Next(4, 11); n > 0; n--) { var meant = Workday(day.AddDays(random.Next(2, 9))); var helps = who != "Ravi" && day >= new DateTime(2026, 10, 1); orders.Add((who, day, meant, meant.AddDays(helps ? 0 : -1))); } } }
        var open = orders.Where(o => o.Kept > new DateTime(2026, 10, 9)).ToArray(); Console.WriteLine($"\nIndia, two weeks: {orders.Count} orders, {orders.Count(o => o.Kept != o.Meant)} kept with a day that's too early; still open {open.Length}, of them wrong {open.Count(o => o.Kept != o.Meant)}");
        var thursday = new DateTime(2026, 10, 1); foreach (var g in orders.GroupBy(o => o.Who)) { string Count(Func<(string Who, DateTime At, DateTime Meant, DateTime Kept), bool> which) => $"{g.Count(which)}, kept for a Sunday {g.Count(o => which(o) && o.Kept.DayOfWeek == DayOfWeek.Sunday)}"; Console.WriteLine($"   {g.Key,-6} until Wednesday {Count(o => o.At < thursday)}; since Thursday {Count(o => o.At >= thursday)}"); }
        foreach (var g in orders.GroupBy(o => o.Who)) { Console.WriteLine($"   {g.Key}: {g.Count()} orders, wrong {g.Count(o => o.Kept != o.Meant)}, open {g.Count(o => open.Contains(o))}, open and wrong {g.Count(o => open.Contains(o) && o.Kept != o.Meant)}, kept for a Sunday {g.Count(o => o.Kept.DayOfWeek == DayOfWeek.Sunday)}"); }
        Console.WriteLine($"   kept for a Sunday, when nobody's there: {orders.Count(o => o.Kept.DayOfWeek == DayOfWeek.Sunday)}, open {open.Count(o => o.Kept.DayOfWeek == DayOfWeek.Sunday)}"); Console.WriteLine($"   a day more for all open ones: right {open.Count(o => o.Kept.AddDays(1) == o.Meant)}, now a day late {open.Count(o => o.Kept == o.Meant)}");
    }
}
