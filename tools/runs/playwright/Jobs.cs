using System.Diagnostics;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Browser;

public static class One
{
    /// <summary>The app, the browser and the fakes in one process.</summary>
    public static async Task RunAsync()
    {
        await using (var plain = new ShopFactory()) { using var c = plain.CreateClient(); Console.WriteLine($"    in memory: the HttpClient of the factory gets {(int)(await c.GetAsync("/product/after")).StatusCode}"); var page0 = await Test.Browser.NewPageAsync(); try { await page0.GotoAsync(c.BaseAddress + "product/after"); } catch (PlaywrightException e) { Console.WriteLine($"    in memory: the browser says {e.Message.Split('\n')[0]}"); } await page0.CloseAsync(); }
        var w = Stopwatch.StartNew(); await using var shop = new ShopFactory(); var at = shop.Start(); Console.WriteLine($"    UseKestrel(0): {at}, started in {w.ElapsedMilliseconds} ms");
        var page = await Test.Browser.NewPageAsync(); w.Restart(); await page.GotoAsync(at + "/product/after"); await page.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(); await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync("Thank you"); Console.WriteLine($"    ordered in {w.ElapsedMilliseconds} ms. The page: {await page.GetByRole(AriaRole.Status).InnerTextAsync()}. The mail: {shop.Mails.Sent.Single()}");
        shop.Payments.Refuse = "card declined"; await page.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(); await Expect(page.GetByRole(AriaRole.Status)).Not.ToContainTextAsync("Thank you"); Console.WriteLine($"    the payment refuses: {await page.GetByRole(AriaRole.Status).InnerTextAsync()} Mails: {shop.Mails.Sent.Count}"); await page.CloseAsync();
    }
}

public static class Click
{
    static readonly string[] Cases = ["nothing special", "a veil for 800 ms", "disabled for 800 ms", "slides in for 800 ms", "far below", "a banner lies on it", "visibility hidden", "opacity 0", "white on white"];
    public static async Task RunAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); await using var warm = await Test.Browser.NewContextAsync(); var w0 = await warm.NewPageAsync(); await w0.GotoAsync(at + "/click/x"); await w0.GetByRole(AriaRole.Button).ClickAsync();
        Console.WriteLine($"    {"",-22}{"ClickAsync",-32}{"Force = true",-26}{"element.click() in JS",-26}");
        foreach (var how in Cases)
        {
            var line = $"    {how,-22}"; var why = "";
            foreach (var way in new[] { "click", "force", "js" })
            {
                await using var context = await Test.Browser.NewContextAsync(); var page = await context.NewPageAsync(); await page.GotoAsync($"{at}/click/{Uri.EscapeDataString(how)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded }); var button = page.Locator("#b"); var w = Stopwatch.StartNew(); var error = "";
                try { if (way == "click") await button.ClickAsync(new() { Timeout = 2500 }); else if (way == "force") await button.ClickAsync(new() { Force = true, Timeout = 2500 }); else await button.EvaluateAsync("e => e.click()"); }
                catch (Exception e) { error = e.GetType().Name; if (way == "click") why = e.Message.Split('\n').FirstOrDefault(l => l.Contains("intercepts") || l.Contains("not visible") || l.Contains("not stable") || l.Contains("not enabled"))?.Trim(' ', '-') ?? ""; }
                var ms = w.ElapsedMilliseconds; await page.WaitForTimeoutAsync(50); var ordered = await page.Locator("#s").TextContentAsync() == "ordered"; line += $"{(ordered ? "ordered" : "NOT ordered")}, {ms} ms{(error == "" ? "" : ", " + error.Replace("Exception", ""))}".PadRight(way == "click" ? 32 : 26);
            }
            Console.WriteLine(line + why);
        }
    }
}

public static class Network
{
    public static async Task RunAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start();
        (string Name, string Path, Func<IRoute, Task> Do)[] faults =
        [
            ("the product: 500", "/api/products/7", r => r.FulfillAsync(new() { Status = 500, ContentType = "application/problem+json", Body = """{"title":"An error occurred","status":500}""" })),
            ("the product: no connection", "/api/products/7", r => r.AbortAsync()),
            ("the product: never answers", "/api/products/7", r => Task.CompletedTask),
            ("the product: a sign-in page", "/api/products/7", r => r.FulfillAsync(new() { ContentType = "text/html", Body = "<html>Please sign in</html>" })),
            ("the product: after 2 s", "/api/products/7", async r => { await Task.Delay(2000); await r.ContinueAsync(); }),
            ("the order: 500", "/api/orders", r => r.FulfillAsync(new() { Status = 500, ContentType = "application/problem+json", Body = """{"title":"An error occurred","status":500}""" })),
            ("the order: no connection", "/api/orders", r => r.AbortAsync("internetdisconnected")),
            ("the order: never answers", "/api/orders", r => Task.CompletedTask),
        ];
        foreach (var version in new[] { "before", "after" })
        {
            Console.WriteLine($"    --- {version}");
            var lines = await Task.WhenAll(faults.Select(async f =>
            {
                await using var context = await Test.Browser.NewContextAsync(); var page = await context.NewPageAsync(); var errors = 0; page.PageError += (_, _) => errors++; await page.RouteAsync("**" + f.Path, f.Do); await page.GotoAsync($"{at}/product/{version}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                if (f.Path.EndsWith("orders")) { await Expect(page.Locator("#title")).ToHaveTextAsync("Lamp"); await page.Locator("#order").ClickAsync(); }
                await page.WaitForTimeoutAsync(4000); return $"    {f.Name,-30}{(await page.Locator("body").InnerTextAsync()).ReplaceLineEndings(" ").Replace("  ", " ").Trim(),-110}{errors} errors in the page";
            }));
            foreach (var l in lines) Console.WriteLine(l);
        }
    }
}

