// Who gets woken up, and for what? A month of a shop, minute by minute, and four ways to decide when the phone rings.
// The month comes from a model: a day curve, chance failures, a lot of things that nobody noticed, and five that customers felt.
// The rules are real, and all of them see the same month.
//   dotnet run -c Release            the month
//   dotnet run -c Release -- night   the night from Wednesday to Thursday, every 20 minutes
//   dotnet run -c Release -- budget  what's left of the month's allowance after each disturbance, and how fast it burned
const int Day = 1440, N = 30 * Day;                                  // day 0 is a Monday
int At(int day, int hour, int minute = 0) => day * Day + hour * 60 + minute;

// what the customers felt: from, to, share of the requests that failed
Incident[] incidents =
[
    new("payment is down", At(3, 3, 10), At(3, 7, 5), .08),
    new("everything is down", At(10, 20, 15), At(10, 20, 27), 1),
    new("one server of many", At(16, 10), At(17, 12), .009),
    new("one function of many", At(23, 9), At(26, 9), .0025),
    new("a bad release", At(7, 13), At(7, 13, 1), .3),
];

var random = new Random(7);
int[] requests = new int[N], failed = new int[N], cpu = new int[N], memory = new int[N], restarts = new int[N], queue = new int[N];
for (var t = 0; t < N; t++)
{
    int day = t / Day, minute = t % Day; var hour = minute / 60.0;
    var crowd = Math.Pow((1 - Math.Cos((hour - 4) / 24 * 2 * Math.PI)) / 2, 1.5);                  // least at 4:00, most at 16:00
    requests[t] = Chance(20 + 580 * crowd);
    var share = .0002 + incidents.Where(i => t >= i.From && t < i.To).Sum(i => i.Share);
    failed[t] = Math.Min(requests[t], Chance(requests[t] * share));

    // and what nobody felt
    cpu[t] = (int)(8 + 50 * crowd + random.Next(-2, 3));
    if (minute is >= 125 and < 150) cpu[t] = 97;                                                    // the backup, every night at 2:05
    if (day % 7 == 0 && minute is >= 360 and < 400) cpu[t] = 99;                                    // the weekly report
    memory[t] = minute is >= 1410 and < 1430 ? 88 : 60 + (int)hour / 2;                             // full before midnight, then it's tidied up
    if (minute == 270 || day % 7 is 1 or 3 && minute == 840) restarts[t] = 1;                       // one is restarted on purpose at 4:30, and releases
    queue[t] = day % 7 is 1 or 4 && minute is >= 300 and < 320 ? 5000 : random.Next(0, 9);          // the newsletter, early in the morning
    if (day % 3 == 1 && minute is >= 90 and < 100) failed[t] += Math.Min(2, 1 + random.Next(0, 2)); // somebody is trying out addresses
}

long[] sumRequests = Sums(requests), sumFailed = Sums(failed);
double Share(int t, int minutes) { var from = Math.Max(0, t + 1 - minutes); var all = sumRequests[t + 1] - sumRequests[from]; return all == 0 ? 0 : (double)(sumFailed[t + 1] - sumFailed[from]) / all; }
bool For5(int t, Func<int, bool> now) => t >= 4 && Enumerable.Range(t - 4, 5).All(now);

// one failed request in a thousand is allowed. How many times faster than that are we going?
const double Allowed = .001;
double Speed(int t, int minutes) => Share(t, minutes) / Allowed;

Rule[] before =
[
    new("CPU above 80 %, 5 minutes", t => For5(t, x => cpu[x] > 80)),
    new("memory above 85 %, 5 minutes", t => For5(t, x => memory[x] > 85)),
    new("one was restarted", t => restarts[t] > 0),
    new("queue above 1,000, 5 minutes", t => For5(t, x => queue[x] > 1000)),
    new("5 failed requests in 5 minutes", t => Failed(t, 5) >= 5, SeesFailures: true),
];

if (args is ["night"])
{
    Console.WriteLine("  time   requests   failed   CPU   rings");
    var rings = before.SelectMany(b => Rings(b).Select(t => (t, b.Name))).ToList();
    for (var t = At(3, 1); t <= At(3, 8); t += 20)
        Console.WriteLine($"  {Clock(t)}  {requests[t..(t + 20)].Average(),8:0}   {(double)failed[t..(t + 20)].Sum() / requests[t..(t + 20)].Sum(),6:0.0%}   {cpu[t..(t + 20)].Average(),3:0}   {string.Join(", ", rings.Where(r => r.t >= t && r.t < t + 20).Select(r => $"{Clock(r.t)} {r.Name}"))}");
    Console.WriteLine($"\n  since Monday: {string.Join(", ", rings.Where(r => r.t < At(3, 7, 5)).OrderBy(r => r.t).Select(r => $"{Clock(r.t)} {r.Name}"))}");
    return;
}

