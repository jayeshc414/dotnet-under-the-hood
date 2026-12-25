using Microsoft.Playwright;
using SkiaSharp;
using static Microsoft.Playwright.Assertions;

namespace Browser;

/// <summary>A picture says what a test by role and name can't see. If it holds still.</summary>
public static class Pictures
{
    const string Aria = """
        - img "A yellow lamp"
        - heading "Lamp" [level=1]
        - paragraph: 49.90 €
        - paragraph:
          - text: Quantity
          - textbox "Quantity": "1"
        - button "Order"
        """;

    public static async Task RunAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); var good = await ShootAsync(at, null); int[] found = [0, 0, 0]; Directory.CreateDirectory("work");
        Console.WriteLine($"    {"",-38}{"by role and name",-20}{"ARIA snapshot",-16}{"picture",-10}pixels that differ, desktop and phone");
        foreach (var fault in new[] { null, "the button does nothing", "no label for the field", "the heading is a div", "white on white", "the price is behind the picture", "the picture is missing", "the button is outside on the phone" })
        {
            await using var c = await Test.Browser.NewContextAsync(); var p = await c.NewPageAsync(); await p.GotoAsync(Url(at, fault)); bool[] ok = [true, true, true];
            try { await Expect(p.Locator("body")).ToMatchAriaSnapshotAsync(Aria, new() { Timeout = 700 }); } catch (PlaywrightException) { ok[1] = false; }
            p.SetDefaultTimeout(700); try { await Expect(p.GetByText("Lamp", new() { Exact = true })).ToBeVisibleAsync(); await Expect(p.GetByText("49.90 €")).ToBeVisibleAsync(); await p.GetByLabel("Quantity").FillAsync("2"); await p.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(); await Expect(p.GetByRole(AriaRole.Status)).ToHaveTextAsync("Thank you for 2!", new() { Timeout = 700 }); } catch (Exception e) when (e is PlaywrightException or TimeoutException) { ok[0] = false; }
            var now = await ShootAsync(at, fault); double[] diff = [Differ(good[0], now[0]), Differ(good[1], now[1])]; ok[2] = diff.Max() < 0.05; if (fault is not null) for (var i = 0; i < 3; i++) if (!ok[i]) found[i]++;
            Console.WriteLine($"    {fault ?? "as it should be",-38}{Say(ok[0]),-20}{Say(ok[1]),-16}{Say(ok[2]),-10}{diff[0]:0.00} % and {diff[1]:0.00} %"); await File.WriteAllBytesAsync($"work/{(fault ?? "good").Replace(' ', '-')}.png", now[1]);
        }
        Console.WriteLine($"    of 7 faults found: by role and name {found[0]}, ARIA snapshot {found[1]}, picture {found[2]}");
        static string Say(bool green) => green ? "green" : "RED";
    }

    static string Url(string at, string? fault) => at + "/look" + (fault is null ? "" : "?fault=" + Uri.EscapeDataString(fault));
    static async Task<byte[][]> ShootAsync(string at, string? fault)
    {
        var all = new List<byte[]>(); foreach (var (w, h) in new[] { (1280, 720), (390, 844) }) { await using var c = await Test.Browser.NewContextAsync(new() { ViewportSize = new() { Width = w, Height = h } }); var p = await c.NewPageAsync(); await p.GotoAsync(Url(at, fault)); all.Add(await p.ScreenshotAsync(new() { Animations = ScreenshotAnimations.Disabled })); }
        return [.. all];
    }

    /// <summary>How many pixels differ so much that somebody could see it, in percent.</summary>
    public static double Differ(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a); using var y = SKBitmap.Decode(b); if (x.Width != y.Width || x.Height != y.Height) return 100; var p = x.Pixels; var q = y.Pixels; long n = 0;
        for (var i = 0; i < p.Length; i++) if (Math.Abs(p[i].Red - q[i].Red) > 25 || Math.Abs(p[i].Green - q[i].Green) > 25 || Math.Abs(p[i].Blue - q[i].Blue) > 25) n++; return 100.0 * n / p.Length;
    }

    /// <summary>The same page, ten times. What moves?</summary>
    public static async Task AliveAsync()
    {
        await using var shop = new ShopFactory(); var at = shop.Start(); await using var c = await Test.Browser.NewContextAsync(new() { ViewportSize = new() { Width = 900, Height = 420 } });
        async Task Try(string name, PageScreenshotOptions o, string url = "/look?alive=1", bool clock = false)
        {
            var p = await c.NewPageAsync(); if (clock) await p.Clock.SetFixedTimeAsync(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)); await p.GotoAsync(at + url); await p.WaitForTimeoutAsync(300); byte[]? first = null; var differ = 0; double most = 0;
            for (var i = 0; i < 10; i++) { var s = await p.ScreenshotAsync(o); if (first is null) first = s; else { var d = Differ(first, s); if (d > 0) differ++; most = Math.Max(most, d); } await p.WaitForTimeoutAsync(330); }
            Console.WriteLine($"    {name,-52}{differ} of 9 differ from the first, at most {most:0.00} %"); await p.CloseAsync();
        }
        var time = (IPage p) => p.Locator("#now");
        await Try("just like that, with the cursor", new() { Caret = ScreenshotCaret.Initial }); await Try("just like that (Playwright hides the cursor)", new()); await Try("animations off", new() { Animations = ScreenshotAnimations.Disabled });
        await Try("animations off, and the clock stands still", new() { Animations = ScreenshotAnimations.Disabled }, clock: true); await Try("animations off, and the time is hidden by CSS", new() { Animations = ScreenshotAnimations.Disabled, Style = "#now{visibility:hidden}" });
        async Task<byte[]> Font(string? f) { var p = await c.NewPageAsync(); await p.GotoAsync(at + "/look" + (f is null ? "" : "?font=" + Uri.EscapeDataString(f))); var s = await p.ScreenshotAsync(); await p.CloseAsync(); return s; }
        Console.WriteLine($"    the same page in another font: {Differ(await Font(null), await Font("DejaVu Sans")):0.00} % of the pixels");
    }
}
