using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>
/// Small formula models that build a simulation's timeline from slider values, so a learner can change a number and
/// watch the result. Each model is tested against the measured run at its default settings, and the stage labels
/// its numbers as a model.
/// </summary>
public static partial class SimModels
{
    private static readonly Dictionary<string, Func<IReadOnlyDictionary<string, double>, SimSpec>> Models = new(StringComparer.Ordinal)
    {
        ["retry-amplification"] = RetryAmplification,
        ["boxing-allocations"] = BoxingAllocations,
        ["key-lookups"] = KeyLookups,
        ["cache-stampede"] = CacheStampede,
        ["ttl-jitter"] = TtlJitter,
        ["consumer-group"] = ConsumerGroup,
        ["service-calls"] = ServiceCalls,
        ["flex-share"] = FlexShare,
        ["grid-columns"] = GridColumnsModel,
        ["estimate-range"] = EstimateRange,
        ["all-on-time"] = AllOnTimeModel,
        ["one-by-one"] = OneByOne,
        ["webhook-retries"] = WebhookRetries,
        ["sync-night"] = SyncNight,
        ["load-breaks"] = LoadBreaks,
        ["sample-check"] = SampleCheck,
        ["restart-loop"] = RestartLoop,
        ["update-rings"] = UpdateRings,
        ["narrowing"] = Narrowing,
        ["far-away"] = FarAway,
    };

    /// <summary>Bytes one boxed <c>int</c> takes on the 64-bit heap: object header, method table pointer, 4-byte value, padding. Measured with GC.GetAllocatedBytesForCurrentThread.</summary>
    public const int BoxBytes = 24;

    /// <summary>Bytes allocated per second when each request boxes <paramref name="adds"/> ints.</summary>
    public static long BoxingBytesPerSecond(int adds, int requestsPerSecond) => (long)adds * BoxBytes * requestsPerSecond;

    // Measured on SQL Server 2022: a 200,000-row Orders table, a nonclustered index on CreatedAt without Total (tools/runs/webdata, lookups).
    public const int TablePages = 5906;
    public const int LastSeekRows = 1600, FirstScanRows = 1800;

    /// <summary>Logical reads for an index seek plus one key lookup per matching row (about 3 reads per lookup).</summary>
    public static long SeekWithLookupsReads(int rows) => (long)Math.Round(3 + 3.075 * rows);

    /// <summary>Logical reads when the index also INCLUDEs Total: the seek plus the leaf pages holding the range.</summary>
    public static long CoveringReads(int rows) => 2 + (long)Math.Ceiling(rows / 286.0);

    public static bool Has(string name) => Models.ContainsKey(name);

    /// <summary>The spec with its model's zones, actors and keyframes filled in for the given slider values (defaults when null).</summary>
    public static SimSpec Resolve(SimSpec spec, IReadOnlyDictionary<string, double>? values = null)
    {
        if (!Models.TryGetValue(spec.Model, out var build)) { return spec; }
        var v = spec.Sliders.ToDictionary(s => s.Id, s => values is not null && values.TryGetValue(s.Id, out var x) ? Math.Clamp(x, s.Min, s.Max) : s.Value, StringComparer.Ordinal);
        var built = build(v);
        return spec with
        {
            Source = "model",
            Zones = built.Zones,
            Actors = built.Actors,
            Links = built.Links,
            Counters = built.Counters,
            Keys = built.Keys,
        };
    }

    /// <summary>The number of calls that reach the bottom dependency when <paramref name="retryingLayers"/> layers each make <paramref name="attempts"/> attempts.</summary>
    public static long RetryCalls(int attempts, int retryingLayers) => (long)Math.Pow(attempts, retryingLayers);

