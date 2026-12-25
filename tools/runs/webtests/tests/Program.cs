// Runs behind "Testing a web app": dotnet run -c Release -- [levels|faults|selectors|waiting|data|signin]
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Shop;
using Shop.Client;
using static Microsoft.Playwright.Assertions;

const string Address = "http://localhost:8097";
var chromium = Environment.GetEnvironmentVariable("CHROMIUM") ?? "/opt/pw-browsers/chromium";
using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { ExecutablePath = chromium });
SetDefaultExpectTimeout(3000);

// ---- one test for each level, all of the same thing: Ada orders a kettle for 100 € and gets 10 % off
Task Unit() { Check(Discount.For(100) == 10, "a discount from 100 € on"); return Task.CompletedTask; }

async Task Component()
{
    await using var context = new BunitContext();
    context.Services.AddSingleton<IOrders>(new FakeOrders());
    var basket = context.Render<Basket>();
    await basket.Find("button").ClickAsync();
    basket.WaitForAssertion(() => Check(basket.Find("[role=status]").TextContent == "Thank you! 90.00 €", "the thank-you"), TimeSpan.FromSeconds(.3));
}

async Task Api(WebApplicationFactory<OrderStore> factory, HttpClient ada)
{
    using var stranger = factory.CreateClient(new() { AllowAutoRedirect = false });
    using var refused = await stranger.PostAsJsonAsync(Routes.Orders, new { amount = 100 });
    Check(refused.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Redirect, $"a stranger is refused, not {(int)refused.StatusCode}");
    using var response = await ada.PostAsJsonAsync(Routes.Orders, new { amount = 100 });
    Check(response.IsSuccessStatusCode, $"an order is accepted, not {(int)response.StatusCode}");
    Check((await response.Content.ReadFromJsonAsync<OrderResult>())!.Total == 90, "10 % off");
}

async Task<HttpClient> Ada(WebApplicationFactory<OrderStore> factory)
{
    var ada = factory.CreateClient();
    await ada.PostAsync("/signin", new FormUrlEncodedContent([new("name", "ada"), new("password", "secret")]));
    return ada;
}

async Task Browser(IBrowserContext signedIn)
{
    var page = await signedIn.NewPageAsync();
    try
    {
        await page.GotoAsync(Address);
        await page.GetByRole(AriaRole.Button, new() { Name = "Order" }).ClickAsync(new() { Timeout = 4000 });
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Thank you! 90.00 €");
    }
    finally { await page.CloseAsync(); }
}

