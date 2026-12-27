using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Models about moving data from one system into another. The samples are checked against tools/runs/moving (checks).</summary>
public static partial class SimModels
{
    /// <summary>The orders and their lines in the made-up old system.</summary>
    public const double RowsToMove = 5_903_648;

    /// <summary>
    /// Minutes until everything is over, if the line breaks every <paramref name="every"/> minutes and only whole portions count.
    /// <c>null</c>: never, because one portion takes longer than the line holds.
    /// </summary>
    public static double? LoadMinutes(double rows, double perSecond, double portion, double every)
    {
        var minutes = rows / perSecond / 60;
        if (minutes <= every) { return minutes; }
        var fit = Math.Floor(every / (portion / perSecond / 60) + 1e-9);
        if (fit < 1) { return null; }
        var broken = Math.Ceiling(Math.Ceiling(rows / portion) / fit) - 1;
        return broken * every + (rows - broken * fit * portion) / perSecond / 60;
    }

    private static SimSpec LoadBreaks(IReadOnlyDictionary<string, double> v)
    {
        var (speed, every, size) = (Whole(v, "speed", 1000), Whole(v, "every", 30), Whole(v, "size", 400) * 1000);
        var calm = RowsToMove / speed / 60;
        var one = size / (double)speed / 60;
        var portions = LoadMinutes(RowsToMove, speed, size, every);
        var atOnce = calm <= every;
        var to = NiceEnd(Math.Max(portions ?? calm * 1.3, calm) * 1.08);
        const int height = 74, tall = 104;
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "t", Label = "Minutes since the start", Tone = "blue", Icon = "clock", Axis = new SimAxis { To = to, Step = NiceStep(to), Unit = "min", Rows = ["the line", "all in one go", $"in portions of {Fmt(size)} rows"] }, CellH = height, TCellH = tall, X = 20, Y = 70, W = 960, H = 62 + 3 * height, TX = 10, TY = 144, TW = 580, TH = 68 + 3 * tall }],
            Counters = [new SimCounter { Id = "one", Label = "All in one go", Value = "…" }, new SimCounter { Id = "por", Label = "In portions", Value = "…" }, new SimCounter { Id = "lost", Label = "For nothing", Value = "…" }],
        };
        var pieces = (int)Math.Ceiling(to / every);
        var first = new SimKey { Ms = 4300, Caption = $"**5.9 million** rows, and the line to the customer manages {Fmt(speed)} a second. Without any trouble, that’s **{Minutes(calm)}**. But every {every} minutes, it breaks." };
        for (var i = 0; i < pieces; i++)
        {
            var end = Math.Min(to, (i + 1.0) * every);
            spec.Actors.Add(new SimActor { Id = $"l{i}", Kind = "bar", Tone = "slate", Label = (end - i * (double)every) / to > 0.16 ? $"{Math.Round(end - i * (double)every)} min" : "" });
            first.Set[$"l{i}"] = new SimState { In = "t", Slot = 0, Span = [i * (double)every, (end - i * (double)every) * 0.985] };
        }
        spec.Keys.Add(first);

        var go = new SimKey { Ms = 5200, Counters = { ["one"] = atOnce ? Minutes(calm) : "never" }, Tones = { ["one"] = atOnce ? "ok" : "risk" } };
        for (var i = 0; i < (atOnce ? 1 : pieces); i++)
        {
            var length = atOnce ? calm : Math.Min(to, (i + 1.0) * every) - i * (double)every;
            spec.Actors.Add(new SimActor { Id = $"o{i}", Kind = "bar", Tone = atOnce ? "green" : "red", Label = length / to > (atOnce ? 0.1 : 0.2) ? atOnce ? "done" : "broken off" : "" });
            go.Set[$"o{i}"] = new SimState { In = "t", Slot = 1, Span = [i * (double)every, length * 0.985], State = atOnce ? "done" : "failed" };
        }
        go.Caption = atOnce
            ? "All in one go, in one transaction: it’s through before the line breaks for the first time. That’s luck. Make the line slower, and look again."
            : $"All in one go, in one transaction. After {every} minutes, the line breaks, and the database takes everything back. The next attempt begins at zero, and so does the one after that. This **never** gets finished.";
        spec.Keys.Add(go);

        var fit = Math.Floor(every / one + 1e-9);
        var part = new SimKey { Ms = 5600, Counters = { ["por"] = portions is { } p ? Minutes(p) : "never" }, Tones = { ["por"] = portions is null ? "risk" : "ok" } };
        var done = 0.0;
        for (var i = 0; i < pieces; i++)
        {
            var good = calm <= every ? calm : portions is null ? 0 : Math.Min(fit * one, (RowsToMove - done) / speed / 60);
            var last = done + good * 60 * speed >= RowsToMove - 1;
            done += good * 60 * speed;
            if (good > 0)
            {
                spec.Actors.Add(new SimActor { Id = $"g{i}", Kind = "bar", Tone = last ? "green" : "teal", Label = last && good / to > 0.08 ? "done" : "" });
                part.Set[$"g{i}"] = new SimState { In = "t", Slot = 2, Span = [i * (double)every, good], State = last ? "done" : "live" };
            }
            if (last) { break; }
            var wasted = Math.Min(to - i * (double)every, every) - good;
            if (wasted > to / 400)
            {
                spec.Actors.Add(new SimActor { Id = $"r{i}", Kind = "bar", Tone = "red" });
                part.Set[$"r{i}"] = new SimState { In = "t", Slot = 2, Span = [i * (double)every + good, wasted * 0.97], State = "failed" };
            }
        }
        var nothing = portions is { } all ? all - calm : 0;
        part.Counters["lost"] = portions is null ? "everything" : nothing < 0.5 ? "next to nothing" : Minutes(nothing);
        part.Tones["lost"] = portions is null ? "risk" : nothing > calm * 0.25 ? "warn" : "ok";
        part.Caption = portions is null
            ? $"In portions of {Fmt(size)} rows, each one takes {Minutes(one)}. That’s longer than the line holds, so not a single one gets through. This never gets finished either."
            : $"In portions, and after each one, a bookmark. A portion takes {Minutes(one)}. {(atOnce ? "Here it wouldn’t have been necessary." : nothing < 0.5 ? "If the line breaks, you begin again at the bookmark, and hardly anything is lost." : "If the line breaks, only the portion that was just running is lost: the red bit.")}";
        spec.Keys.Add(part);
        spec.Keys.Add(new SimKey
        {
            Ms = 4600,
            Caption = portions is null ? $"The rule is simple: a portion has to be **much** shorter than the time the line holds. Make it smaller."
                : atOnce ? "On a good line, everything works. You plan for the bad one."
                : $"Done after **{Minutes(portions.Value)}** instead of never. Now try a much bigger portion, and one that takes longer than {every} minutes.",
        });
        return spec;
    }

    private static string Minutes(double m) => m < 1.5 ? Plural(Math.Max(1, (long)Math.Round(m * 60)), "second") : m < 120 ? $"{Math.Round(m)} minutes" : $"{(m / 60).ToString("0.#", CultureInfo.InvariantCulture)} hours";

    private static double NiceStep(double to) => new[] { 2, 5, 10, 20, 30, 60, 120 }.First(s => to / s <= 9 || s == 120);

    private static double NiceEnd(double least) { var step = NiceStep(least); return Math.Ceiling(least / step) * step; }

    /// <summary>How likely it is (0 to 100) that at least one of <paramref name="picked"/> random orders is a wrong one.</summary>
    public static double SeenBySample(double wrong, double all, int picked) => 100 * (1 - Math.Pow(1 - wrong / all, picked));

    /// <summary>How many random orders it takes until at least one wrong one is among them in 95 of 100 cases.</summary>
    public static int PicksNeeded(double wrong, double all) => (int)Math.Ceiling(Math.Log(0.05) / Math.Log(1 - wrong / all));

    private static SimSpec SampleCheck(IReadOnlyDictionary<string, double> v)
    {
        const double orders = 1_300_000;
        var (wrong, picked) = (Whole(v, "wrong", 2000), Whole(v, "picked", 100));
        var seen = (int)Math.Round(SeenBySample(wrong, orders, picked));
        var needed = PicksNeeded(wrong, orders);
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "p", Label = $"100 people, and each of them compares {Fmt(picked)} orders", Tone = "blue", Icon = "user", Layout = "row", CellW = 47, CellH = 56, TCellW = 56, TCellH = 48, X = 20, Y = 70, W = 960, H = 330, TX = 10, TY = 144, TW = 580, TH = 530, Lead = 6 }],
            Counters = [new SimCounter { Id = "seen", Label = "Notice something", Value = "…" }, new SimCounter { Id = "need", Label = "Needed, so that 95 do", Value = "…" }],
        };
        var first = new SimKey { Ms = 4000, Caption = $"1.3 million orders have been moved, and **{Fmt(wrong)}** of them are wrong: one in {Fmt((long)Math.Round(orders / wrong))}. Nobody knows that yet. 100 people pick **{Fmt(picked)}** each, at random, and compare them with the old system." };
        var order = Enumerable.Range(0, 100).OrderBy(i => i * 37 % 100).ToArray();
        for (var i = 0; i < 100; i++)
        {
            spec.Actors.Add(new SimActor { Id = $"p{i}", Kind = "token", Tone = "slate", W = 34, H = 34 });
            first.Set[$"p{i}"] = new SimState { In = "p", Slot = i };
        }
        spec.Keys.Add(first);
        var find = new SimKey
        {
            Ms = 3600, Counters = { ["seen"] = $"{seen} of 100" }, Tones = { ["seen"] = seen >= 95 ? "ok" : seen >= 50 ? "warn" : "risk" },
            Caption = seen == 100 ? "Everybody finds at least one wrong order." : seen == 0 ? "Nobody finds a wrong one." : $"**{seen}** of them find{(seen == 1 ? "s" : "")} at least one wrong order.",
        };
        for (var i = 0; i < seen; i++) { find.Set[$"p{order[i]}"] = new SimState { Tone = "green", State = "done" }; }
        spec.Keys.Add(find);
        if (seen < 100)
        {
            var miss = new SimKey { Ms = 4300, Caption = $"The other {100 - seen} say: “I’ve compared {Fmt(picked)} orders, everything’s fine.” They’ve worked properly, and they’re wrong." };
            for (var i = seen; i < 100; i++) { miss.Set[$"p{order[i]}"] = new SimState { Tone = "amber" }; }
            spec.Keys.Add(miss);
        }
        spec.Keys.Add(new SimKey { Ms = 4300, Counters = { ["need"] = Fmt(needed) }, Caption = $"So that 95 of 100 notice it, each of them would have to compare **{Fmt(needed)}** orders. That’s nothing for people. It’s work for a program, and that can just as well compare all of them." });
        spec.Keys.Add(new SimKey { Ms = 4700, Caption = $"And if you find nothing among {Fmt(picked)}? Then it’s probably less than {(300.0 / picked).ToString("0.##", CultureInfo.InvariantCulture)}% that’s wrong. That could still be up to **{Fmt((long)Math.Round(orders * 3 / picked / 100) * 100)}** orders." });
        return spec;
    }
}
