using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Models about plans and estimates. The first one is checked against 200,000 simulated projects (tools/runs/discovery, dial).</summary>
public static partial class SimModels
{
    private const double HalfDay = 0.5;

    /// <summary>
    /// How the total of equal pieces is spread, in steps of half a day: each piece takes 5 days most of the time, 4 at best and
    /// <paramref name="worst"/> times 5 at worst (a triangle distribution). Index 0 is the shortest possible project.
    /// </summary>
    public static double[] ProjectSpread(int pieces, double worst)
    {
        const double best = 4, likely = 5;
        var longest = likely * worst;
        double Below(double x) => x <= best ? 0 : x >= longest ? 1
            : x <= likely ? (x - best) * (x - best) / ((longest - best) * (likely - best))
            : 1 - (longest - x) * (longest - x) / ((longest - best) * (longest - likely));
        // The probability of each half day, taken around its middle so that adding them up doesn't drift.
        var one = new double[(int)Math.Round((longest - best) / HalfDay) + 1];
        for (var i = 0; i < one.Length; i++) { one[i] = Below(best + (i + 0.5) * HalfDay) - Below(best + (i - 0.5) * HalfDay); }
        double[] all = [1];
        for (var p = 0; p < pieces; p++)
        {
            var next = new double[all.Length + one.Length - 1];
            for (var a = 0; a < all.Length; a++) { for (var b = 0; b < one.Length; b++) { next[a + b] += all[a] * one[b]; } }
            all = next;
        }
        return all;
    }

    /// <summary>The number of days within which <paramref name="share"/> of all projects are done.</summary>
    public static double ProjectDays(int pieces, double worst, double share)
    {
        var spread = ProjectSpread(pieces, worst);
        var sum = 0.0;
        for (var i = 0; i < spread.Length; i++)
        {
            if (sum + spread[i] >= share) { return 4 * pieces + (i - 0.5 + (share - sum) / spread[i]) * HalfDay; }
            sum += spread[i];
        }
        return 4 * pieces + (spread.Length - 1) * HalfDay;
    }