if (args is ["budget"])
{
    var allowed = sumRequests[N] * Allowed;
    double Left(int t) => 1 - sumFailed[t] / allowed;
    Console.WriteLine($"  allowed in this month: {allowed:N0}\n  {"",-38}{"left before",12}{"after",8}{"requests",10}{"failed",9}{"speed",8}");
    foreach (var i in incidents.OrderBy(i => i.From))
        Console.WriteLine($"  {$"day {i.From / Day + 1,2}, {Clock(i.From)[4..]} {i.Name}",-38}{Left(i.From),12:0%}{Left(i.To),8:0%}{allowed - sumFailed[i.To],10:N0}{sumFailed[i.To] - sumFailed[i.From],9:N0}{Share(i.To - 1, i.To - i.From) / Allowed,8:0.0}");
    var empty = Enumerable.Range(0, N).First(t => Left(t + 1) <= 0);
    Console.WriteLine($"  used up on day {empty / Day + 1} at {Clock(empty)[4..]}; at the end of the month {Left(N):0%}");
    Console.WriteLine($"  the usual few, all month long: {(sumFailed[N] - incidents.Sum(i => sumFailed[i.To] - sumFailed[i.From])) / allowed:0%}");
    return;
}

Console.WriteLine($"a month: {sumRequests[N]:N0} requests, {sumFailed[N]:N0} failed. One in a thousand is allowed: {sumRequests[N] * Allowed:N0}\n");

// a page: 14.4 times too fast for an hour (that's 2 % of the month), or 6 times too fast for six hours (5 %). And still going on
bool Page(int t) => Speed(t, 60) >= 14.4 && Speed(t, 5) >= 14.4 || Speed(t, 360) >= 6 && Speed(t, 30) >= 6;
// a ticket: for three days faster than allowed (10 %)
bool Ticket(int t) => Speed(t, 3 * Day) >= 1 && Speed(t, 360) >= 1;

Rule[] after = [new("more than 1 % failed, 5 minutes", t => For5(t, x => Share(x, 1) > .01), true), new("the month's allowance, two windows", Page, true), new("… and a ticket for the slow ones", Ticket, true)];

Console.WriteLine($"  {"",-36}{"rang",6}{"at night",10}{"for real",10}");
foreach (var rule in before) Console.WriteLine($"  {rule.Name,-36}{Counts(rule)}");
Console.WriteLine($"  {"all five",-36}{before.Sum(b => Rings(b).Count),6}{before.Sum(b => Rings(b).Count(Night)),10}{before.Sum(ForReal),10}\n");
foreach (var rule in after) Console.WriteLine($"  {rule.Name,-36}{Counts(rule)}");

Console.WriteLine($"\n  {"it rings after",-37}{"5 failed",10}{"over 1 %",11}{"allowance",11}{"ticket",9}   of the allowance");
foreach (var i in incidents)
{
    var length = i.To - i.From < 60 ? $"{i.To - i.From} min" : $"{(i.To - i.From) / 60.0:0.#} h";
    var first = ((Rule[])[before[4], .. after]).Select(rule => Rings(rule).Where(t => t >= i.From && t < i.To + 60).Select(t => (int?)(t - i.From)).FirstOrDefault() is int m ? m < 120 ? $"{m} min" : $"{m / 60.0:0.0} h" : "never").ToArray();
    Console.WriteLine($"  {$"{i.Name}, {i.Share * 100:0.##} % for {length}",-37}{first[0],10}{first[1],11}{first[2],11}{first[3],9}   {(sumFailed[i.To] - sumFailed[i.From]) / (sumRequests[N] * Allowed),5:0%}");
}
if (args is ["when"]) foreach (var rule in after[1..]) Console.WriteLine($"\n  {rule.Name}: {string.Join(", ", Rings(rule).Select(t => $"day {t / Day + 1} {Clock(t)}"))}");

string Counts(Rule rule) => $"{Rings(rule).Count,6}{Rings(rule).Count(Night),10}{ForReal(rule),10}";
int ForReal(Rule rule) => rule.SeesFailures ? Rings(rule).Count(t => incidents.Any(i => t >= i.From && t < i.To + 60)) : 0;

// it rings when the condition begins to hold, and not again until it has been quiet for 30 minutes
List<int> Rings(Rule rule)
{
    var rings = new List<int>(); var last = -1000;
    for (var t = 0; t < N; t++) if (rule.When(t)) { if (t - last > 30) rings.Add(t); last = t; }
    return rings;
}

bool Night(int t) => t % Day is < 7 * 60 or >= 22 * 60;
long Failed(int t, int minutes) => sumFailed[t + 1] - sumFailed[Math.Max(0, t + 1 - minutes)];
string Clock(int t) => $"{"Mon Tue Wed Thu Fri Sat Sun".Split(' ')[t / Day % 7]} {t % Day / 60:00}:{t % 60:00}";
long[] Sums(int[] values) { var s = new long[values.Length + 1]; for (var i = 0; i < values.Length; i++) s[i + 1] = s[i] + values[i]; return s; }
int Chance(double mean)                                               // Poisson: so many come by chance
{
    if (mean <= 0) return 0;
    if (mean > 40) return Math.Max(0, (int)Math.Round(mean + Math.Sqrt(mean) * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble())));
    double limit = Math.Exp(-mean), p = 1; var k = 0;
    do { k++; p *= random.NextDouble(); } while (p > limit);
    return k - 1;
}

record Incident(string Name, int From, int To, double Share);
record Rule(string Name, Func<int, bool> When, bool SeesFailures = false);
