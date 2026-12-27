using System.Diagnostics;
using System.Globalization;
using System.Threading.RateLimiting;

// Somebody else's API allows 50 calls a second, and we need 48,000 articles. The API and the client are both in this program.
// Except for "burst", everything runs ten times as fast: one second here stands for ten, so the API really allows 500 a second, and an answer takes 5 ms instead of 50.
// dotnet run -c Release -- full | wait | pace | burst | three | less | people | restart
// And an old system that has a limit, but doesn't say so (NoLimit.cs): knee | after | scanner | feel | sum
const int Articles = 48_000, Changed = 467;
var Fast = 10;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var names = args.Length == 0 ? ["full", "wait", "pace", "burst", "three", "less", "people", "restart"] : args;

var gate = new object(); long window = 0; int used = 0, calls = 0, refused = 0; var clock = Stopwatch.StartNew(); var perSecond = new SortedDictionary<int, (int Ok, int No)>();
// Their limit, the way most people build it: count per second, and say no from the 51st on.
bool Allowed() { lock (gate) { var now = clock.ElapsedMilliseconds / (1000 / Fast); if (now != window) { (window, used) = (now, 0); } calls++; var ok = ++used <= 50; if (!ok) { refused++; } var s = (int)now; var p = perSecond.GetValueOrDefault(s); perSecond[s] = ok ? (p.Ok + 1, p.No) : (p.Ok, p.No + 1); return ok; } }
var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0"); var api = b.Build();
api.MapGet("/articles", async (HttpContext c, string? ids, string? changedSince) =>
{
    var ok = Allowed(); await Task.Delay(50 / Fast);
    if (!ok) { c.Response.StatusCode = 429; c.Response.Headers.RetryAfter = "1"; return; }
    await c.Response.WriteAsync(changedSince is null ? $"{ids!.Split(',').Length}" : $"{Changed}");
});
await api.StartAsync(); var url = new Uri(api.Urls.First());
using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 400 }) { BaseAddress = url };

void Fresh() { lock (gate) { calls = refused = used = 0; perSecond.Clear(); clock.Restart(); window = 0; } }
string Real(TimeSpan t) => t * Fast is var r && r.TotalMinutes >= 2 ? $"{r.TotalMinutes:0.0} min" : $"{r.TotalSeconds:0.0} s";
void Show(string what, TimeSpan took) => Console.WriteLine($"{what,-46} {calls,9:N0} calls, {refused,9:N0} refused, done after {Real(took)}");
void Seconds(int n) => Console.WriteLine($"    second by second, got through/refused: {string.Join("  ", perSecond.Take(n).Select(p => $"{p.Value.Ok}/{p.Value.No}"))}");

// One article, or a list of them, until it works.
async Task Get(string query, bool wait, RateLimiter? pace = null)
{
    while (true)
    {
        if (pace is not null) { using var lease = await pace.AcquireAsync(); }
        using var r = await http.GetAsync($"/articles?{query}"); if (r.IsSuccessStatusCode) { return; }
        if (wait) { await Task.Delay(r.Headers.RetryAfter!.Delta!.Value / Fast); }
    }
}
Task All(int n, int parallel, Func<int, Task> one) => Parallel.ForAsync(0, n, new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, _) => await one(i));
// Our own brake: so many a second, in small steps of five and not all at once.
RateLimiter Pace(double perSecondReal, int burst = 5) => new TokenBucketRateLimiter(new() { TokenLimit = Math.Max(1, burst), TokensPerPeriod = burst, ReplenishmentPeriod = TimeSpan.FromSeconds(burst / perSecondReal / Fast), QueueLimit = int.MaxValue, AutoReplenishment = true });