    /// <summary>
    /// A gateway, two services and a database that is down. Each retrying layer makes <c>attempts</c> attempts for every
    /// call it receives, so calls multiply on the way down.
    /// </summary>
    private static SimSpec RetryAmplification(IReadOnlyDictionary<string, double> v)
    {
        var attempts = (int)Math.Round(v.GetValueOrDefault("attempts", 3));
        var retrying = (int)Math.Round(v.GetValueOrDefault("layers", 3));
        // Calls arriving at each layer: the gateway gets 1; a layer that retries multiplies what it passes down.
        var calls = new long[4];
        calls[0] = 1;
        for (var i = 1; i < 4; i++)
        {
            calls[i] = calls[i - 1] * (i <= retrying ? attempts : 1);
        }

        // Big tokens while they fit; small ones (and at most 80 drawn) for large numbers.
        var big = calls[3] <= 40;
        var cell = big ? 40 : 26;
        const int MaxShown = 80;
        string[] names = ["Gateway", "Orders", "Stock", "Database"];
        string[] subs = ["receives 1 request", "service", "service", "down: every call fails"];
        string[] tones = ["blue", "violet", "violet", "red"];
        string[] icons = ["exchange", "gear", "gear", "db"];

        var spec = new SimSpec();
        for (var i = 0; i < 4; i++)
        {
            spec.Zones.Add(new SimZone
            {
                Id = $"z{i}", Icon = icons[i], Label = names[i], Sub = subs[i], Tone = tones[i], CellW = cell, CellH = cell,
                X = 20 + i * 250, Y = 70, W = 210, H = 500,
                TX = 10, TY = 80 + i * 184, TW = 580, TH = 168,
            });
        }
        for (var i = 0; i < 3; i++)
        {
            spec.Links.Add(new SimLink { Id = $"l{i}", From = $"z{i}", To = $"z{i + 1}", Tone = i == 2 ? "red" : "slate", Label = i < retrying ? $"×{attempts}" : "×1" });
        }

        spec.Counters.Add(new SimCounter { Id = "db", Label = "Calls reaching the database", Value = "0" });
        spec.Counters.Add(new SimCounter { Id = "factor", Label = "Load multiplier", Value = "×1" });

        var keys = new List<SimKey>
        {
            new()
            {
                Caption = "One user request reaches the gateway. The database behind the services is down.",
                Ms = 1600,
            },
        };
        for (var layer = 0; layer < 4; layer++)
        {
            var shown = (int)Math.Min(calls[layer], MaxShown);
            var key = new SimKey { Ms = layer == 0 ? 1200 : 1700 };
            for (var t = 0; t < shown; t++)
            {
                var id = $"c{layer}-{t}";
                spec.Actors.Add(new SimActor { Id = id, Kind = "token", Tone = tones[layer] });
                key.Set[id] = new SimState { In = $"z{layer}", Slot = t, State = layer == 3 ? "failed" : "live" };
            }
            if (layer > 0) { key.Flow.Add($"l{layer - 1}"); }
            key.Focus.Add($"z{layer}");
            var more = calls[layer] > MaxShown ? $" ({MaxShown} drawn)" : "";
            key.Caption = layer switch
            {
                0 => "The gateway forwards it to Orders.",
                3 => $"The database receives {Fmt(calls[3])} calls{more}, and every one fails.",
                _ => $"{names[layer]} receives {Fmt(calls[layer])} call{(calls[layer] == 1 ? "" : "s")}{more}: {names[layer - 1]} {(layer <= retrying ? $"tried each call {attempts} times" : "did not retry")}.",
            };
            if (layer == 3)
            {
                key.Counters["db"] = Fmt(calls[3]);
                key.Counters["factor"] = "×" + Fmt(calls[3]);
                key.Tones["db"] = calls[3] > attempts ? "risk" : "ok";
            }
            keys.Add(key);
        }
        keys.Add(new SimKey
        {
            Caption = retrying <= 1
                ? $"Retrying in one layer keeps it to {Fmt(calls[3])} call{(calls[3] == 1 ? "" : "s")}: the load stays proportional."
                : $"One request became {Fmt(calls[3])} database calls: {attempts} attempts in {retrying} layers is {attempts}^{retrying}. Retry in one layer only.",
            Ms = 2600,
        });
        keys[0].Set["c0-0"] = new SimState { In = "z0", Slot = 0 };
        spec.Keys = keys;
        return spec;
    }

