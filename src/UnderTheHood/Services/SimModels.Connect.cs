using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Models about talking to other people's systems. Checked against tools/runs/webhooks (days) and tools/runs/limits.</summary>
public static partial class SimModels
{
    /// <summary>Hours after the first attempt: the example schedule of Standard Webhooks, with ten attempts in 75 hours and 35 minutes.</summary>
    public static readonly double[] WebhookAttempts = Schedule(0, 5 / 3600.0, 5 / 60.0, 0.5, 2, 5, 10, 14, 20, 24);

    private static double[] Schedule(params double[] pauses)
    {
        var sum = 0.0;
        return [.. pauses.Select(p => sum += p)];
    }

    /// <summary>One message every ten minutes while the receiver is away. When does each one arrive, in hours after it's back? <c>null</c>: never.</summary>
    public static List<double?> WebhookArrivals(double away, int tries)
    {
        var all = new List<double?>();
        for (var i = 0; i / 6.0 < away - 1e-9; i++) { all.Add(Arrival(i / 6.0, away, tries) - away); }
        return all;
    }

    private static double? Arrival(double written, double away, int tries)
    {
        for (var a = 0; a < tries; a++) { if (written + WebhookAttempts[a] >= away) { return written + WebhookAttempts[a]; } }
        return null;
    }

