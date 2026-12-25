using Cronos;

namespace Background;

/// <summary>Every day at 02:30 in Berlin. One night in March has no 02:30, one in October has two.</summary>
public static class Nights
{
    public static Task RunAsync()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        string Show(DateTimeOffset t) { var l = TimeZoneInfo.ConvertTime(t, berlin); return $"{l:ddd dd MMM HH:mm} (UTC{l.Offset.Hours:+0})"; }
        foreach (var (name, from) in new[] { ("March 2027, the clock jumps from 2 to 3", new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero)), ("October 2027, the hour from 2 to 3 comes twice", new DateTimeOffset(2027, 10, 30, 12, 0, 0, TimeSpan.Zero)) })
        {
            Console.WriteLine($"  {name}");
            var quartz = new Quartz.CronExpression("0 30 2 * * ?", berlin); var cronos = CronExpression.Parse("30 2 * * *");
            var q = new List<string>(); DateTimeOffset? t = from; for (var i = 0; i < 3; i++) { t = quartz.GetNextValidTimeAfter(t!.Value); q.Add(Show(t!.Value)); }
            var h = new List<string>(); t = from; for (var i = 0; i < 3; i++) { t = cronos.GetNextOccurrence(t!.Value, berlin); h.Add(Show(t!.Value)); }
            var every = CronExpression.Parse("*/30 * * * *"); var n = 0; t = TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTime(from, berlin).Date.AddDays(1), berlin); var end = TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTime(from, berlin).Date.AddDays(2), berlin);
            while (true) { t = every.GetNextOccurrence(t!.Value, berlin, inclusive: n == 0); if (t is null || t.Value >= end) break; n++; }
            Console.WriteLine($"    Quartz: {string.Join(", ", q)}"); Console.WriteLine($"    Cronos (Hangfire): {string.Join(", ", h)}");
            // by hand: today's date plus one, half past two, and "every 24 hours"
            var local = TimeZoneInfo.ConvertTime(from, berlin).Date.AddDays(1).AddHours(2.5);
            string hand; try { hand = Show(new DateTimeOffset(local, berlin.GetUtcOffset(local))) + $", IsInvalidTime {berlin.IsInvalidTime(local)}, IsAmbiguousTime {berlin.IsAmbiguousTime(local)}, ConvertTimeToUtc: "; try { hand += TimeZoneInfo.ConvertTimeToUtc(local, berlin).ToString("HH:mm"); } catch (ArgumentException e) { hand += e.GetType().Name; } } catch (Exception e) { hand = e.GetType().Name; }
            Console.WriteLine($"    by hand: {hand}");
            var first = TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTime(from, berlin).Date.AddHours(2.5), berlin);
            Console.WriteLine($"    every 24 hours: {string.Join(", ", Enumerable.Range(0, 3).Select(i => Show(new DateTimeOffset(first.AddHours(24 * (i + 1)), TimeSpan.Zero))))}");
            Console.WriteLine($"    every half hour on that day: {n} times");
        }
        return Task.CompletedTask;
    }
}
