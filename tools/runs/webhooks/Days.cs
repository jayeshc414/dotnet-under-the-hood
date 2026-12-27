/// <summary>A customer's server is away for a while. Which messages get through, and when? Only arithmetic, no clock.</summary>
static class Days
{
    public static readonly TimeSpan[] Minute = [TimeSpan.Zero, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];
    /// <summary>The example of Standard Webhooks: ten attempts, the last one after 75 hours and 35 minutes.</summary>
    public static readonly TimeSpan[] Standard = [.. new[] { 0, 5 / 3600.0, 5 / 60.0, 0.5, 2, 5, 10, 14, 20, 24 }.Aggregate(new List<double>(), (l, d) => [.. l, (l.Count == 0 ? 0 : l[^1]) + d]).Select(TimeSpan.FromHours)];

    /// <summary>One message every ten minutes while the server is away. When does each of them arrive, counted from the moment it's back?</summary>
    public static (int All, int Lost, TimeSpan Middle, TimeSpan Last) Out(TimeSpan away, TimeSpan[] attempts)
    {
        var after = new List<TimeSpan>(); int all = 0, lost = 0;
        for (var t = TimeSpan.Zero; t < away; t += TimeSpan.FromMinutes(10), all++) { var hit = attempts.Select(a => t + a).FirstOrDefault(x => x >= away, TimeSpan.MinValue); if (hit == TimeSpan.MinValue) { lost++; } else { after.Add(hit - away); } }
        after.Sort(); return (all, lost, after.Count == 0 ? default : after[after.Count / 2], after.Count == 0 ? default : after[^1]);
    }

    public static void Run()
    {
        Console.WriteLine($"the attempts of the standard's example, after: {string.Join(", ", Standard.Select(a => $"{(int)a.TotalHours}:{a.Minutes:00}:{a.Seconds:00}"))}");
        foreach (var (what, hours) in new[] { ("a restart, 1 minute", 1 / 60.0), ("a night, 8 hours", 8), ("Friday 18:00 to Monday 8:00", 62), ("Christmas, 5 days", 120) })
        {
            foreach (var (name, plan) in new[] { ("three times within a minute", Minute), ("ten times in three days", Standard) })
            {
                var r = Out(TimeSpan.FromHours(hours), plan);
                Console.WriteLine($"{what,-28} {name,-28} {r.All,4} messages, {r.Lost,4} lost{(r.Lost < r.All ? $", half of the others within {r.Middle.TotalHours,5:0.0} h after it's back, the last after {r.Last.TotalHours,5:0.0} h" : "")}");
            }
        }
    }
}