    private static SimSpec WebhookRetries(IReadOnlyDictionary<string, double> v)
    {
        var (away, tries) = (Whole(v, "away", 62), Whole(v, "tries", 10));
        var arrivals = WebhookArrivals(away, tries);
        var lost = arrivals.Count(a => a is null);
        var here = arrivals.Where(a => a is not null).Select(a => a!.Value).Order().ToList();
        // Wide enough for the last arrival and its label.
        var to = Math.Max(24, Math.Ceiling((away + 24) / 0.86 / 12) * 12);
        var axis = new SimAxis { To = to, Step = to <= 48 ? 6 : to <= 96 ? 12 : 24, Unit = "h", Rows = ["their server", "a message from the beginning", "one from the middle", "the last one"] };
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "Hours since their server went away", Tone = "blue", Icon = "clock", Axis = axis, CellH = 60, TCellH = 78, X = 20, Y = 70, W = 960, H = 304, TX = 10, TY = 144, TW = 580, TH = 384 }],
            Counters = [new SimCounter { Id = "n", Label = "Messages for them", Value = "…" }, new SimCounter { Id = "lost", Label = "Never arrived", Value = "…" }, new SimCounter { Id = "last", Label = "The last one comes", Value = "…" }],
        };
        spec.Actors.Add(new SimActor { Id = "away", Kind = "bar", Tone = "red", Label = $"away for {Plural(away, "hour")}" });
        spec.Actors.Add(new SimActor { Id = "back", Kind = "bar", Tone = "green", Label = "back" });
        var first = new SimKey { Ms = 3000, Caption = $"Their server is away for **{Plural(away, "hour")}**. Every ten minutes, something happens that they should know: {Plural(arrivals.Count, "message")}.", Counters = { ["n"] = $"{arrivals.Count}" } };
        first.Set["away"] = new SimState { In = "t", Slot = 0, Span = [0, away] };
        first.Set["back"] = new SimState { In = "t", Slot = 0, Span = [away, to - away] };
        spec.Keys.Add(first);
        var thin = to / 56;
        double[] written = [0, Math.Floor(away * 3.0) / 6, away - 1 / 6.0];
        for (var m = 0; m < 3; m++)
        {
            var arrives = Arrival(written[m], away, tries);
            var failed = WebhookAttempts.Take(tries).Select(a => written[m] + a).Where(a => a < away).ToList();
            var key = new SimKey { Ms = m == 0 ? 4600 : 3700 };
            // Attempts that are too close for the picture share one mark.
            var marks = new List<(double At, int Count)>();
            foreach (var f in failed)
            {
                if (marks.Count > 0 && f - marks[^1].At < thin * 1.15) { marks[^1] = (marks[^1].At, marks[^1].Count + 1); } else { marks.Add((f, 1)); }
            }
            for (var i = 0; i < marks.Count; i++)
            {
                spec.Actors.Add(new SimActor { Id = $"m{m}-{i}", Kind = "bar", Tone = "red" });
                key.Set[$"m{m}-{i}"] = new SimState { In = "t", Slot = m + 1, Span = [marks[i].At, thin] };
            }
            spec.Actors.Add(new SimActor { Id = $"r{m}", Kind = "bar", Tone = arrives is null ? "red" : "green", Label = arrives is null ? "lost" : "here" });
            var at = arrives ?? marks[^1].At + thin * 1.15;
            if (marks.Count > 0) { at = Math.Max(at, marks[^1].At + thin * 1.05); }
            key.Set[$"r{m}"] = new SimState { In = "t", Slot = m + 1, Span = [at, to * 0.11], State = arrives is null ? "failed" : "done" };
            var what = arrives is { } a2 ? $"arrives **{Hours(a2 - away)}** after they’re back" : "is **lost**";
            key.Caption = m switch
            {
                0 => $"The first one. You try at once, after 5 seconds, after 5 minutes, and then the pauses grow. {(arrives is null ? $"After {Plural(failed.Count, "attempt")} you give up: it {what}." : $"It {what}, with attempt number {failed.Count + 1}.")}",
                1 => $"One from the middle. It {what}.",
                _ => arrives is null ? $"Even the last one, ten minutes before they’re back, {what}." : $"The last one, ten minutes before they’re back. It {what}.",
            };
            spec.Keys.Add(key);
        }
        spec.Keys.Add(new SimKey
        {
            Ms = 4200, Counters = { ["lost"] = $"{lost} of {arrivals.Count}", ["last"] = here.Count == 0 ? "–" : $"{Hours(here[^1])} later" }, Tones = { ["lost"] = lost == 0 ? "ok" : "risk", ["last"] = here.Count > 0 && here[^1] > 6 ? "warn" : "" },
            Caption = here.Count == 0 ? $"All {arrivals.Count} are lost, and nobody over there knows it. That’s what “we try three times” means."
                : $"{(lost == 0 ? "Nothing’s lost" : $"**{lost}** of {arrivals.Count} are lost")}. But it takes time: their server’s back, and the last message comes only **{Hours(here[^1])}** later.",
        });
        spec.Keys.Add(new SimKey { Ms = 3200, Caption = lost > 0 ? "More attempts, or a shorter outage: try both. And think of a list on which they can see what’s missing." : "That’s why there should be a button: “We’re back. Send everything now.” Try also a longer outage, and fewer attempts." });
        return spec;
    }

    /// <summary>Hours for copying <paramref name="items"/> over an API that allows <paramref name="rate"/> calls a second. A tenth of that stays free for others.</summary>
    public static double SyncHours(double items, int rate, int perCall) => Math.Ceiling(items / perCall) / (rate * 0.9) / 3600;

    private static SimSpec SyncNight(IReadOnlyDictionary<string, double> v)
    {
        var (items, rate, list) = (Whole(v, "items", 1000) * 1000, Whole(v, "rate", 50), Whole(v, "list", 100));
        const double night = 8, to = 12;
        const int height = 58, tall = 76;
        (string Row, double Items, int PerCall)[] ways =
        [
            ("each article, one by one", items, 1),
            ($"in lists of {list}", items, list),
            ("only the 1% that has changed", items * 0.01, 1),
            ("only what has changed, and in lists", items * 0.01, list),
        ];
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "Hours since 22:00", Tone = "blue", Icon = "clock", Axis = new SimAxis { To = to, Step = 2, Unit = "h", Rows = [.. ways.Select(w => w.Row)], Marks = 1 }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 82 + 4 * height, TX = 10, TY = 144, TW = 580, TH = 92 + 4 * tall }],
            Counters = [new SimCounter { Id = "calls", Label = "Calls", Value = "…" }, new SimCounter { Id = "time", Label = "It takes", Value = "…" }],
        };
        spec.Actors.Add(new SimActor { Id = "open", Kind = "mark", Tone = "violet", Label = "6:00, their people come in" });
        var first = new SimKey { Ms = 3600, Caption = $"**{Fmt(items)}** articles, and they allow {rate} calls a second. You use nine tenths of it, so that there’s room for somebody else. The night lasts for 8 hours." };
        first.Set["open"] = new SimState { In = "t", Slot = 0, Span = [night] };
        spec.Keys.Add(first);
        for (var i = 0; i < ways.Length; i++)
        {
            var (_, many, perCall) = ways[i];
            var hours = SyncHours(many, rate, perCall);
            var calls = (long)Math.Ceiling(many / perCall);
            var fits = hours <= night;
            spec.Actors.Add(new SimActor { Id = $"b{i}", Kind = "bar", Tone = fits ? "green" : "red", Label = hours > 1.6 ? Duration(hours) : "" });
            var key = new SimKey
            {
                Ms = 3700, Counters = { ["calls"] = Fmt(calls), ["time"] = Duration(hours) }, Tones = { ["time"] = fits ? "ok" : "risk" },
                Caption = i switch
                {
                    0 => $"A call for each article: **{Duration(hours)}**. {(fits ? "That fits into the night, as long as nothing goes wrong." : "At six, it’s still running, and their people come in.")}",
                    1 => list == 1 ? "Lists of one don’t help. Give them more with the slider." : $"Many systems also give you a list. With {list} articles in each call, it’s **{Duration(hours)}**.",
                    2 => $"Or: do you need all of them? In one night, perhaps 1 of 100 changes. “What has changed since yesterday?”: **{Duration(hours)}**.",
                    _ => $"And both together: {(calls == 1 ? "one call" : $"{Fmt(calls)} calls")}, **{Duration(hours)}**. Before you ask for a higher limit, ask for less.",
                },
            };
            key.Set[$"b{i}"] = new SimState { In = "t", Slot = i, Span = [0, Math.Clamp(hours, 0.12, to)], State = fits ? "done" : "failed" };
            spec.Keys.Add(key);
        }
        return spec;
    }

    private static string Duration(double hours) => hours * 3600 < 90 ? Plural(Math.Max(1, (long)Math.Round(hours * 3600)), "second") : hours < 1.5 ? $"{Math.Round(hours * 60)} minutes" : $"{hours.ToString("0.#", CultureInfo.InvariantCulture)} hours";

    private static string Hours(double h) => h < 1 / 60.0 ? "a few seconds" : h < 1 ? $"{Math.Round(h * 60)} minutes" : $"{h.ToString("0.#", CultureInfo.InvariantCulture)} hours";
}
