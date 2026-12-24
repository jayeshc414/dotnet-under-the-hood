using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>The CSS layout models. Their widths are checked against Chromium (tools/runs/browser, css.js).</summary>
public static partial class SimModels
{
    /// <summary>The content widths of the three boxes in the flexbox model.</summary>
    public static readonly IReadOnlyList<double> FlexContent = [60, 120, 240];
    private const double FlexGap = 10, GridGap = 16, GridMin = 220;

    /// <summary>
    /// Widths of three growing boxes on one line. With <c>flex: auto</c> each starts at its content, with <c>flex: 1</c> at
    /// zero; what is left is shared equally, and nobody gets narrower than their content.
    /// </summary>
    public static double[] FlexWidths(double row, bool fromContent)
    {
        var room = row - FlexGap * (FlexContent.Count - 1);
        if (fromContent)
        {
            var share = Math.Max(0, room - FlexContent.Sum()) / FlexContent.Count;
            return [.. FlexContent.Select(c => c + share)];
        }
        var width = new double[FlexContent.Count];
        var open = Enumerable.Range(0, FlexContent.Count).ToList();
        while (open.Count > 0)
        {
            var share = (room - Enumerable.Range(0, width.Length).Except(open).Sum(i => width[i])) / open.Count;
            var tooNarrow = open.Where(i => FlexContent[i] > share).ToList();
            foreach (var i in tooNarrow.Count > 0 ? tooNarrow : open) { width[i] = tooNarrow.Count > 0 ? FlexContent[i] : share; }
            if (tooNarrow.Count == 0) { break; }
            open.RemoveAll(tooNarrow.Contains);
        }
        return width;
    }

    /// <summary>Columns and their width for <c>repeat(auto-fit | auto-fill, minmax(220px, 1fr))</c> with a gap of 16.</summary>
    public static (int Columns, double Width) GridColumns(double row, int cards, bool fit)
    {
        var columns = Math.Max(1, (int)Math.Floor((row + GridGap) / (GridMin + GridGap)));
        if (fit) { columns = Math.Min(columns, cards); }
        return (columns, (row - GridGap * (columns - 1)) / columns);
    }

