/// <summary>Two servers, two logs, two clocks. How far apart are they, worked out from the logs alone? The calls are made up, the formula is the one of NTP.</summary>
static class Clocks
{
    record Call(DateTime Sent, DateTime Got, DateTime Answered, DateTime Back);   // the first and the last by the portal's clock, the two in between by the clock of the old system

    public static Task Run()
    {
        var random = new Random(7); var wrong = TimeSpan.FromSeconds(-220.4); var at = new DateTime(2026, 10, 6, 5, 0, 0, DateTimeKind.Utc); var calls = new List<Call>();
        for (var i = 0; i < 400; i++)
        {
            at = at.AddSeconds(random.Next(5, 45)); double Way() => 3 + Math.Exp(random.NextDouble() * 3.4); var there = at.AddMilliseconds(Way()); var done = there.AddMilliseconds(random.Next(40, 320)); var back = done.AddMilliseconds(Way());
            calls.Add(new(at, there + wrong, done + wrong, back));
        }
        static double Offset(Call c) => ((c.Got - c.Sent) + (c.Answered - c.Back)).TotalSeconds / 2; var sorted = calls.Select(Offset).Order().ToArray(); var median = sorted[sorted.Length / 2];
        Console.WriteLine($"{calls.Count} calls that are in both logs, the other clock is really {wrong.TotalSeconds} s off"); Console.WriteLine($"   put together by time: in {calls.Count(c => c.Answered < c.Sent)} of {calls.Count} the answer comes before the question");
        Console.WriteLine($"   from one call: {Offset(calls[0]):N3} s; the worst one: {sorted.MaxBy(o => Math.Abs(o - wrong.TotalSeconds)):N3} s; the middle one of all: {median:N3} s"); var by = TimeSpan.FromSeconds(-median);
        Console.WriteLine($"   put right by {median:N3} s: answer before the question in {calls.Count(c => c.Answered + by < c.Sent)}, got before it was sent in {calls.Count(c => c.Got + by < c.Sent)}");
        var x = calls[0]; Console.WriteLine($"   the first: sent {x.Sent:HH:mm:ss.fff}, got {x.Got:HH:mm:ss.fff}, answered {x.Answered:HH:mm:ss.fff}, back {x.Back:HH:mm:ss.fff}"); return Task.CompletedTask;
    }
}