var jobs = new Dictionary<string, Func<Task>>
{
    // ---- what one test costs on each level
    ["levels"] = async () =>
    {
        await using var factory = Factory();
        await WithServer("", async () =>
        {
            var context = await SignedIn(); using var ada = await Ada(factory);
            foreach (var (name, times, test) in new (string, int, Func<Task>)[] { ("unit", 100000, Unit), ("component", 200, Component), ("API", 100, () => Api(factory, ada)), ("browser", 20, () => Browser(context)) })
            {
                var first = Stopwatch.StartNew(); await test(); var cold = first.Elapsed.TotalMilliseconds;
                var list = new List<double>(); for (var i = 0; i < times; i++) { var t = Stopwatch.GetTimestamp(); await test(); list.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
                list.Sort(); Console.WriteLine($"{name,-10} first {cold,8:0.0} ms, then {list[list.Count / 2],9:0.0000} ms each");
            }
        });
    },
    // ---- seven faults, one at a time: which level notices?
    ["faults"] = async () =>
    {
        foreach (var fault in new[] { "", "limit", "click", "stranger", "service", "address", "banner", "policy" })
        {
            Fault.Now = fault; var line = new List<string>();
            line.Add(await Notices(Unit)); line.Add(await Notices(Component));
            await using (var factory = Factory(fault)) { using var ada = await Ada(factory); line.Add(await Notices(() => Api(factory, ada))); }
            await WithServer(fault, async () => { var context = await SignedIn(); line.Add(await Notices(() => Browser(context))); });
            Console.WriteLine($"{(fault == "" ? "no fault" : fault),-10} unit {line[0]} | component {line[1]} | API {line[2]} | browser {line[3]}");
        }
        Fault.Now = "";
    },
    // ---- the HTML gets tidied up, and then somebody makes a mistake
    ["selectors"] = async () =>
    {
        var page = await browser.NewPageAsync();
        foreach (var (name, html) in new[] { ("as it was", """<div class="card"><p>Kettle</p><div><button class="btn btn-primary" data-testid="order" onclick="ok()">Order</button></div></div>"""),
            ("tidied up", """<section class="basket"><p>Kettle</p><button class="button" data-testid="order" onclick="ok()">Order</button></section>"""),
            ("a div as button", """<section class="basket"><p>Kettle</p><div class="button" data-testid="order" onclick="ok()">Order</div></section>"""),
            ("no text, only an icon", """<section class="basket"><p>Kettle</p><button class="button" data-testid="order" onclick="ok()"><svg width="16" height="16"></svg></button></section>""") })
        {
            var line = new List<string>();
            foreach (var (how, find) in new (string, Func<ILocator>)[] { ("CSS path", () => page.Locator(".card > div > button.btn-primary")), ("test id", () => page.GetByTestId("order")), ("role and name", () => page.GetByRole(AriaRole.Button, new() { Name = "Order" })) })
            {
                await page.SetContentAsync($"<script>function ok(){{document.querySelector('output').textContent='ok'}}</script>{html}<output></output>");
                line.Add($"{how} {await Notices(async () => { await find().ClickAsync(new() { Timeout = 700 }); await Expect(page.Locator("output")).ToHaveTextAsync("ok"); })}");
            }
            Console.WriteLine($"{name,-22} {string.Join(" | ", line)}");
        }
    },
    // ---- a hundred answers that take differently long: sleep, or wait for what you want to see?
    ["waiting"] = async () => await WithServer("", async () =>
    {
        var random = new Random(7); var delays = Enumerable.Range(0, 100).Select(_ => (int)Math.Clamp(250 * Math.Exp(.8 * Normal(random)), 40, 2600)).ToArray(); var sorted = delays.Order().ToArray();
        Console.WriteLine($"the answers: median {sorted[50]} ms, 95 of 100 within {sorted[94]} ms, slowest {sorted[^1]} ms");
        foreach (var (name, wait) in new (string, Func<IPage, Task>)[] { ("sleep 0.5 s", _ => Task.Delay(500)), ("sleep 1 s", _ => Task.Delay(1000)), ("sleep 3 s", _ => Task.Delay(3000)), ("wait for it", p => Expect(p.GetByRole(AriaRole.Status)).ToHaveTextAsync("Saved")) })
        {
            var failed = 0; var spent = 0.0; var gate = new SemaphoreSlim(8);
            await Task.WhenAll(delays.Select(async ms =>
            {
                await gate.WaitAsync();
                try
                {
                    await using var context = await browser.NewContextAsync(); var page = await context.NewPageAsync(); await page.GotoAsync($"{Address}/slow?ms={ms}");
                    var t = Stopwatch.GetTimestamp(); await page.GetByRole(AriaRole.Button).ClickAsync(); await wait(page);
                    var ok = await page.GetByRole(AriaRole.Status).TextContentAsync() == "Saved"; lock (delays) { if (!ok) { failed++; } spent += Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
                }
                finally { gate.Release(); }
            }));
            Console.WriteLine($"{name,-12} {failed,3} of 100 fail, {spent / 100,6:0} ms each, {spent / 1000,5:0} s for all");
        }
    }),
    // ---- tests side by side, with one customer for all, or one for each
    ["data"] = async () => await WithServer("", async () =>
    {
        using var http = new HttpClient { BaseAddress = new Uri(Address) };
        async Task<bool> Test(string customer) { await http.DeleteAsync($"/api/orders/{customer}"); await Task.Delay(Random.Shared.Next(5, 25)); await http.PostAsync($"/api/orders/{customer}", null); await Task.Delay(Random.Shared.Next(5, 25)); return (await http.GetFromJsonAsync<OrderResult[]>($"/api/orders/{customer}"))!.Length == 1; }
        foreach (var (name, side, customer) in new (string, int, Func<int, string>)[] { ("one after the other, all as Ada", 1, _ => "ada"), ("four at a time, all as Ada", 4, _ => "ada"), ("four at a time, each with a new customer", 4, i => $"customer-{Guid.NewGuid():N}") })
        {
            var rounds = new List<int>();
            for (var round = 0; round < 3; round++) { var failed = 0; await Parallel.ForEachAsync(Enumerable.Range(0, 100), new ParallelOptions { MaxDegreeOfParallelism = side }, async (i, _) => { if (!await Test(customer(i))) { Interlocked.Increment(ref failed); } }); rounds.Add(failed); }
            Console.WriteLine($"{name,-42} {string.Join(", ", rounds)} of 100 fail");
        }
    }),
    // ---- signing in for every test, or once
    ["signin"] = async () => await WithServer("", async () =>
    {
        var state = await State();
        async Task<double> Run(bool form) { var t = Stopwatch.GetTimestamp(); await using var context = await browser.NewContextAsync(new() { StorageState = form ? null : state }); if (form) { await SignIn(context); } await Browser(context); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        await Run(true); await Run(false);
        foreach (var form in new[] { true, false }) { var list = new List<double>(); for (var i = 0; i < 15; i++) { list.Add(await Run(form)); } list.Sort(); Console.WriteLine($"{(form ? "through the form" : "with the saved state"),-22} {list[7]:0} ms for a test"); }
        var one = Stopwatch.StartNew(); await State(); Console.WriteLine($"saving the state once: {one.ElapsedMilliseconds} ms");
    }),
};

// ---- since .NET 10 the test factory can open a real port, so a browser can visit the app inside the test process
jobs["kestrel"] = async () =>
{
    await using var factory = new WebApplicationFactory<OrderStore>().WithWebHostBuilder(b => b.UseContentRoot(Path.Combine(AppContext.BaseDirectory, "../../../../server")));
    factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0)); factory.StartServer();
    using var client = factory.CreateClient(); Console.WriteLine(client.BaseAddress);
    await using var context = await browser.NewContextAsync(); var page = await context.NewPageAsync(); await page.GotoAsync($"{client.BaseAddress}signin"); Console.WriteLine($"the sign-in page: {await page.GetByRole(AriaRole.Button).TextContentAsync()}");
    await page.GotoAsync($"{client.BaseAddress}"); Console.WriteLine($"the app: {await Notices(() => Expect(page.GetByRole(AriaRole.Button, new() { Name = "Order" })).ToBeVisibleAsync())}");
};

foreach (var name in args.Length > 0 ? args : [.. jobs.Keys]) { Console.WriteLine($"== {name}"); await jobs[name](); }

// ---- helpers
static void Check(bool ok, string what) { if (!ok) { throw new InvalidOperationException($"expected {what}"); } }
static async Task<string> Notices(Func<Task> test) { try { await test(); return "–"; } catch (Exception e) { return $"NOTICED ({e.Message.Split('\n')[0][..Math.Min(60, e.Message.Split('\n')[0].Length)]})"; } }
static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
static WebApplicationFactory<OrderStore> Factory(string fault = "") => new WebApplicationFactory<OrderStore>().WithWebHostBuilder(b => b.UseContentRoot(Path.Combine(AppContext.BaseDirectory, "../../../../server")).UseSetting("fault", fault));

async Task SignIn(IBrowserContext context)
{
    var page = await context.NewPageAsync(); await page.GotoAsync($"{Address}/signin");
    await page.GetByLabel("Name").FillAsync("ada"); await page.GetByLabel("Password").FillAsync("secret");
    await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync(); await page.WaitForURLAsync($"{Address}/"); await page.CloseAsync();
}
async Task<string> State() { await using var context = await browser.NewContextAsync(); await SignIn(context); return await context.StorageStateAsync(); }
async Task<IBrowserContext> SignedIn() => await browser.NewContextAsync(new() { StorageState = await State() });

// The published app as a process of its own, as it runs in production.
static async Task WithServer(string fault, Func<Task> work)
{
    var folder = Path.Combine(AppContext.BaseDirectory, "../../../../publish");
    using var server = Process.Start(new ProcessStartInfo("dotnet", ["server.dll", "--urls", Address, "--fault", fault]) { WorkingDirectory = folder, RedirectStandardOutput = true })!;
    try { while (await server.StandardOutput.ReadLineAsync() is { } line && !line.Contains("Now listening")) { } await work(); }
    finally { server.Kill(); await server.WaitForExitAsync(); }
}

internal sealed class FakeOrders : IOrders { public Task<OrderResult> PlaceAsync(decimal amount) => Task.FromResult(new OrderResult(1, 90)); }