    private static string Px(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

    private static SimSpec FlexShare(IReadOnlyDictionary<string, double> v)
    {
        var row = v.GetValueOrDefault("width", 600);
        var room = row - 2 * FlexGap;
        var needs = FlexContent.Sum() + 2 * FlexGap;
        var overflows = needs > row;
        const double left = 20;
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "win", Label = "a flex row in the browser", Sub = $"{Px(row)} px wide", Look = "window", PageW = 940,
                              X = 20, Y = 70, W = 960, H = 330, TX = 10, TY = 80, TW = 580, TH = 215 },
            ],
            Counters =
            [
                new SimCounter { Id = "row", Label = "The row", Value = $"{Px(row)} px" },
                new SimCounter { Id = "need", Label = "The content needs", Value = $"{Px(needs)} px", Tone = overflows ? "risk" : "" },
            ],
        };
        string[] names = ["one", "auto"];
        string[] titles = ["flex: 1", "flex: auto"];
        double[] tops = [14, 152];
        var keys = new List<SimKey>
        {
            new() { Ms = 2300, Caption = $"A row of {Px(row)} px and three boxes. The amber strips show how much room their content needs: 60, 120 and 240 px." },
        };
        for (var r = 0; r < 2; r++)
        {
            spec.Actors.Add(new SimActor { Id = $"{names[r]}-t", Kind = "text", Label = titles[r] });
            spec.Actors.Add(new SimActor { Id = $"{names[r]}-row", Kind = "block" });
            keys[0].Set[$"{names[r]}-t"] = new SimState { In = "win", Box = [left, tops[r], 200, 30] };
            keys[0].Set[$"{names[r]}-row"] = new SimState { In = "win", Box = [left, tops[r] + 34, row, 84], State = "waiting" };
            var x = left;
            for (var i = 0; i < 3; i++)
            {
                spec.Actors.Add(new SimActor { Id = $"{names[r]}-{i}", Kind = "block", Label = Px(FlexContent[i]), Tone = r == 0 ? "blue" : "teal" });
                spec.Actors.Add(new SimActor { Id = $"{names[r]}-c{i}", Kind = "block", Tone = "amber" });
                keys[0].Set[$"{names[r]}-{i}"] = new SimState { In = "win", Box = [x, tops[r] + 42, FlexContent[i], 68] };
                keys[0].Set[$"{names[r]}-c{i}"] = new SimState { In = "win", Box = [x, tops[r] + 100, FlexContent[i], 10] };
                x += FlexContent[i] + FlexGap;
            }
        }

        SimKey Lay(int r, double[] widths, string caption, int ms)
        {
            var key = new SimKey { Caption = caption, Ms = ms };
            var x = left;
            for (var i = 0; i < 3; i++)
            {
                key.Set[$"{names[r]}-{i}"] = new SimState { Box = [x, tops[r] + 42, widths[i], 68], Label = Px(widths[i]), State = "hot" };
                key.Set[$"{names[r]}-c{i}"] = new SimState { Box = [x, tops[r] + 100, FlexContent[i], 10] };
                x += widths[i] + FlexGap;
            }
            if (overflows) { key.Set[$"{names[r]}-row"] = new SimState { State = "blocked" }; }
            return key;
        }

        var one = FlexWidths(row, fromContent: false);
        var auto = FlexWidths(row, fromContent: true);
        var equal = room / 3;
        var held = Enumerable.Range(0, 3).Where(i => FlexContent[i] > one.Min() + 0.5).ToList();
        var oneCaption = overflows
            ? $"`flex: 1`: equal shares would be {Px(equal)} px, but no box gets narrower than its content. Together they need {Px(needs)} px, so they stick out of the row."
            : one.Max() - one.Min() < 0.5
                ? $"`flex: 1` ignores the content and starts everyone at 0. {Px(room)} px for three boxes: {Px(equal)} px each."
                : $"`flex: 1` starts everyone at 0, so each should get {Px(equal)} px. But a box is never narrower than its content: the last one takes {Px(one[2])}, and the others share the rest.";
        keys.Add(Lay(0, one, oneCaption, 3300));
        var autoKey = Lay(1, auto, overflows
            ? "`flex: auto` starts at the content. There is nothing left to share, and nothing can shrink: the same overflow."
            : $"`flex: auto` starts at the content and shares only what is left: {Px(room)} − 420 = {Px(room - 420)} px, so {Px((room - 420) / 3)} more for each.", 3100);
        for (var i = 0; i < 3; i++) { autoKey.Set[$"one-{i}"] = new SimState { State = "live" }; }
        keys.Add(autoKey);
        var end = new SimKey
        {
            Ms = 2800,
            Caption = overflows
                ? "`min-width: 0` lets a box get narrower than its content, and `flex-wrap: wrap` lets the row break. Make the row wider and see."
                : "The same row, the same boxes, two results. Take `flex: 1` for equal columns and `flex: auto` when the content should decide. Try another width.",
        };
        for (var i = 0; i < 3; i++) { end.Set[$"auto-{i}"] = new SimState { State = "live" }; }
        keys.Add(end);
        spec.Keys.AddRange(keys);
        return spec;
    }

    private static SimSpec GridColumnsModel(IReadOnlyDictionary<string, double> v)
    {
        var (row, cards) = (v.GetValueOrDefault("width", 960), Whole(v, "cards", 3));
        var (fillCols, fillW) = GridColumns(row, cards, fit: false);
        var (fitCols, fitW) = GridColumns(row, cards, fit: true);
        const double left = 20, cardH = 62;
        var rows = (cards + fillCols - 1) / fillCols;
        var block = rows * cardH + (rows - 1) * GridGap;
        var page = 2 * (40 + block + 26) + 10;
        var (wideK, tallK) = (958 / 1240.0, 578 / 1240.0);
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "win", Label = "shop.example/products", Sub = $"{Px(row)} px wide", Look = "window", PageW = 1240,
                              X = 20, Y = 70, W = 960, H = 34 + page * wideK, TX = 10, TY = 80, TW = 580, TH = 34 + page * tallK },
            ],
            Counters =
            [
                new SimCounter { Id = "cols", Label = "Columns that fit", Value = "…" },
                new SimCounter { Id = "fill", Label = "Card with auto-fill", Value = "…" },
                new SimCounter { Id = "fit", Label = "Card with auto-fit", Value = "…" },
            ],
        };
        double[] tops = [10, 10 + 40 + block + 26];
        string[] names = ["fill", "fit"];
        var first = new SimKey { Ms = 2300, Caption = $"A page with {Px(row)} px of room and {Plural(cards, "card")}. No card should be narrower than 220 px, and they stand 16 px apart." };
        for (var r = 0; r < 2; r++)
        {
            spec.Actors.Add(new SimActor { Id = $"{names[r]}-t", Kind = "text", Label = $"auto-{names[r]}" });
            first.Set[$"{names[r]}-t"] = new SimState { In = "win", Box = [left, tops[r], 260, 38] };
        }
        var count = new SimKey
        {
            Ms = 2700,
            Caption = $"How many columns fit? {(fillCols == 1 ? "One" : $"{fillCols} × 220 plus {(fillCols == 2 ? "one gap" : $"{fillCols - 1} gaps")} is {Px(fillCols * GridMin + (fillCols - 1) * GridGap)} px")}; one more would need {Px((fillCols + 1) * GridMin + fillCols * GridGap)}. So: {Plural(fillCols, "column")}.",
            Counters = { ["cols"] = fillCols.ToString(CultureInfo.InvariantCulture) },
        };
        for (var c = 0; c < fillCols; c++)
        {
            foreach (var r in new[] { 0, 1 })
            {
                spec.Actors.Add(new SimActor { Id = $"{names[r]}-col{c}", Kind = "block" });
                count.Set[$"{names[r]}-col{c}"] = new SimState { In = "win", Box = [left + c * (fillW + GridGap), tops[r] + 40, fillW, block], State = "waiting" };
            }
        }
        SimKey Lay(int r, int cols, double width, string caption, int ms)
        {
            var key = new SimKey { Caption = caption, Ms = ms };
            for (var i = 0; i < cards; i++)
            {
                spec.Actors.Add(new SimActor { Id = $"{names[r]}-{i}", Kind = "block", Label = Px(width), Tone = r == 0 ? "blue" : "teal" });
                key.Set[$"{names[r]}-{i}"] = new SimState { In = "win", Box = [left + i % cols * (width + GridGap), tops[r] + 40 + i / cols * (cardH + GridGap), width, cardH] };
            }
            return key;
        }
        var empty = Math.Max(0, fillCols - cards);
        var fill = Lay(0, fillCols, fillW, empty > 0
            ? $"`auto-fill` keeps all {fillCols} columns, also the {(empty == 1 ? "empty one" : $"{empty} empty ones")}. The cards get {Px(fillW)} px each and leave a hole on the right."
            : $"`auto-fill` gives each column its share: {Px(fillW)} px.", 2700);
        fill.Counters["fill"] = $"{Px(fillW)} px";
        var fit = Lay(1, fitCols, fitW, empty > 0
            ? $"`auto-fit` folds the empty columns away, so {(cards == 1 ? "the one card takes" : $"the {cards} cards share")} the whole row: {Px(fitW)} px{(cards == 1 ? "" : " each")}."
            : "`auto-fit` does the same here, because no column stays empty. Take some cards away to see the difference.", 2800);
        fit.Counters["fit"] = $"{Px(fitW)} px";
        for (var c = 0; c < fillCols; c++) { fit.Set[$"fit-col{c}"] = new SimState { State = "gone" }; }
        spec.Keys.AddRange([first, count, fill, fit, new SimKey { Ms = 2600, Caption = "One line of CSS, and no media query. Drag the width: the columns come and go by themselves." }]);
        return spec;
    }
}