foreach (var job in names)
{
    Console.WriteLine($"\n== {job}"); Fresh(); var w = Stopwatch.StartNew();
    switch (job)
    {
        case "full": await All(Articles, 100, i => Get($"ids={i}", wait: false)); Show("100 at a time, and again at once", w.Elapsed); Seconds(5); break;
        case "wait": await All(Articles, 100, i => Get($"ids={i}", wait: true)); Show("100 at a time, and a second's pause when told", w.Elapsed); Seconds(12); break;
        case "pace": { using var p = Pace(45); await All(Articles, 20, i => Get($"ids={i}", wait: true, p)); Show("45 a second, in small steps", w.Elapsed); Seconds(12); break; }
        case "burst":
            Fast = 1;      // at the real speed: the timers of .NET are too coarse for tens of thousands of small steps
            foreach (var (rate, burst) in new[] { (45, 1), (45, 5), (45, 45), (50, 1), (60, 1) }) { Fresh(); w.Restart(); using var p = Pace(rate, burst); await Task.Delay(370); w.Restart(); await All(rate * 20, 100, i => Get($"ids={i}", wait: true, p)); Show($"{rate} a second, {(burst == 1 ? "evenly" : $"{burst} at once")}, for 20 seconds", w.Elapsed); }
            Fast = 10; break;
        case "three":
            foreach (var (what, rate) in new[] { ("three servers, each one thinks: 45 for me", 45.0), ("three servers, 15 for each", 15.0) }) { Fresh(); w.Restart(); await Task.WhenAll(Enumerable.Range(0, 3).Select(async s => { using var p = Pace(rate); await All(Articles / 3, 20, i => Get($"ids={s * Articles / 3 + i}", wait: true, p)); })); Show(what, w.Elapsed); Seconds(8); }
            break;
        case "less":
            { using var p = Pace(45); await All(Articles / 100, 20, i => Get($"ids={string.Join(',', Enumerable.Range(i * 100, 100))}", true, p)); Show("100 articles with each call", w.Elapsed); }
            { Fresh(); w.Restart(); using var p = Pace(45); await Get("changedSince=2026-05-03", true, p); Show($"only what's changed since yesterday ({Changed})", w.Elapsed); }
            break;
        case "people":
            foreach (var how in new[] { "in the same queue as the nightly job", "10 a second kept free for them" })
            {
                Fresh(); using var stop = new CancellationTokenSource(); using var all = Pace(45); using var night = Pace(35); using var people = Pace(10); var same = how.StartsWith("in the same");
                var running = Task.Run(async () => { try { await Parallel.ForAsync(0, Articles, new ParallelOptions { MaxDegreeOfParallelism = 200, CancellationToken = stop.Token }, async (i, _) => await Get($"ids={i}", true, same ? all : night)); } catch (OperationCanceledException) { } });
                await Task.Delay(1000); var waits = new List<double>(); var rnd = new Random(2);
                for (var i = 0; i < 40; i++) { await Task.Delay(rnd.Next(50, 350)); var one = Stopwatch.StartNew(); await Get("ids=4711", true, same ? all : people); waits.Add(one.Elapsed.TotalSeconds * Fast); }
                stop.Cancel(); await running; waits.Sort(); Console.WriteLine($"a person asks for one article, {how,-38} half wait up to {waits[20]:0.00} s, the slowest {waits[^1]:0.00} s; refused: {refused}");
            }
            break;
        case "restart":
            foreach (var (what, saved) in new[] { ("from the beginning", false), ("from the last bookmark, every 1,000", true) })
            {
                // Dies at 30,000. Only counting, no waiting: how many calls does it take all in all?
                Console.WriteLine($"stopped after 30,000 of {Articles:N0}, then {what,-38} {30_000 + (Articles - (saved ? 30_000 / 1000 * 1000 : 0)):N0} calls, {(30_000 + (Articles - (saved ? 30_000 : 0))) / 45.0 / 60:0.0} minutes at 45 a second");
            }
            break;
        case "knee": await NoLimit.Knee(); break;
        case "after": await NoLimit.After(); break;
        case "scanner": await NoLimit.Scanner(); break;
        case "feel": await NoLimit.Feel(); break;
        case "sum": NoLimit.Sum(); break;
        default: Console.WriteLine($"don't know '{job}'"); break;
    }
}
await api.StopAsync();