public static class Clock
{
    public static async Task RunAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); await using var context = await Test.Browser.NewContextAsync(); var page = await context.NewPageAsync(); await page.Clock.InstallAsync(); await page.GotoAsync(at + "/session"); var s = page.GetByRole(AriaRole.Status);
        Task<string> Server() => page.EvaluateAsync<string>("fetch('/api/me').then(r => String(r.status))");
        var w = Stopwatch.StartNew(); Console.WriteLine($"    at once: the page “{await s.TextContentAsync()}”, the server {await Server()}");
        await page.Clock.FastForwardAsync("25:01"); Console.WriteLine($"    25 minutes on ({w.ElapsedMilliseconds} ms): the page “{await s.TextContentAsync()}”, the server {await Server()}");
        await page.Clock.FastForwardAsync("05:00"); Console.WriteLine($"    30 minutes on ({w.ElapsedMilliseconds} ms): the page “{await s.TextContentAsync()}”, the server {await Server()}");
        shop.Time.Advance(TimeSpan.FromMinutes(30.1)); Console.WriteLine($"    the server’s clock, too ({w.ElapsedMilliseconds} ms): the page “{await s.TextContentAsync()}”, the server {await Server()}");
        foreach (var (zone, locale) in new[] { ("Europe/Berlin", "de-DE"), ("Asia/Kolkata", "en-IN"), ("America/New_York", "en-US"), ("UTC", "en-GB") })
        {
            await using var c = await Test.Browser.NewContextAsync(new() { TimezoneId = zone, Locale = locale }); var p = await c.NewPageAsync(); await p.GotoAsync(at + "/invoice"); Console.WriteLine($"    {zone,-18}{locale,-8}{await p.Locator("#date").TextContentAsync(),-14}{await p.Locator("#sum").TextContentAsync()}");
        }
    }
}

