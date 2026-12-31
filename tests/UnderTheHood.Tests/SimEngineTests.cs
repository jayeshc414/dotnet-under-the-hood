using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class SimEngineTests
{
    private static SimSpec Spec() => new()
    {
        Title = "test",
        Zones =
        [
            new SimZone { Id = "a", Label = "A", X = 20, Y = 100, W = 300, H = 200, CellW = 100, CellH = 50 },
            new SimZone { Id = "b", Label = "B", X = 400, Y = 100, W = 300, H = 200, CellW = 100, CellH = 50, Layout = "column" },
        ],
        Actors = [new SimActor { Id = "x", Kind = "object", Label = "X" }, new SimActor { Id = "y", Kind = "token" }],
        Counters = [new SimCounter { Id = "n", Label = "N", Value = "0" }],
        Keys =
        [
            new SimKey { Caption = "one", Set = { ["x"] = new SimState { In = "a", Slot = 0 } } },
            new SimKey { Caption = "two", Set = { ["x"] = new SimState { State = "hot" }, ["y"] = new SimState { In = "a", Slot = 4 } }, Counters = { ["n"] = "1" } },
            new SimKey { Caption = "three", Set = { ["x"] = new SimState { In = "b", Slot = 1 } }, Tones = { ["n"] = "risk" } },
        ],
    };

    [Fact]
    public void Keyframes_fold_and_keep_earlier_values()
    {
        var spec = Spec();
        var f1 = SimEngine.At(spec, 1, false);
        var x = f1.Actors.Single(a => a.Actor.Id == "x");
        Assert.Equal("hot", x.State);
        Assert.True(x.Visible);
        Assert.Equal("1", f1.Counters[0].Value);

        var f2 = SimEngine.At(spec, 2, false);
        x = f2.Actors.Single(a => a.Actor.Id == "x");
        Assert.Equal("hot", x.State); // a move keeps the state
        Assert.Equal("risk", f2.Counters[0].Tone);
        Assert.Equal("1", f2.Counters[0].Value);
    }

    [Fact]
    public void Actors_not_yet_on_stage_are_hidden_where_they_will_appear()
    {
        var spec = Spec();
        var y0 = SimEngine.At(spec, 0, false).Actors.Single(a => a.Actor.Id == "y");
        var y1 = SimEngine.At(spec, 1, false).Actors.Single(a => a.Actor.Id == "y");
        Assert.False(y0.Visible);
        Assert.True(y1.Visible);
        Assert.Equal(y1.Box, y0.Box);
    }

    [Fact]
    public void Slots_flow_in_rows_or_columns()
    {
        var spec = Spec();
        // Zone a: (300 - 20) / 100 = 2 columns, so slot 4 is row 2, column 0.
        var s4 = SimEngine.SlotRect(spec.Zones[0], 4, false);
        Assert.Equal(20 + SimEngine.ZonePad, s4.X);
        Assert.Equal(100 + SimEngine.ZoneHead + 2 * 50, s4.Y);
        // Zone b flows down: (200 - 40) / 50 = 3 rows, so slot 1 is row 1, column 0.
        var b1 = SimEngine.SlotRect(spec.Zones[1], 1, false);
        Assert.Equal(400 + SimEngine.ZonePad, b1.X);
        Assert.Equal(100 + SimEngine.ZoneHead + 50, b1.Y);
    }

    [Fact]
    public void Tall_canvas_scales_zones_without_their_own_geometry()
    {
        var r = SimEngine.ZoneRect(Spec().Zones[0], true);
        Assert.Equal(new SimRect(12, 60, 180, 120), r);
    }

    [Fact]
    public void Validation_reports_broken_references()
    {
        var spec = Spec();
        spec.Keys[1].Set["ghost"] = new SimState { In = "nowhere" };
        spec.Keys[2].Caption = "";
        var errors = SimEngine.Validate(spec);
        Assert.Contains(errors, e => e.Contains("unknown actor 'ghost'"));
        Assert.Contains(errors, e => e.Contains("unknown zone 'nowhere'"));
        Assert.Contains(errors, e => e.Contains("keyframe 3 has no caption"));
        Assert.Empty(SimEngine.Validate(Spec()));
    }

    [Fact]
    public void Validation_catches_actors_outside_the_canvas()
    {
        var spec = Spec();
        spec.Keys[0].Set["y"] = new SimState { X = 995, Y = 300 };
        Assert.Contains(SimEngine.Validate(spec), e => e.Contains("'y' is outside the wide canvas"));
    }

    [Fact]
    public void Retry_model_matches_the_measured_run_at_its_defaults()
    {
        // Module 28's local run: 3 attempts in each of 3 layers sent 27 calls to the database.
        Assert.Equal(27, SimModels.RetryCalls(3, 3));
        Assert.Equal(3, SimModels.RetryCalls(3, 1));

        var spec = new SimSpec
        {
            Title = "retries", Model = "retry-amplification",
            Sliders = [new SimSlider { Id = "attempts", Min = 1, Max = 5, Value = 3 }, new SimSlider { Id = "layers", Min = 1, Max = 3, Value = 3 }],
        };
        var resolved = SimModels.Resolve(spec);
        Assert.Equal("model", resolved.Source);
        var last = SimEngine.At(resolved, resolved.Keys.Count - 1, false);
        Assert.Equal("27", last.Counters.Single(c => c.Counter.Id == "db").Value);
        Assert.Empty(SimEngine.Validate(spec));

        var oneLayer = SimModels.Resolve(spec, new Dictionary<string, double> { ["layers"] = 1 });
        Assert.Equal("3", SimEngine.At(oneLayer, oneLayer.Keys.Count - 1, false).Counters.Single(c => c.Counter.Id == "db").Value);

        // 5 attempts in 3 layers is 125 calls; only 100 tokens are drawn, and it still fits the canvas.
        var big = new Dictionary<string, double> { ["attempts"] = 5 };
        Assert.Empty(SimEngine.Validate(SimModels.Resolve(spec, big) with { Model = "", Sliders = [] }));
        Assert.Equal("125", SimEngine.At(SimModels.Resolve(spec, big), 4, false).Counters.Single(c => c.Counter.Id == "db").Value);
    }

    [Theory]
    // SQL Server 2022, 200,000-row table, forced seek + key lookups (tools/runs/webdata, lookups).
    [InlineData(1, 6)]
    [InlineData(100, 318)]
    [InlineData(1000, 3077)]
    [InlineData(2000, 6142)]
    [InlineData(10000, 30754)]
    public void Key_lookup_model_matches_the_measured_reads(int rows, int measured)
    {
        Assert.InRange(SimModels.SeekWithLookupsReads(rows), measured * 0.96, measured * 1.04 + 1);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(1000, 7)]
    [InlineData(5000, 20)]
    [InlineData(10000, 37)]
    public void Covering_model_matches_the_measured_reads(int rows, int measured)
    {
        Assert.InRange(SimModels.CoveringReads(rows), measured - 1, measured + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1700)]
    [InlineData(4000)]
    public void Key_lookup_model_is_valid_across_its_slider(int rows)
    {
        var spec = new SimSpec { Title = "t", Code = "a\nb", Model = "key-lookups", Sliders = [new SimSlider { Id = "rows", Min = 1, Max = 4000, Step = 1, Value = 100 }] };
        var resolved = SimModels.Resolve(spec, new Dictionary<string, double> { ["rows"] = rows });
        Assert.Empty(SimEngine.Validate(resolved));
    }

    [Fact]
    public void Boxing_model_uses_the_measured_box_size()
    {
        // .NET 10, x64: 1,000 adds to an ArrayList allocated 24,000 bytes; to a List<int>, 0.
        Assert.Equal(24, SimModels.BoxBytes);
        Assert.Equal(480_000, SimModels.BoxingBytesPerSecond(20, 1000));
        var spec = new SimSpec
        {
            Title = "boxing", Model = "boxing-allocations",
            Sliders = [new SimSlider { Id = "adds", Min = 1, Max = 60, Value = 20 }, new SimSlider { Id = "rps", Min = 100, Max = 5000, Step = 100, Value = 1000 }],
        };
        Assert.Empty(SimEngine.Validate(spec));
        var resolved = SimModels.Resolve(spec);
        var last = SimEngine.At(resolved, resolved.Keys.Count - 1, false);
        Assert.Equal("480 KB", last.Counters.Single(c => c.Counter.Id == "rate").Value);
        Assert.Equal(20, last.Actors.Count(a => a.Actor.Id.StartsWith("box") && a.Visible));
        foreach (var max in new Dictionary<string, double>[] { new() { ["adds"] = 60, ["rps"] = 5000 }, new() { ["adds"] = 1, ["rps"] = 100 } })
        {
            Assert.Empty(SimEngine.Validate(SimModels.Resolve(spec, max) with { Model = "", Sliders = [] }));
        }
    }

    private static SimSpec Model(string name, params (string Id, double Min, double Max, double Value)[] sliders) => new()
    {
        Title = name,
        Model = name,
        Sliders = sliders.Select(x => new SimSlider { Id = x.Id, Label = x.Id, Min = x.Min, Max = x.Max, Value = x.Value }).ToList(),
    };

    private static string Counter(SimSpec resolved, string id) => SimEngine.At(resolved, resolved.Keys.Count - 1, false).Counters.Single(c => c.Counter.Id == id).Value;

    [Theory] // servers, requests per second, load time, queries measured with cache-aside and with HybridCache (tools/runs/brokers, stampede)
    [InlineData(1, 500, 200, 107, 1)]
    [InlineData(4, 500, 200, 111, 4)]
    [InlineData(4, 1000, 100, 99, 4)]
    [InlineData(4, 2000, 200, 400, 4)]
    [InlineData(8, 1000, 400, 403, 8)]
    public void Stampede_model_matches_the_runs(int servers, int rps, int loadMs, int plain, int hybrid)
    {
        Assert.InRange(SimModels.StampedeQueries(rps, loadMs), plain * 0.88, plain * 1.12);
        Assert.Equal(hybrid, SimModels.CoalescedQueries(rps, loadMs, servers));
    }

    [Fact]
    public void Jitter_model_matches_the_run()
    {
        Assert.InRange(SimModels.BusiestSecond(10_000, 60), 105, 116); // the run counted 110
        Assert.Equal(10_000, SimModels.BusiestSecond(10_000, 0));
    }

    [Theory] // consumers of a 6-partition topic: messages a second and idle members measured on Kafka 4.1 (tools/runs/brokers, kafka)
    [InlineData(1, 188, 0)]
    [InlineData(2, 378, 0)]
    [InlineData(3, 565, 0)]
    [InlineData(6, 1131, 0)]
    [InlineData(8, 1132, 2)]
    public void Consumer_group_model_matches_the_runs(int consumers, int measured, int idle)
    {
        Assert.InRange(SimModels.GroupCapacity(6, consumers), measured * 0.98, measured * 1.02);
        Assert.Equal(idle, SimModels.GroupAssignment(6, consumers).Count(n => n == 0));
        Assert.Equal(6, SimModels.GroupAssignment(6, consumers).Sum());
    }

    [Fact]
    public void Lag_follows_the_consumers_with_more_partitions()
    {
        // 5 partitions on 3 consumers: two own two partitions each, so those lag even though the group as a whole could keep up.
        var lag = SimModels.LagPerSecond(5, 3, 500);
        Assert.Equal(500 / 5.0 - 188 / 2.0, lag[0], 3);
        Assert.Equal(0, lag[2]);
        Assert.All(SimModels.LagPerSecond(6, 6, 1000), l => Assert.Equal(0, l));
    }

    [Fact]
    public void Service_call_model_matches_the_lesson_and_the_second_run()
    {
        Assert.Equal((205, 41, 65), SimModels.CallTimes(5, 35));
        var (inTurn, parallel, batched) = SimModels.CallTimes(12, 35); // measured: 526, 44 and 111 ms
        Assert.InRange(inTurn, 526 * 0.92, 526);
        Assert.InRange(parallel, 44 * 0.92, 44);
        Assert.InRange(batched, 111 * 0.92, 111);
    }

    [Theory]
    [InlineData("cache-stampede", "rps", 10, 1000, "load", 20, 500, "servers", 1, 8)]
    [InlineData("ttl-jitter", "jitter", 0, 120, "keys", 1000, 50000, "", 0, 0)]
    [InlineData("consumer-group", "partitions", 1, 12, "consumers", 1, 12, "incoming", 100, 2400)]
    [InlineData("service-calls", "items", 1, 20, "percall", 1, 100, "", 0, 0)]
    public void Models_stay_valid_at_the_ends_of_their_sliders(string model, string a, double aMin, double aMax, string b, double bMin, double bMax, string c, double cMin, double cMax)
    {
        foreach (var x in new[] { aMin, (aMin + aMax) / 2, aMax })
        {
            foreach (var y in new[] { bMin, (bMin + bMax) / 2, bMax })
            {
                foreach (var z in c.Length == 0 ? [0] : new[] { cMin, (cMin + cMax) / 2, cMax })
                {
                    var sliders = new List<(string, double, double, double)> { (a, aMin, aMax, x), (b, bMin, bMax, y) };
                    if (c.Length > 0) { sliders.Add((c, cMin, cMax, z)); }
                    var errors = SimEngine.Validate(Model(model, [.. sliders]));
                    Assert.True(errors.Count == 0, $"{model} at {x}, {y}, {z}: {string.Join("; ", errors.Take(3))}");
                }
            }
        }
    }

    [Fact]
    public void Consumer_group_shows_the_idle_member_and_the_lag()
    {
        var spec = SimModels.Resolve(Model("consumer-group", ("partitions", 1, 12, 3), ("consumers", 1, 12, 4), ("incoming", 100, 2400, 700)));
        Assert.Equal("3 of 4", Counter(spec, "busy"));
        Assert.Equal("564", Counter(spec, "cap"));
        Assert.Equal("8,160", Counter(spec, "lag"));
        Assert.Equal("waiting", SimEngine.At(spec, spec.Keys.Count - 1, false).Actors.Single(a => a.Actor.Id == "c3").State);
    }

    [Theory]
    // Chromium's widths for three boxes with 60, 120 and 240 px of content and 10 px gaps (tools/runs/browser, css.js flex).
    [InlineData(300, new[] { 60.0, 120, 240 }, new[] { 60.0, 120, 240 })]
    [InlineData(400, new[] { 60.0, 120, 240 }, new[] { 60.0, 120, 240 })]
    [InlineData(500, new[] { 120.0, 120, 240 }, new[] { 80.0, 140, 260 })]
    [InlineData(600, new[] { 170.0, 170, 240 }, new[] { 113.33, 173.33, 293.33 })]
    [InlineData(700, new[] { 220.0, 220, 240 }, new[] { 146.67, 206.67, 326.67 })]
    [InlineData(800, new[] { 260.0, 260, 260 }, new[] { 180.0, 240, 360 })]
    [InlineData(900, new[] { 293.33, 293.33, 293.33 }, new[] { 213.33, 273.33, 393.33 })]
    public void Flex_model_matches_the_browser(int row, double[] one, double[] auto)
    {
        Assert.All(SimModels.FlexWidths(row, fromContent: false).Zip(one), p => Assert.Equal(p.Second, p.First, 0.02));
        Assert.All(SimModels.FlexWidths(row, fromContent: true).Zip(auto), p => Assert.Equal(p.Second, p.First, 0.02));
    }

    [Theory]
    // Columns and card widths from Chromium for minmax(220px, 1fr) with a 16 px gap (tools/runs/browser, css.js grid).
    [InlineData(480, 6, 2, 232, 2, 232)]
    [InlineData(700, 6, 3, 222.67, 3, 222.67)]
    [InlineData(700, 2, 3, 222.67, 2, 342)]
    [InlineData(720, 2, 3, 229.33, 2, 352)]
    [InlineData(960, 2, 4, 228, 2, 472)]
    [InlineData(1200, 2, 5, 227.2, 2, 592)]
    [InlineData(1200, 6, 5, 227.2, 5, 227.2)]
    public void Grid_model_matches_the_browser(int row, int cards, int fillColumns, double fillWidth, int fitColumns, double fitWidth)
    {
        var (columns, width) = SimModels.GridColumns(row, cards, fit: false);
        Assert.Equal(fillColumns, columns);
        Assert.Equal(fillWidth, width, 0.02);
        (columns, width) = SimModels.GridColumns(row, cards, fit: true);
        Assert.Equal(fitColumns, columns);
        Assert.Equal(fitWidth, width, 0.02);
    }

    public static TheoryData<string, string, double, double, double, double> CssSettings()
    {
        var data = new TheoryData<string, string, double, double, double, double>();
        for (var w = 300; w <= 900; w += 100) { data.Add("flex-share", "", w, 300, 900, 1); }
        foreach (var w in new[] { 460, 700, 960, 1200 }) { for (var c = 1; c <= 6; c++) { data.Add("grid-columns", "cards", w, 460, 1200, c); } }
        return data;
    }

    [Theory]
    [MemberData(nameof(CssSettings))]
    public void Css_models_stay_on_the_canvas(string model, string second, double width, double min, double max, double cards)
    {
        var spec = new SimSpec { Title = "test", Model = model, Sliders = [new SimSlider { Id = "width", Label = "Width", Min = min, Max = max, Value = width }] };
        if (second.Length > 0) { spec.Sliders.Add(new SimSlider { Id = second, Label = "Cards", Min = 1, Max = 6, Value = cards }); }
        Assert.Empty(SimEngine.Validate(spec));
    }

    [Theory]
    // 200,000 simulated projects each (tools/runs/discovery, dial).
    [InlineData(1, 3, 7.6, 10.9)]
    [InlineData(4, 1.5, 22.0, 23.6)]
    [InlineData(7, 1.5, 38.5, 40.6)]
    [InlineData(7, 3, 55.8, 62.9)]
    [InlineData(7, 5, 78.9, 92.9)]
    [InlineData(12, 5, 135.5, 153.6)]
    public void Estimate_model_matches_the_simulated_projects(int pieces, double worst, double half, double most)
    {
        Assert.Equal(1, SimModels.ProjectSpread(pieces, worst).Sum(), 0.001);
        Assert.Equal(half, SimModels.ProjectDays(pieces, worst, 0.5), 0.3);
        Assert.Equal(most, SimModels.ProjectDays(pieces, worst, 0.85), 0.3);
    }

    [Fact]
    public void Planning_models_count_right()
    {
        Assert.Equal([80, 64, 51, 41], Enumerable.Range(1, 4).Select(t => SimModels.AllOnTime(t, 80)));
        var (turns, queue) = SimModels.FinishDays(3, 0);
        Assert.Equal([29, 29.5, 30], turns);
        Assert.Equal([10, 20, 30], queue);
        Assert.True(SimModels.FinishDays(3, 20).Turns[0] > 36);
    }

    [Theory]
    // Arithmetic in tools/runs/webhooks, days: messages, lost, the middle one and the last one in hours after the outage.
    [InlineData(8, 48, 0, 1.8, 9.9)]
    [InlineData(62, 372, 0, 7.9, 23.9)]
    [InlineData(120, 720, 267, 7.6, 23.9)]
    public void Webhook_model_matches_the_run(double away, int all, int lost, double middle, double last)
    {
        var arrivals = SimModels.WebhookArrivals(away, 10);
        var here = arrivals.Where(a => a is not null).Select(a => a!.Value).Order().ToList();
        Assert.Equal((all, lost), (arrivals.Count, arrivals.Count(a => a is null)));
        Assert.Equal(middle, here[here.Count / 2], 0.06);
        Assert.Equal(last, here[^1], 0.06);
        Assert.All(SimModels.WebhookArrivals(away, 3), a => Assert.Null(a));
    }

    [Fact]
    public void Night_model_matches_the_run()
    {
        // tools/runs/limits: 48,000 articles at 45 a second took 17.6 minutes, in lists of 100 it was 11.8 seconds with the start.
        Assert.Equal(17.6, SimModels.SyncHours(48_000, 50, 1) * 60, 0.3);
        Assert.Equal(11.8, SimModels.SyncHours(48_000, 50, 100) * 3600, 1.3);
    }

    [Theory]
    [InlineData(1_000, 7.1)]
    [InlineData(2_000, 13.9)]
    [InlineData(2_232, 15.7)]
    [InlineData(2_565, 19.1)]
    [InlineData(10_013, 54.8)]
    [InlineData(10_338, 56.8)]
    [InlineData(51_946, 98.7)]
    public void Sample_model_matches_the_run(int wrong, double seen)
    {
        // tools/runs/moving, checks: 2,000 times 100 random orders of 1.3 million were compared.
        Assert.Equal(seen, SimModels.SeenBySample(wrong, 1_300_000, 100), 2.0);
    }

    [Fact]
    public void Load_model_counts_only_whole_portions()
    {
        // Without a break it's rows by speed; in one go it never gets finished if the line breaks earlier.
        Assert.Equal(98.4, SimModels.LoadMinutes(SimModels.RowsToMove, 1_000, SimModels.RowsToMove, 120)!.Value, 0.1);
        Assert.Null(SimModels.LoadMinutes(SimModels.RowsToMove, 1_000, SimModels.RowsToMove, 30));
        // 6.7 minutes for a portion: four fit into half an hour, and 3.3 minutes are lost each time.
        Assert.Equal(108.4, SimModels.LoadMinutes(SimModels.RowsToMove, 1_000, 400_000, 30)!.Value, 0.1);
        Assert.Null(SimModels.LoadMinutes(SimModels.RowsToMove, 1_000, 2_000_000, 30));
    }

    public static TheoryData<string, double, double> PlanningSettings()
    {
        var data = new TheoryData<string, double, double>();
        for (var n = 1; n <= 12; n++) { foreach (var f in new[] { 1.5, 3, 5 }) { data.Add("estimate-range", n, f); } }
        for (var n = 1; n <= 8; n++) { foreach (var c in new[] { 50, 80, 95 }) { data.Add("all-on-time", n, c); } }
        for (var n = 2; n <= 4; n++) { foreach (var l in new[] { 0, 20, 40 }) { data.Add("one-by-one", n, l); } }
        foreach (var n in new[] { 1, 2, 5, 8, 12, 24, 36, 62, 75, 76, 100, 120 }) { foreach (var t in new[] { 3, 5, 7, 10 }) { data.Add("webhook-retries", n, t); } }
        foreach (var n in new[] { 50, 250, 1000, 2000 }) { foreach (var r in new[] { 10, 50, 200 }) { data.Add("sync-night", n, r); } }
        foreach (var n in new[] { 1000, 2000, 5000, 10000 }) { foreach (var e in new[] { 10, 30, 60, 120 }) { data.Add("load-breaks", n, e); } }
        foreach (var n in new[] { 500, 2000, 10000, 52000 }) { foreach (var p in new[] { 20, 100, 1000, 3000 }) { data.Add("sample-check", n, p); } }
        foreach (var n in new[] { 0, 1, 2, 5, 10 }) { foreach (var l in new[] { 0, 5, 40, 90 }) { data.Add("restart-loop", n, l); } }
        foreach (var n in new[] { 1, 2, 5, 10 }) { foreach (var g in new[] { 1, 3, 7, 14 }) { data.Add("update-rings", n, g); } }
        foreach (var n in new[] { 4, 8, 12, 32, 64, 128 }) { foreach (var k in new[] { 1, 2, 3 }) { data.Add("narrowing", n, k); } }
        foreach (var n in new[] { 1, 11, 101, 401, 501 }) { foreach (var w in new[] { 1, 10, 25, 50 }) { data.Add("far-away", n, w); } }
        return data;
    }

    // Counted with a real program: tools/runs/afar, narrow
    [Fact]
    public void Halving_takes_as_many_tries_as_in_the_run()
    {
        var tries = SimModels.Halves(32, 9, 24);
        Assert.Equal([false, false, true, false, false, false, false, true, false, false, true, true], tries);
        Assert.All(Enumerable.Range(1, 64), i => Assert.True(SimModels.Halves(64, i).Count <= 8));
    }

    // Measured with a relay between the program and SQL Server: tools/runs/afar, lab.sh slow
    [Theory]
    [InlineData(401, 0.63, 1, 234)]
    [InlineData(401, 10.22, 1, 4162)]
    [InlineData(401, 10.22, 8, 548)]
    public void Page_time_is_close_to_the_run(int asks, double way, int together, double measured) => Assert.InRange(SimModels.PageTime(asks, way, together) / measured, 0.88, 1.12);

    // Measured with a real systemd: tools/runs/onsite, lab.sh service
    [Theory]
    [InlineData(0, 40, 5, null, 2.5)]    // as it comes out of the box: gives up after 2.5 seconds
    [InlineData(1, 40, 5, null, 7.0)]    // measured: 6.8
    [InlineData(5, 40, 9, 43.6, null)]   // 8 restarts, up at the first try after the database is there
    public void Restart_model_matches_systemd(double pause, double late, int starts, double? up, double? givesUp)
    {
        var (all, runs, gone) = SimModels.Restarts(pause, late, 5);
        Assert.Equal(starts, all.Count);
        Assert.Equal(up, runs is { } r ? Math.Round(r, 1) : null);
        Assert.Equal(givesUp, gone is { } g ? Math.Round(g, 1) : null);
    }

    [Fact]
    public void A_pause_of_two_seconds_is_enough_for_systemd_never_to_give_up() => Assert.Null(SimModels.Restarts(2, 600, 5).GivesUp);

    [Theory]
    [InlineData(2, 7, 3, 4, 10, 2)]     // 2, 8 and 30 customers; numbers 4 and 8 have it, somebody calls on day 10, the last ring is spared
    [InlineData(2, 2, 3, 4, 5, 10)]     // the third ring begins before the call
    [InlineData(4, 7, 3, 4, 3, 1)]      // the first ring already has one
    [InlineData(2, 7, 3, 20, 17, 2)]    // so rare that only the last ring has it
    public void Rings_spare_whoever_would_have_come_later(int first, int gap, int notice, int every, int day, int hit)
    {
        var (sizes, bad, noticed, broken) = SimModels.Rings(first, gap, notice, every);
        Assert.Equal(40, sizes.Sum());
        Assert.Equal(40 / every, bad.Sum());
        Assert.Equal(day, noticed);
        Assert.Equal(hit, broken);
    }

    [Theory]
    [MemberData(nameof(PlanningSettings))]
    public void Planning_models_stay_on_the_canvas(string model, double count, double second)
    {
        SimSlider[] sliders = model switch
        {
            "estimate-range" => [new() { Id = "pieces", Min = 1, Max = 12, Value = count }, new() { Id = "worst", Min = 1.5, Max = 5, Step = 0.5, Value = second }],
            "all-on-time" => [new() { Id = "teams", Min = 1, Max = 8, Value = count }, new() { Id = "chance", Min = 50, Max = 95, Step = 5, Value = second }],
            "webhook-retries" => [new() { Id = "away", Min = 1, Max = 120, Value = count }, new() { Id = "tries", Min = 3, Max = 10, Value = second }],
            "sync-night" => [new() { Id = "items", Min = 50, Max = 2000, Step = 50, Value = count }, new() { Id = "rate", Min = 10, Max = 200, Step = 10, Value = second }, new() { Id = "list", Min = 1, Max = 500, Value = 100 }],
            "load-breaks" => [new() { Id = "speed", Min = 1000, Max = 10000, Step = 1000, Value = count }, new() { Id = "every", Min = 10, Max = 120, Step = 10, Value = second }, new() { Id = "size", Min = 50, Max = 2000, Step = 50, Value = 400 }],
            "sample-check" => [new() { Id = "wrong", Min = 500, Max = 52000, Step = 500, Value = count }, new() { Id = "picked", Min = 20, Max = 3000, Step = 20, Value = second }],
            "restart-loop" => [new() { Id = "pause", Min = 0, Max = 10, Value = count }, new() { Id = "late", Min = 0, Max = 90, Step = 5, Value = second }, new() { Id = "limit", Min = 1, Max = 20, Value = 5 }],
            "update-rings" => [new() { Id = "first", Min = 1, Max = 10, Value = count }, new() { Id = "gap", Min = 1, Max = 14, Value = second }, new() { Id = "notice", Min = 1, Max = 14, Value = 3 }, new() { Id = "every", Min = 2, Max = 20, Value = 4 }],
            "narrowing" => [new() { Id = "n", Min = 4, Max = 128, Step = 4, Value = count }, new() { Id = "together", Min = 1, Max = 3, Value = second }, new() { Id = "each", Min = 1, Max = 30, Value = 10 }],
            "far-away" => [new() { Id = "asks", Min = 1, Max = 501, Step = 10, Value = count }, new() { Id = "way", Min = 1, Max = 50, Value = second }, new() { Id = "together", Min = 1, Max = 8, Value = 1 }],
            _ => [new() { Id = "customers", Min = 2, Max = 4, Value = count }, new() { Id = "loss", Min = 0, Max = 40, Step = 5, Value = second }],
        };
        Assert.Empty(SimEngine.Validate(new SimSpec { Title = "test", Model = model, Sliders = [.. sliders] }));
    }
}
