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
}