public static class Costs
{
    static async Task FillAsync(IPage page, string at) { await page.GotoAsync(at + "/form"); for (var i = 1; i <= 10; i++) { await page.GetByLabel($"Field {i}", new() { Exact = true }).FillAsync($"text {i}"); await page.GetByLabel($"Tick {i}", new() { Exact = true }).CheckAsync(); await page.GetByRole(AriaRole.Button, new() { Name = $"Save {i}", Exact = true }).ClickAsync(); } await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Save 10 done"); }

    public static async Task TraceAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); Directory.CreateDirectory("work"); await using (var c = await Test.Browser.NewContextAsync()) await FillAsync(await c.NewPageAsync(), at);
        foreach (var (name, snapshots, shots, keep) in new[] { ("no trace", false, false, false), ("the page before and after each step", true, false, true), ("and a film of it", true, true, true), ("the same, thrown away at the end", true, true, false) })
        {
            var times = new List<double>(); long size = 0;
            for (var i = 0; i < 11; i++)
            {
                var w = Stopwatch.StartNew(); await using var context = await Test.Browser.NewContextAsync(); if (snapshots) await context.Tracing.StartAsync(new() { Snapshots = snapshots, Screenshots = shots, Sources = false });
                await FillAsync(await context.NewPageAsync(), at); if (snapshots) { if (keep) { await context.Tracing.StopAsync(new() { Path = "work/trace.zip" }); size = new FileInfo("work/trace.zip").Length; } else await context.Tracing.StopAsync(); }
                await context.CloseAsync(); times.Add(w.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"    {name,-40}{times.Median(),6:0} ms ({times[0]:0} to {times[^1]:0}){(size > 0 ? $", {size / 1000.0:0} kB" : "")}");
        }
        await using (var c = await Test.Browser.NewContextAsync())
        {
            await c.Tracing.StartAsync(new() { Snapshots = true, Screenshots = true }); var p = await c.NewPageAsync(); await p.GotoAsync(at + "/session"); await p.GotoAsync(at + "/form"); await p.GetByLabel("Field 1", new() { Exact = true }).FillAsync("my-password-1234"); await c.Tracing.StopAsync(new() { Path = "work/secret.zip" });
            using var z = System.IO.Compression.ZipFile.OpenRead("work/secret.zip"); string Where(string what) => string.Join(", ", z.Entries.Where(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd().Contains(what); }).Select(e => e.Name).DefaultIfEmpty("nowhere")); Console.WriteLine($"    the typed-in password is in: {Where("my-password-1234")}; the cookie is in: {Where("since=")}");
        }
        using var zip = System.IO.Compression.ZipFile.OpenRead("work/trace.zip"); Console.WriteLine($"    in the file: {zip.Entries.Count} entries: {string.Join(", ", zip.Entries.GroupBy(e => Path.GetExtension(e.Name)).Select(g => $"{g.Count()} {g.Key} ({g.Sum(e => e.Length) / 1000} kB)"))}");
    }

    public static async Task StartAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); var w = new Stopwatch(); var browsers = new List<double>(); var contexts = new List<double>(); async Task Small(IPage p) { await p.GotoAsync(at + "/product/after"); await p.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(); await Expect(p.GetByRole(AriaRole.Status)).ToContainTextAsync("Thank you"); }
        for (var i = 0; i < 9; i++) { w.Restart(); await using var b = await Test.LaunchAsync(); browsers.Add(w.Elapsed.TotalMilliseconds); }
        for (var i = 0; i < 31; i++) { w.Restart(); await using var c = await Test.Browser.NewContextAsync(); await c.NewPageAsync(); contexts.Add(w.Elapsed.TotalMilliseconds); }
        Console.WriteLine($"    start a browser {browsers.Median():0} ms, a new context with a page {contexts.Median():0} ms");
        w.Restart(); for (var i = 0; i < 40; i++) { await using var b = await Test.LaunchAsync(); await Small(await b.NewPageAsync()); } Console.WriteLine($"    40 tests, each with its own browser: {w.Elapsed.TotalSeconds:0.0} s");
        w.Restart(); for (var i = 0; i < 40; i++) { await using var c = await Test.Browser.NewContextAsync(); await Small(await c.NewPageAsync()); } Console.WriteLine($"    40 tests, each with its own context: {w.Elapsed.TotalSeconds:0.0} s");
        foreach (var n in new[] { 2, 4, 8 }) { w.Restart(); await Parallel.ForAsync(0, 40, new ParallelOptions { MaxDegreeOfParallelism = n }, async (_, _) => { await using var c = await Test.Browser.NewContextAsync(); await Small(await c.NewPageAsync()); }); Console.WriteLine($"    40 tests, own context, {n} at a time: {w.Elapsed.TotalSeconds:0.0} s"); }
        await using var a1 = await Test.Browser.NewContextAsync(); await using var a2 = await Test.Browser.NewContextAsync(); var p1 = await a1.NewPageAsync(); var p2 = await a2.NewPageAsync(); await p1.GotoAsync(at + "/session"); await p1.EvaluateAsync("localStorage.setItem('cart', '3 lamps')"); await p2.GotoAsync(at + "/product/after");
        Console.WriteLine($"    context 1: {(await a1.CookiesAsync()).Count} cookie, cart “{await p1.EvaluateAsync<string?>("localStorage.getItem('cart')")}”; context 2: {(await a2.CookiesAsync()).Count} cookies, cart “{await p2.EvaluateAsync<string?>("localStorage.getItem('cart')")}”");
    }
}

public static class Retry
{
    public static async Task RunAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start();
        var clicks = new System.Collections.Concurrent.ConcurrentBag<double>();
        async Task<bool> Once(string version) { await using var c = await Test.Browser.NewContextAsync(); var p = await c.NewPageAsync(); await p.GotoAsync($"{at}/late/{version}"); await Expect(p.GetByRole(AriaRole.Heading, new() { Name = "Lamp" })).ToBeVisibleAsync(); await p.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(); clicks.Add(await p.EvaluateAsync<double>("window.clicked")); try { await Expect(p.GetByRole(AriaRole.Status)).ToHaveTextAsync("ordered", new() { Timeout = 600 }); return true; } catch (PlaywrightException) { return false; } }
        foreach (var version in new[] { "before", "after" })
        {
            for (var i = 0; i < 5; i++) await Once(version); int first = 0, red = 0, tries = 0; const int all = 300; var w = Stopwatch.StartNew();
            await Parallel.ForAsync(0, all, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (_, _) => { for (var i = 0; ; i++) { Interlocked.Increment(ref tries); if (await Once(version)) return; if (i == 0) Interlocked.Increment(ref first); if (i == 2) { Interlocked.Increment(ref red); return; } } });
            Console.WriteLine($"    {version}: {all} tests, {first} red the first time ({100.0 * first / all:0.0} %), {red} still red after two more tries, {tries} tries, {w.Elapsed.TotalSeconds:0} s; the click comes {clicks.ToList().Median():0} ms after the page"); clicks.Clear();
        }
    }
}
