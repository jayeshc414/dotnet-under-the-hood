using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Models about programs that live at the customer's. The restarts are checked against tools/runs/onsite (lab.sh service).</summary>
public static partial class SimModels
{
    /// <summary>How long one try takes until the program notices that its database isn't there, in seconds. Measured, together with the bit that systemd adds.</summary>
    private const double OneTry = 0.4;

    /// <summary>
    /// systemd starts a program that ends with an error again after <paramref name="pause"/> seconds, but at most <paramref name="limit"/> times in ten seconds.
    /// The database is there after <paramref name="late"/> seconds. When is the program started, when does it run, or when does systemd give up?
    /// </summary>
    public static (List<double> Starts, double? Up, double? GivesUp) Restarts(double pause, double late, int limit)
    {
        var starts = new List<double>();
        var (at, window, count) = (0.0, double.NegativeInfinity, 0);
        while (true)
        {
            if (at - window > 10) { (window, count) = (at, 1); }
            else if (count < limit) { count++; }
            else { return (starts, null, at); }
            starts.Add(at);
            if (at >= late) { return (starts, at + OneTry, null); }
            at += OneTry + Math.Max(pause, 0.1);
        }
    }

    private static SimSpec RestartLoop(IReadOnlyDictionary<string, double> v)
    {
        var (pause, late, limit) = (Whole(v, "pause", 0), Whole(v, "late", 40), Whole(v, "limit", 5));
        var (starts, up, gone) = Restarts(pause, late, limit);
        var to = NiceEnd(Math.Max(late, up ?? gone ?? 0) * 1.25);
        const int height = 78, tall = 108;
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "Seconds since the server started", Tone = "blue", Icon = "clock", Axis = new SimAxis { To = to, Step = NiceStep(to), Unit = "s", Rows = ["the database", "each start", "your program"] }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 62 + 3 * height, TX = 10, TY = 144, TW = 580, TH = 68 + 3 * tall }],
            Actors =
            [
                new SimActor { Id = "not", Kind = "bar", Tone = "slate", Label = late / to > 0.24 ? "still starting" : "" }, new SimActor { Id = "is", Kind = "bar", Tone = "green", Label = (to - late) / to > 0.1 ? "there" : "" },
                new SimActor { Id = "off", Kind = "bar", Tone = gone is null ? "slate" : "red", Label = gone is not null ? "given up" : up > to * 0.2 ? "not there" : "" }, new SimActor { Id = "on", Kind = "bar", Tone = "green", Label = up is { } u && (to - u) / to > 0.12 ? "runs" : "" },
            ],
            Counters = [new SimCounter { Id = "tries", Label = "Started", Value = "…" }, new SimCounter { Id = "up", Label = "Runs after", Value = "…" }],
        };
        var wait = pause == 0 ? "0.1 seconds" : Plural(pause, "second");
        var first = new SimKey { Ms = 4200, Caption = late == 0 ? "The server has been started again, and the database is there at once." : $"At three at night, the server has been started again. The database needs **{Plural(late, "second")}** until it answers. Your program is ready at once." };
        if (late > 0) { first.Set["not"] = new SimState { In = "t", Slot = 0, Span = [0, late * 0.99] }; }
        first.Set["is"] = new SimState { In = "t", Slot = 0, Span = [late, to - late], State = "done" };
        spec.Keys.Add(first);

        var early = Math.Min(starts.Count, Math.Max(1, starts.Count(s => s < 10)));
        for (var part = 0; part < 2; part++)
        {
            var (from, end) = part == 0 ? (0, early) : (early, starts.Count);
            if (from == end) { continue; }
            var key = new SimKey { Ms = part == 0 ? 5200 : 4400, Counters = { ["tries"] = $"{end} ×" } };
            for (var i = from; i < end; i++)
            {
                var good = i == starts.Count - 1 && up is not null;
                spec.Actors.Add(new SimActor { Id = $"s{i}", Kind = "bar", Tone = good ? "green" : "red" });
                key.Set[$"s{i}"] = new SimState { In = "t", Slot = 1, Span = [starts[i], Math.Max(OneTry, to / 160)], State = good ? "done" : "failed" };
            }
            key.Caption = part == 1 ? $"And so on: every {(pause == 0 ? "half second" : $"{pause} seconds or so")}, a new attempt."
                : end == 1 && up is not null ? "One start, and it’s there."
                : $"No answer from the database: the program ends with an error. **{wait}** later, systemd starts it again. That’s **{Plural(end, "start")}** in the first ten seconds.";
            spec.Keys.Add(key);
        }
        if (gone is { } g)
        {
            var (when, how) = (Math.Round(g, 1), g.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            spec.Keys.Add(new SimKey
            {
                Ms = 5000, Counters = { ["up"] = "never" }, Tones = { ["up"] = "risk" }, Set = { ["off"] = new SimState { In = "t", Slot = 2, Span = [when, to - when], State = "failed" } },
                Caption = $"{limit} starts in ten seconds are allowed. The next one, after **{how} seconds**, is one too many: “Start request repeated too quickly.” systemd gives up, for good.",
            });
            spec.Keys.Add(new SimKey { Ms = 4800, Caption = late > g ? $"After {Plural(late, "second")}, the database is there. Nobody asks any more. In the morning, everything on this server runs, except for your program." : "The database had been there for a moment. Nobody asks any more." });
            spec.Keys.Add(new SimKey { Ms = 4200, Caption = "Now give it a longer pause: two seconds are enough. Or allow more starts." });
            return spec;
        }
        var running = new SimKey { Ms = 4600, Counters = { ["up"] = Plural((long)Math.Round(up!.Value), "second") }, Tones = { ["up"] = "ok" }, Set = { ["on"] = new SimState { In = "t", Slot = 2, Span = [up.Value, to - up.Value], State = "done" } } };
        if (up > OneTry) { running.Set["off"] = new SimState { In = "t", Slot = 2, Span = [0, up.Value * 0.99], State = "waiting" }; }
        running.Caption = late == 0 ? "Nothing to wait for. On your own computer, it’s always like this." : $"The database is there, and the next start works: **{Plural((long)Math.Max(1, Math.Round(up.Value - late)), "second")}** later, your program runs. Nobody had to get up.";
        spec.Keys.Add(running);
        spec.Keys.Add(new SimKey { Ms = 4600, Caption = $"systemd never gave up, because there were never more than {Plural(limit, "start")} in ten seconds. Now set the pause to 0, as it comes out of the box." });
        return spec;
    }

    /// <summary>40 customers get an update in up to three rings, each four times as big as the one before. Every <paramref name="every"/>th of them has a problem with it.</summary>
    /// <returns>The size of each ring, how many of it have the problem, the day on which somebody notices, and how many customers have been hit until then.</returns>
    public static (int[] Sizes, int[] Bad, int? Noticed, int Hit) Rings(int first, int gap, int notice, int every)
    {
        const int all = 40;
        var second = Math.Min(first * 4, all - first);
        int[] sizes = [.. new[] { first, second, all - first - second }.Where(s => s > 0)];
        var (bad, before) = (new int[sizes.Length], 0);
        for (var i = 0; i < sizes.Length; i++) { bad[i] = (before + sizes[i]) / every - before / every; before += sizes[i]; }
        var ring = Array.FindIndex(bad, b => b > 0);
        int? noticed = ring < 0 ? null : ring * gap + notice;
        return (sizes, bad, noticed, bad.Where((_, i) => noticed is not { } day || i * gap < day).Sum());
    }

    private static SimSpec UpdateRings(IReadOnlyDictionary<string, double> v)
    {
        var (first, gap, notice, every) = (Whole(v, "first", 2), Whole(v, "gap", 7), Whole(v, "notice", 3), Whole(v, "every", 4));
        var (sizes, bad, noticed, hit) = Rings(first, gap, notice, every);
        var total = bad.Sum();
        var to = NiceEnd(Math.Max((sizes.Length - 1) * gap * 1.55, Math.Max(10, (noticed ?? 0) + 3)));
        const int height = 62, tall = 92;
        var rows = sizes.Select((_, i) => $"ring {i + 1}").Append("all at once").ToList();
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "Days since the update", Tone = "blue", Icon = "clock", Axis = new SimAxis { To = to, Step = NiceStep(to), Unit = "d", Rows = rows }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 82 + rows.Count * height, TX = 10, TY = 144, TW = 580, TH = 92 + rows.Count * tall }],
            Counters = [new SimCounter { Id = "hit", Label = "Broken", Value = "0" }, new SimCounter { Id = "all", Label = "If all at once", Value = "…" }],
            Actors = [new SimActor { Id = "all", Kind = "bar", Tone = "red", Label = $"{total} of 40 broken" }],
        };
        spec.Keys.Add(new SimKey { Ms = 4300, Caption = $"40 customers get version 1.9. With **one in {every}**, something’s different, and there it breaks. You don’t know that yet, and you don’t know with whom." });
        spec.Keys.Add(new SimKey { Ms = 4300, Counters = { ["all"] = $"{total}" }, Tones = { ["all"] = "risk" }, Set = { ["all"] = new SimState { In = "t", Slot = sizes.Length, Span = [0, to], State = "failed" } }, Caption = $"Everybody on the same evening: the next morning, **{total}** of them can’t work." });
        var (sum, before) = (0, 0);
        for (var i = 0; i < sizes.Length; i++)
        {
            var spared = noticed is { } day && i * gap >= day;
            spec.Actors.Add(new SimActor { Id = $"r{i}", Kind = "bar", Tone = spared ? "slate" : bad[i] > 0 ? "red" : "green", Label = spared ? $"{sizes[i]} spared" : bad[i] > 0 ? $"{bad[i]} of {sizes[i]} broken" : sizes[i] == 1 ? "1 is fine" : $"{sizes[i]} are fine" });
            if (noticed is { } n && i > 0 && before < n && i * gap >= n) { Call(n); }
            var key = new SimKey { Ms = 3800, Set = { [$"r{i}"] = new SimState { In = "t", Slot = i, Span = [i * (double)gap, to - i * (double)gap], State = spared ? "waiting" : bad[i] > 0 ? "failed" : "done" } } };
            if (!spared) { sum += bad[i]; key.Counters["hit"] = $"{sum}"; key.Tones["hit"] = sum == 0 ? "ok" : sum < total ? "warn" : "risk"; }
            key.Caption = spared ? $"Ring {i + 1} should have got it on day {i * gap}. These **{sizes[i]}** never see it."
                : i == 0 ? $"In rings: on the first day, only **{Plural(sizes[0], "customer")}**. {(bad[0] == 0 ? "Everything’s fine there." : $"With {bad[0]} of them, it breaks.")}"
                : $"Day {i * gap}: the next **{sizes[i]}**. {(bad[i] == 0 ? "Everything’s fine here, too." : $"{(bad[i] == 1 ? "One of them has" : $"{bad[i]} of them have")} the problem.")}{(noticed is { } later && bad.Take(i).Sum() > 0 && i * gap < later ? " Nobody has told you about the first ones yet." : "")}";
            spec.Keys.Add(key); before = i * gap;
        }
        if (noticed is { } last && spec.Actors.All(a => a.Id != "call")) { Call(last); }
        spec.Keys.Add(new SimKey
        {
            Ms = 5200,
            Caption = hit < total ? $"**{hit}** instead of {total}. Now make the pause shorter than the time until somebody calls, and see what the rings are still worth."
                : bad[..^1].Sum() == 0 ? $"All {total} again. It’s so rare that nobody in the first rings has it. So don’t choose the nicest customers for the first ring, choose the ones that are **different**: the oldest version, the biggest database, another language."
                : $"All {total}, although you’ve had rings. The next one began before anybody had called. A ring is only worth something if you **wait and look** in between.",
        });
        return spec;

        void Call(int day)
        {
            spec.Actors.Add(new SimActor { Id = "call", Kind = "mark", Tone = "amber", Label = "a call", Icon = "phone" });
            spec.Keys.Add(new SimKey { Ms = 4300, Set = { ["call"] = new SimState { In = "t", Slot = 0, Span = [day] } }, Caption = $"Day {day}: somebody calls. It took {Plural(notice, "day")} until they noticed that it isn’t their own fault. You stop everything that hasn’t gone out yet." });
        }
    }
}
