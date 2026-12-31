using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Models about looking for a fault from a distance. Both are checked against tools/runs/afar.</summary>
public static partial class SimModels
{
    /// <summary>
    /// <paramref name="n"/> settings differ, and it only breaks if all of <paramref name="needed"/> (1 to n) are theirs. Takes the first half of theirs, looks whether it breaks,
    /// takes half of the rest, and so on, until one of them is found. Then the same again, until nothing's missing.
    /// </summary>
    /// <returns>For each try: whether it was broken. The first one is a check with all of theirs or with what's been found so far.</returns>
    public static List<bool> Halves(int n, params int[] needed)
    {
        var (tries, found, rest) = (new List<bool>(), new List<int>(), n);
        while (true)
        {
            var broken = needed.All(found.Contains);
            tries.Add(broken);
            if (broken) { return tries; }
            var (works, breaks) = (0, rest);
            while (breaks - works > 1)
            {
                var half = (works + breaks) / 2;
                broken = needed.All(x => x <= half || found.Contains(x));
                tries.Add(broken);
                if (broken) { breaks = half; } else { works = half; }
            }
            found.Add(breaks);
            rest = breaks - 1;
        }
    }

    private static SimSpec Narrowing(IReadOnlyDictionary<string, double> v)
    {
        var (n, together, each) = (Whole(v, "n", 32), Whole(v, "together", 2), Whole(v, "each", 10));
        int[] needed = [.. new[] { 0.75, 0.28, 0.5 }.Take(together).Select(p => Math.Clamp((int)Math.Round(p * n), 1, n)).Distinct()];
        var tries = Halves(n, needed);
        var (slow, fast) = (n * each, tries.Count * each);
        var hours = slow >= 180;
        double Scale(double minutes) => hours ? minutes / 60.0 : minutes;
        static string Clock(int minutes) => minutes < 120 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:00}";
        var to = NiceEnd(Scale(Math.Max(slow, fast)) * 1.04);
        const int height = 78, tall = 108;
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "How long you’re on the phone", Tone = "blue", Icon = "phone", Axis = new SimAxis { To = to, Step = NiceStep(to), Unit = hours ? "h" : "min", Rows = ["yours, and one of theirs each time", "theirs, and one of yours each time", "always the half"] }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 62 + 3 * height, TX = 10, TY = 144, TW = 580, TH = 68 + 3 * tall }],
            Actors = [new SimActor { Id = "a", Kind = "bar", Tone = together == 1 ? "green" : "red", Label = together == 1 ? "one is it" : $"{n} × fine" }, new SimActor { Id = "b", Kind = "bar", Tone = "amber", Label = together == 1 ? "one is it" : $"{needed.Length} of {n}" }],
            Counters = [new SimCounter { Id = "one", Label = "One after the other", Value = "…" }, new SimCounter { Id = "half", Label = "Always the half", Value = "…" }],
        };
        spec.Keys.Add(new SimKey { Ms = 4700, Caption = $"**{n}** settings are different at their place. {(together == 1 ? "One of them breaks it." : $"It takes **{needed.Length}** of them together to break it, but you don’t know that yet.")} Each try means: change it, start again, look. That takes {Plural(each, "minute")}." });
        spec.Keys.Add(new SimKey
        {
            Ms = 5200, Set = { ["a"] = new SimState { In = "t", Slot = 0, Span = [0, Scale(slow)], State = together == 1 ? "done" : "failed" } }, Counters = { ["one"] = Clock(slow) }, Tones = { ["one"] = slow > 90 ? "risk" : "warn" },
            Caption = together == 1 ? $"You take your own settings, and one of theirs each time. After {n} tries at the most, you have it: **{Clock(slow)}**." : $"You take your own settings, and one of theirs each time. {n} tries, and it’s **fine each time**. After {Clock(slow)}, you’d swear that none of them has anything to do with it.",
        });
        spec.Keys.Add(new SimKey { Ms = 4700, Set = { ["b"] = new SimState { In = "t", Slot = 1, Span = [0, Scale(slow)] } }, Caption = $"The other way round: theirs, and one of yours each time. {(together == 1 ? "That finds it, too, and takes just as long." : $"Now each of the {needed.Length} makes it go away. You’ve found them, but it takes {n} tries again.")}" });
        var key = new SimKey { Ms = 6200, Counters = { ["half"] = Clock(fast) }, Tones = { ["half"] = "ok" } };
        for (var i = 0; i < tries.Count; i++)
        {
            spec.Actors.Add(new SimActor { Id = $"h{i}", Kind = "bar", Tone = tries[i] ? "red" : "green" });
            key.Set[$"h{i}"] = new SimState { In = "t", Slot = 2, Span = [Scale(i * each), Scale(each) * 0.94], State = tries[i] ? "failed" : "done" };
        }
        key.Caption = $"Now half of theirs at once. Fine (green)? Then it’s about the other half. Broken (red)? Then this half is enough. That takes **{tries.Count} tries**, or {Clock(fast)}.";
        spec.Keys.Add(key);
        spec.Keys.Add(new SimKey { Ms = 4800, Caption = n < 12 ? "With so few, it hardly matters. Now set it to 128 differences." : $"Twice as many differences cost only {(needed.Length == 1 ? "one more try" : $"{needed.Length} more tries")} here, and {n} more there. So it’s worth making the list complete, instead of guessing." });
        return spec;
    }

    /// <summary>What one question costs next to the database, in milliseconds: the work itself and a very short way. Measured.</summary>
    private const double Here = 0.6;

    /// <summary>How long a page takes that asks <paramref name="asks"/> questions, <paramref name="together"/> at the same time, if a question and its answer take <paramref name="way"/> milliseconds.</summary>
    public static double PageTime(int asks, double way, int together) => Math.Ceiling(asks / (double)together) * way;

    private static SimSpec FarAway(IReadOnlyDictionary<string, double> v)
    {
        var (asks, way, together) = (Whole(v, "asks", 401), Whole(v, "way", 10), Whole(v, "together", 1));
        var (near, far) = (PageTime(asks, Here, together), PageTime(asks, way, together));
        var slow = far >= 3000;
        double Scale(double ms) => slow ? ms / 1000 : ms;
        static string Time(double ms) => ms < 10 ? ms.ToString("0.#", CultureInfo.InvariantCulture) + " ms" : ms < 1000 ? $"{ms:0} ms" : (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s";
        var to = NiceEnd(Scale(Math.Max(far, 2 * way)) * 1.04);
        const int height = 78, tall = 108;
        var rounds = (int)Math.Ceiling(asks / (double)together);
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "One page, until it’s there", Tone = "blue", Icon = "clock", Axis = new SimAxis { To = to, Step = NiceStep(to), Unit = slow ? "s" : "ms", Rows = ["in your office", "at their place", "there, with one question"] }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 62 + 3 * height, TX = 10, TY = 144, TW = 580, TH = 68 + 3 * tall }],
            Actors = [new SimActor { Id = "near", Kind = "bar", Tone = "green", Label = near / far > 0.2 ? Time(near) : "" }, new SimActor { Id = "far", Kind = "bar", Tone = "red", Label = $"{rounds} × {way} ms, on the way" }, new SimActor { Id = "one", Kind = "bar", Tone = "green" }],
            Counters = [new SimCounter { Id = "near", Label = "In your office", Value = "…" }, new SimCounter { Id = "far", Label = "At their place", Value = "…" }, new SimCounter { Id = "one", Label = "With one question", Value = "…" }],
        };
        spec.Keys.Add(new SimKey { Ms = 4300, Caption = $"One page asks the database **{Plural(asks, "question")}**{(together > 1 ? $", {together} at the same time" : asks > 1 ? ", one after the other" : "")}. The answers are ready at once, here and there." });
        spec.Keys.Add(new SimKey { Ms = 4300, Set = { ["near"] = new SimState { In = "t", Slot = 0, Span = [0, Scale(near)], State = "done" } }, Counters = { ["near"] = Time(near) }, Tones = { ["near"] = "ok" }, Caption = $"In your office, the database is next door. There and back in 0.6 ms: the page takes **{Time(near)}**." });
        spec.Keys.Add(new SimKey
        {
            Ms = 5000, Set = { ["far"] = new SimState { In = "t", Slot = 1, Span = [0, Scale(far)], State = far > 1000 ? "failed" : "live" } }, Counters = { ["far"] = Time(far) }, Tones = { ["far"] = far > 1000 ? "risk" : far > 300 ? "warn" : "ok" },
            Caption = asks == 1 ? $"At their place, there and back takes {way} ms. With one question, nobody notices that." : $"At their place, there and back takes {way} ms. Nobody would call that slow. But it’s {rounds} times {way} ms: **{Time(far)}**. And during all of that, both computers do nothing but wait.",
        });
        spec.Keys.Add(new SimKey { Ms = 4600, Set = { ["one"] = new SimState { In = "t", Slot = 2, Span = [0, Math.Max(Scale(way), to / 160)], State = "done" } }, Counters = { ["one"] = Time(way) }, Tones = { ["one"] = "ok" }, Caption = $"If the page asks for everything **at once**, there’s only one way there and back: {way} ms. The distance is still the same." });
        spec.Keys.Add(new SimKey { Ms = 4800, Caption = asks == 1 ? "Now set it to 400 questions, as in a page that has grown over the years." : together > 1 ? $"Asking {together} at a time helps, but it also takes {together} connections for each page. Now set the questions to 10 instead." : far < 300 ? "That’s fine. So a page may ask a few questions. Now see what happens at 40 ms, as between two continents." : "A faster processor doesn’t change anything here. A database next to the program would, and so would fewer questions." });
        return spec;
    }
}