    /// <summary>
    /// A request adds <c>adds</c> ints to an ArrayList (each one boxed) and to a List&lt;int&gt; (stored inline).
    /// Both collections are created with enough capacity, so only the boxes are new allocations.
    /// </summary>
    private static SimSpec BoxingAllocations(IReadOnlyDictionary<string, double> v)
    {
        var adds = (int)Math.Round(v.GetValueOrDefault("adds", 20));
        var rps = (int)Math.Round(v.GetValueOrDefault("rps", 1000));
        const int MaxShown = 60;
        var shown = Math.Min(adds, MaxShown);
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "arr", Icon = "heap", Label = "ArrayList", Sub = "each add boxes the int", Tone = "amber", CellW = 37, CellH = 37, Lead = 58,
                              X = 20, Y = 70, W = 470, H = 500, TX = 10, TY = 80, TW = 580, TH = 330 },
                new SimZone { Id = "gen", Icon = "layers", Label = "List<int>", Sub = "values stored in its own array", Tone = "teal", CellW = 34, CellH = 34,
                              X = 510, Y = 70, W = 470, H = 500, TX = 10, TY = 430, TW = 580, TH = 330 },
            ],
            Counters =
            [
                new SimCounter { Id = "boxed", Label = "ArrayList: bytes per request", Value = "0" },
                new SimCounter { Id = "inline", Label = "List<int>: bytes per request", Value = "0" },
                new SimCounter { Id = "rate", Label = $"Garbage per second at {Fmt(rps)} req/s", Value = "0" },
            ],
        };
        spec.Actors.Add(new SimActor { Id = "arr-store", Kind = "object", Label = "object[] slots", Sub = "references only", Tone = "amber", W = 200, H = 40 });
        spec.Actors.Add(new SimActor { Id = "gen-store", Kind = "object", Label = "int[] slots", Sub = "the values themselves", Tone = "teal", W = 200, H = 40 });
        var first = new SimKey
        {
            Caption = $"Each request adds {adds} int{(adds == 1 ? "" : "s")} to both collections. Their backing arrays already exist.",
            Ms = 1700,
        };
        first.Set["arr-store"] = new SimState { X = 255, Y = 125, TX = 300, TY = 135 };
        first.Set["gen-store"] = new SimState { X = 745, Y = 125, TX = 300, TY = 485 };
        var boxes = new SimKey { Caption = $"ArrayList stores object references, so every add allocates a box: {Fmt((long)adds * BoxBytes)} bytes{(adds > MaxShown ? $" ({MaxShown} drawn)" : "")}.", Ms = 1900 };
        for (var i = 0; i < shown; i++)
        {
            var id = $"box{i}";
            spec.Actors.Add(new SimActor { Id = id, Kind = "token", Tone = "amber" });
            boxes.Set[id] = new SimState { In = "arr", Slot = i, State = "hot" };
        }
        boxes.Counters["boxed"] = Fmt((long)adds * BoxBytes);
        boxes.Tones["boxed"] = "risk";
        boxes.Focus.Add("arr");
        var inline = new SimKey { Caption = "List<int> writes each value straight into its int[]: no new objects at all.", Ms = 1900 };
        inline.Set["gen-store"] = new SimState { State = "hot" };
        inline.Counters["inline"] = "0";
        inline.Tones["inline"] = "ok";
        inline.Focus.Add("gen");
        var last = new SimKey
        {
            Caption = $"At {Fmt(rps)} requests a second, the boxes are {Bytes(BoxingBytesPerSecond(adds, rps))} of garbage every second for the GC to clear. The List<int> makes none.",
            Ms = 2600,
        };
        last.Set["gen-store"] = new SimState { State = "live" };
        for (var i = 0; i < shown; i++) { last.Set[$"box{i}"] = new SimState { State = "dead" }; }
        last.Counters["rate"] = Bytes(BoxingBytesPerSecond(adds, rps));
        last.Tones["rate"] = "risk";
        spec.Keys = [first, boxes, inline, last];
        return spec;
    }

    private static SimSpec KeyLookups(IReadOnlyDictionary<string, double> v)
    {
        var rows = Math.Clamp((int)Math.Round(v.GetValueOrDefault("rows", 100)), 1, 10_000);
        var seek = SeekWithLookupsReads(rows);
        var covering = CoveringReads(rows);
        const int MaxShown = 36;
        var shown = Math.Min(rows, MaxShown);
        var plan = rows <= LastSeekRows ? "seek" : rows >= FirstScanRows ? "scan" : "edge";
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "ix", Icon = "tree", Label = "Index on CreatedAt", Sub = "key and Id only", Tone = "blue", CellW = 30, CellH = 30,
                              X = 20, Y = 70, W = 300, H = 500, TX = 10, TY = 80, TW = 285, TH = 400 },
                new SimZone { Id = "ci", Icon = "table", Label = "Clustered index: the table", Sub = $"{Fmt(TablePages)} pages", Tone = "amber", CellW = 34, CellH = 34, Lead = 58,
                              X = 340, Y = 70, W = 640, H = 500, TX = 305, TY = 80, TW = 285, TH = 400 },
            ],
            Counters =
            [
                new SimCounter { Id = "seek", Label = "Seek + key lookups", Value = "0 reads" },
                new SimCounter { Id = "scan", Label = "Scan the table", Value = Fmt(TablePages) + " reads" },
                new SimCounter { Id = "pick", Label = "Optimizer picks", Value = "…" },
            ],
        };
        spec.Actors.Add(new SimActor { Id = "root", Kind = "object", Label = "root → leaf", Sub = "3 pages", Tone = "blue", W = 200, H = 40 });
        spec.Actors.Add(new SimActor { Id = "range", Kind = "object", Label = $"{Fmt(rows)} matching entr{(rows == 1 ? "y" : "ies")}", Sub = "each holds an Id", Tone = "blue", W = 240, H = 40 });
        spec.Actors.Add(new SimActor { Id = "tbl", Kind = "object", Label = "rows in Id order", Sub = "Total lives here", Tone = "amber", W = 240, H = 40 });
        var intro = new SimKey { Caption = $"The query needs Total for {Fmt(rows)} row{(rows == 1 ? "" : "s")} out of 200,000. The index can find them, but does not store Total.", Ms = 1900 };
        intro.Set["root"] = new SimState { X = 170, Y = 125, TX = 152, TY = 135 };
        intro.Set["tbl"] = new SimState { X = 660, Y = 125, TX = 447, TY = 135 };
        intro.Lines = [1, 2];
        var seekKey = new SimKey { Caption = "An index seek walks from the root to the first matching leaf entry: 3 reads.", Ms = 1700 };
        seekKey.Set["root"] = new SimState { State = "hot" };
        seekKey.Set["range"] = new SimState { X = 170, Y = 185, TX = 152, TY = 195, State = "hot" };
        seekKey.Counters["seek"] = "3 reads";
        seekKey.Focus.Add("ix");
        var lookups = new SimKey
        {
            Caption = $"For every matching entry, a key lookup seeks the clustered index by Id to fetch Total: about 3 more reads each{(rows > MaxShown ? $" ({MaxShown} drawn)" : "")}.",
            Ms = 2200,
        };
        lookups.Set["root"] = new SimState { State = "live" };
        lookups.Set["range"] = new SimState { State = "live" };
        for (var i = 0; i < shown; i++)
        {
            var id = $"lk{i}";
            spec.Actors.Add(new SimActor { Id = id, Kind = "token", Tone = "amber" });
            lookups.Set[id] = new SimState { In = "ci", Slot = i, State = "hot" };
        }
        lookups.Counters["seek"] = Fmt(seek) + " reads";
        lookups.Tones["seek"] = seek > TablePages ? "risk" : "warn";
        lookups.Focus.Add("ci");
        var verdict = new SimKey
        {
            Caption = plan switch
            {
                "seek" => $"{Fmt(seek)} reads is less than scanning all {Fmt(TablePages)} pages, so the optimizer seeks. It measured the same way in the run.",
                "scan" => $"{Fmt(seek)} reads of random lookups{(seek < TablePages ? ", though fewer than the scan," : "")} is costed above one sequential pass, so the optimizer scans all {Fmt(TablePages)} pages instead.",
                _ => $"Near the tipping point: in the run, 1,600 rows still used the seek and 1,800 rows switched to the scan.",
            },
            Ms = 2600,
        };
        for (var i = 0; i < shown; i++) { verdict.Set[$"lk{i}"] = new SimState { State = plan == "seek" ? "done" : "dead" }; }
        verdict.Set["tbl"] = new SimState { State = plan == "seek" ? "live" : "hot" };
        verdict.Counters["pick"] = plan switch { "seek" => "Seek + lookups", "scan" => "Scan", _ => "Either" };
        verdict.Tones["pick"] = plan == "seek" ? "ok" : "warn";
        var cover = new SimKey { Caption = $"With INCLUDE (Total) the index covers the query: no lookups, about {Fmt(covering)} reads for the same rows.", Ms = 2600 };
        for (var i = 0; i < shown; i++) { cover.Set[$"lk{i}"] = new SimState { State = "gone" }; }
        cover.Set["range"] = new SimState { Label = $"{Fmt(rows)} entries with Total", State = "done" };
        cover.Set["tbl"] = new SimState { State = "live" };
        cover.Counters["seek"] = Fmt(covering) + " reads";
        cover.Tones["seek"] = "ok";
        cover.Counters["pick"] = "Covering seek";
        cover.Tones["pick"] = "ok";
        cover.Focus.Add("ix");
        spec.Keys = [intro, seekKey, lookups, verdict, cover];
        return spec;
    }

    private static string Bytes(long b) => b >= 1_000_000
        ? (b / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB"
        : b >= 1000 ? (b / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB" : b + " bytes";

    private static string Fmt(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
}