    private static SimSpec EstimateRange(IReadOnlyDictionary<string, double> v)
    {
        var (pieces, worst) = (Whole(v, "pieces", 7), v.GetValueOrDefault("worst", 3));
        var added = 5 * pieces;
        var (half, most) = (ProjectDays(pieces, worst, 0.5), ProjectDays(pieces, worst, 0.85));
        var spread = ProjectSpread(pieces, worst);
        const double left = 24, right = 616, ground = 300, top = 74;
        // The axis begins a little before the shortest project and ends where almost nobody is left.
        var from = Math.Max(0, 4 * pieces - 1);
        var to = Math.Max(ProjectDays(pieces, worst, 0.995), added + 1);
        var step = Math.Max(1, (int)Math.Ceiling((to - from) / 26));
        var bars = (int)Math.Ceiling((to - from) / step);
        double X(double day) => left + (day - from) / (bars * step) * (right - left);
        var share = new double[bars];
        for (var i = 0; i < spread.Length; i++)
        {
            var bar = (int)((4 * pieces + i * HalfDay - from) / step);
            if (bar < bars) { share[bar] += spread[i]; }
        }
        var tallest = share.Max();
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "win", Label = "100 projects like this one", Sub = "in days", Look = "window", PageW = 640, X = 100, Y = 66, W = 800, H = 34 + 350 * 1.25, TX = 10, TY = 80, TW = 580, TH = 34 + 350 * 580 / 640.0 },
            ],
            Counters =
            [
                new SimCounter { Id = "sum", Label = "Added up", Value = $"{added} days" },
                new SimCounter { Id = "half", Label = "1 in 2 is done", Value = "…" },
                new SimCounter { Id = "most", Label = "85 of 100 are done", Value = "…" },
            ],
        };
        var first = new SimKey { Ms = 2700, Caption = $"{Plural(pieces, "piece")} of work, each takes 5 days “normally”. Added up: **{added} days**. That’s the number most people say." };
        var grow = new SimKey { Ms = 3400, Caption = $"But a piece can also take 4 days, or {Px(5 * worst)}. Play the project through many times, and note how long it takes each time." };
        void Flag(SimKey key, string id, double day, double y, string text, string tone)
        {
            spec.Actors.Add(new SimActor { Id = $"{id}-line", Kind = "block", Tone = tone });
            spec.Actors.Add(new SimActor { Id = $"{id}-text", Kind = "text", Label = text });
            var x = Math.Min(X(day), right - 3);
            var size = Math.Min(250, SimText.Ems(text) * 17 + 6);
            key.Set[$"{id}-line"] = new SimState { In = "win", Box = [x, y + 6, 3, ground - y - 6] };
            key.Set[$"{id}-text"] = new SimState { In = "win", Box = [x + size + 8 > right ? x - size - 6 : x + 8, y, size, 24] };
        }
        Flag(first, "sum", added, 10, $"added up: {added}", "red");
        for (var i = 0; i < bars; i++)
        {
            var high = Math.Max(1.5, share[i] / tallest * (ground - top));
            spec.Actors.Add(new SimActor { Id = $"b{i}", Kind = "block", Tone = "blue" });
            var x = X(from + i * step);
            var w = Math.Max(2, X(from + (i + 1) * step) - x - 2);
            first.Set[$"b{i}"] = new SimState { In = "win", Box = [x, ground - 1.5, w, 1.5] };
            if (high > 1.5) { grow.Set[$"b{i}"] = new SimState { Box = [x, ground - high, w, high] }; }
        }
        var ticks = Math.Max(1, (int)Math.Ceiling(bars / 6.0));
        for (var i = 0; i < bars; i += ticks)
        {
            spec.Actors.Add(new SimActor { Id = $"t{i}", Kind = "text", Label = (from + i * step).ToString(CultureInfo.InvariantCulture) });
            first.Set[$"t{i}"] = new SimState { In = "win", Box = [X(from + i * step), ground + 8, 40, 24] };
        }
        var within = Enumerable.Range(0, spread.Length).Where(i => 4 * pieces + i * HalfDay <= added).Sum(i => spread[i]) * 100;
        var middle = new SimKey
        {
            Ms = 3600, Counters = { ["half"] = $"{Px(half)} days" },
            Caption = $"In the middle: **{Px(half)} days**. Half of all projects take longer. And {(within < 1 ? "not even one" : $"only about {Px(within)}")} of 100 {(within is >= 1 and < 1.5 ? "makes" : within < 1 ? "makes" : "make")} it in {added}.",
        };
        Flag(middle, "half", half, 34, $"1 in 2: {Px(half)}", "amber");
        var safe = new SimKey
        {
            Ms = 3700, Counters = { ["most"] = $"{Px(most)} days" }, Tones = { ["most"] = "ok", ["sum"] = "risk" },
            Caption = $"**{Px(most)} days**: 85 of 100 projects are done by then. If somebody plans a trade fair around your number, tell them this one.",
        };
        Flag(safe, "most", most, 58, $"85 of 100: {Px(most)}", "green");
        for (var i = 0; i < bars; i++) { if (from + (i + 0.5) * step > most) { safe.Set[$"b{i}"] = new SimState { Tone = "slate" }; } }
        spec.Keys.AddRange([first, grow, middle, safe, new SimKey { Ms = 3000, Caption = "More pieces: the range grows, but slower than the sum. A worse worst case: everything moves to the right. Try both." }]);
        return spec;
    }

    /// <summary>Of 100 projects, how many are on time when each of <paramref name="teams"/> pieces has to be?</summary>
    public static int AllOnTime(int teams, double chance) => (int)Math.Round(100 * Math.Pow(chance / 100, teams), MidpointRounding.AwayFromZero);

    private static SimSpec AllOnTimeModel(IReadOnlyDictionary<string, double> v)
    {
        var (teams, chance) = (Whole(v, "teams", 4), v.GetValueOrDefault("chance", 80));
        var spec = new SimSpec
        {
            Zones = [new SimZone { Id = "p", Label = "100 projects", Sub = "each dot is one", Tone = "blue", Layout = "row", CellW = 47, CellH = 56, TCellW = 56, TCellH = 48, X = 20, Y = 70, W = 960, H = 330, TX = 10, TY = 144, TW = 580, TH = 530, Lead = 6 }],
            Counters = [new SimCounter { Id = "n", Label = "Pieces that must be ready", Value = "0" }, new SimCounter { Id = "ok", Label = "Still on time", Value = "100 of 100", Tone = "ok" }],
        };
        var first = new SimKey { Ms = 2400, Caption = $"100 projects. {(teams == 1 ? "One piece" : $"{teams} pieces")} of work at the same time, by {(teams == 1 ? "one person" : "different people")}, and each one is on time in **{Px(chance)} of 100** cases." };
        // Who is late is spread over the picture, so the red ones don't stand in a block.
        var order = Enumerable.Range(0, 100).OrderBy(i => i * 37 % 100).ToArray();
        for (var i = 0; i < 100; i++)
        {
            spec.Actors.Add(new SimActor { Id = $"p{i}", Kind = "token", Tone = "green", W = 34, H = 34 });
            first.Set[$"p{i}"] = new SimState { In = "p", Slot = i };
        }
        spec.Keys.Add(first);
        var left = 100;
        for (var t = 1; t <= teams; t++)
        {
            var now = AllOnTime(t, chance);
            var key = new SimKey
            {
                Ms = t < 3 ? 2700 : 2000,
                Caption = t == 1
                    ? $"The first piece: {now} are on time, {100 - now} aren’t."
                    : $"The {Nth(t)} piece is late in {Px(100 - chance)} of 100 cases as well, also where the others were on time. **{now}** are left.",
                Counters = { ["n"] = t.ToString(CultureInfo.InvariantCulture), ["ok"] = $"{now} of 100" },
                Tones = { ["ok"] = now >= 80 ? "ok" : now >= 50 ? "warn" : "risk" },
            };
            for (var i = now; i < left; i++) { key.Set[$"p{order[i]}"] = new SimState { Tone = "red", State = "blocked" }; }
            left = now;
            spec.Keys.Add(key);
        }
        spec.Keys.Add(new SimKey { Ms = 3000, Caption = teams == 1 ? "One piece, one risk. Now add some more." : $"Everybody was right with their “{Px(chance)}%”. Together it’s only **{left}%**, because the project waits for the last one." });
        return spec;
    }

    private static string Nth(int n) => n switch { 2 => "second", 3 => "third", 4 => "fourth", 5 => "fifth", 6 => "sixth", 7 => "seventh", _ => "eighth" };

    /// <summary>The day each customer gets their result: in turns, half a day each, or one after the other. <paramref name="loss"/> is the share of a turn that goes into finding your place again.</summary>
    public static (double[] Turns, double[] Queue) FinishDays(int customers, double loss)
    {
        const double work = 10, turn = 0.5;
        var left = Enumerable.Repeat(work, customers).ToArray();
        var turns = new double[customers];
        var day = 0.0;
        while (left.Any(l => l > 1e-9))
        {
            for (var c = 0; c < customers; c++)
            {
                if (left[c] <= 1e-9) { continue; }
                day += turn;
                left[c] -= turn * (1 - loss / 100);
                if (left[c] <= 1e-9) { turns[c] = day; }
            }
        }
        return (turns, [.. Enumerable.Range(1, customers).Select(c => c * work)]);
    }

    private static SimSpec OneByOne(IReadOnlyDictionary<string, double> v)
    {
        var (customers, loss) = (Whole(v, "customers", 3), v.GetValueOrDefault("loss", 20));
        var (turns, queue) = FinishDays(customers, loss);
        var end = Math.Ceiling(turns.Max() / 10) * 10;
        string[] tones = ["blue", "teal", "violet", "amber"];
        const double row = 34, tallRow = 40;
        var axis = new SimAxis { To = end, Step = 10, Unit = "days", Rows = [.. Enumerable.Range(1, customers).Select(c => $"customer {c}")] };
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "a", Label = "A bit for everybody, every day", Tone = "red", Icon = "clock", Axis = axis, CellH = row, TCellH = tallRow, X = 20, Y = 66, W = 960, H = 60 + customers * row, TX = 10, TY = 144, TW = 580, TH = 66 + customers * tallRow },
                new SimZone { Id = "b", Label = "One after the other", Tone = "green", Icon = "clock", Axis = axis, CellH = row, TCellH = tallRow, X = 20, Y = 66 + 74 + customers * row, W = 960, H = 60 + customers * row, TX = 10, TY = 144 + 80 + customers * tallRow, TW = 580, TH = 66 + customers * tallRow },
            ],
            Counters = [new SimCounter { Id = "first", Label = "The first one waits", Value = "…" }, new SimCounter { Id = "mean", Label = "On average", Value = "…" }, new SimCounter { Id = "last", Label = "The last one waits", Value = "…" }],
        };
        string Days(double d) => $"{Px(d)} days";
        var first = new SimKey { Ms = 2600, Caption = $"{customers} customers, 10 days of work for each. All of them want it as soon as possible." };
        // Drawn in pieces of two days per customer; the end is the real one.
        var mixed = new SimKey { Ms = 4300, Caption = $"You give everybody half a day in turn, so that nobody complains. Each time you have to find your place again: {Px(loss)}% is lost. The first one is done on day **{Px(turns[0])}**.", Counters = { ["first"] = Days(turns[0]), ["mean"] = Days(turns.Average()), ["last"] = Days(turns[^1]) }, Tones = { ["first"] = "risk", ["mean"] = "risk" } };
        if (loss == 0) { mixed.Caption = $"You give everybody half a day in turn, so that nobody complains. All of them are done at the very end, the first one on day **{Px(turns[0])}**."; }
        for (var c = 0; c < customers; c++)
        {
            var slice = 1.0 * customers;
            for (var (k, at) = (0, 0.0); at < turns[c] - 0.5; k++, at += slice)
            {
                spec.Actors.Add(new SimActor { Id = $"m{c}-{k}", Kind = "bar", Tone = tones[c] });
                mixed.Set[$"m{c}-{k}"] = new SimState { In = "a", Slot = c, Span = [Math.Min(at + c, turns[c] - 0.6), 1 - 0.15] };
            }
            spec.Actors.Add(new SimActor { Id = $"q{c}", Kind = "bar", Tone = tones[c], Label = $"done on day {Px(queue[c])}" });
        }
        var one = new SimKey { Ms = 3800, Caption = $"One after the other: the first is done on day 10, the second on day 20. {(customers > 1 && queue[^1] < turns[^1] ? "And even the last one" : "And the last one")} gets it on day **{Px(queue[^1])}**{(queue[^1] < turns[^1] ? $" instead of {Px(turns[^1])}" : ", not a day later than before")}.", Counters = { ["first"] = Days(queue[0]), ["mean"] = Days(queue.Average()), ["last"] = Days(queue[^1]) }, Tones = { ["first"] = "ok", ["mean"] = "ok" } };
        for (var c = 0; c < customers; c++) { one.Set[$"q{c}"] = new SimState { In = "b", Slot = c, Span = [c * 10, 10], State = "hot" }; }
        spec.Keys.AddRange([first, mixed, one, new SimKey { Ms = 3200, Caption = "It feels unfair to start with one. But nobody waits longer that way, and most wait for a much shorter time." }]);
        return spec;
    }
}
