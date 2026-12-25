using System.Text.RegularExpressions;
using UnderTheHood.Components;
using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>Timelines, browser windows and consoles: where their parts go, and what is reported when they don't fit.</summary>
public class SimDrawingTests : BunitTestBase
{
    // A timeline of 0 to 100 ms whose time area is 1,000 - 40 - 28 = 932 wide on the wide canvas.
    private static SimZone Timeline(int marks = 0) => new()
    {
        Id = "t", Label = "Main thread", X = 20, Y = 100, W = 960, H = 30 + 24 + 2 * 50 + marks * 20 + 6, CellH = 50,
        TX = 10, TY = 100, TW = 580, TH = 30 + 30 + 2 * 60 + marks * 24 + 6, TCellH = 60,
        Axis = new SimAxis { To = 100, Step = 25, Unit = "ms", Rows = ["First", "Second"], Marks = marks },
    };

    private static SimZone Window() => new()
    {
        Id = "w", Label = "shop.example/orders", Look = "window", PageW = 400, X = 100, Y = 100, W = 802, H = 331, TX = 98, TY = 100, TW = 402, TH = 331,
    };

    private static SimSpec Spec(SimZone zone, params (string Id, string Kind, SimState State)[] actors) => new()
    {
        Title = "test",
        Zones = [zone],
        Actors = [.. actors.Select(a => new SimActor { Id = a.Id, Kind = a.Kind, Label = a.Id })],
        Keys =
        [
            new SimKey { Caption = "one", Set = actors.ToDictionary(a => a.Id, a => a.State) },
            new SimKey { Caption = "two" },
        ],
    };

    private static SimState Bar(int row, double start, double length) => new() { In = "t", Slot = row, Span = [start, length] };

    [Fact]
    public void A_bar_covers_its_stretch_of_time_in_its_row()
    {
        var spec = Spec(Timeline(), ("a", "bar", Bar(0, 0, 50)), ("b", "bar", Bar(1, 50, 25)));
        var actors = SimEngine.At(spec, 0, false).Actors;
        var (a, b) = (actors[0].Box, actors[1].Box);
        Assert.Equal(34, a.X);
        Assert.Equal(932 / 2.0 - 1, a.W, 3);
        Assert.Equal(34 + 932 / 2.0, b.X, 3);
        Assert.Equal(50, b.Y - a.Y);
        Assert.True(a.Y >= 100 + 30 + 24 + SimEngine.RowTitleH(spec.Zones[0].Axis!, false));
        Assert.Empty(SimEngine.Validate(spec));
    }

    [Fact]
    public void A_very_short_bar_can_still_be_seen()
    {
        var box = SimEngine.At(Spec(Timeline(), ("a", "bar", Bar(0, 10, 0.01))), 0, false).Actors[0].Box;
        Assert.Equal(3, box.W);
    }

    [Fact]
    public void A_mark_runs_from_the_first_row_to_its_line_of_text()
    {
        var spec = Spec(Timeline(marks: 2), ("m", "mark", new SimState { In = "t", Slot = 0, Span = [50] }), ("n", "mark", new SimState { In = "t", Slot = 1, Span = [50] }));
        var actors = SimEngine.At(spec, 0, false).Actors;
        Assert.Equal(actors[0].Box.X, actors[1].Box.X);
        Assert.Equal(actors[0].Box.Y, actors[1].Box.Y);
        Assert.Equal(SimEngine.MarkH(false), actors[1].Box.H - actors[0].Box.H);
        Assert.Empty(SimEngine.Validate(spec));
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(50, false)]
    public void Bars_that_overlap_in_a_row_are_reported(double start, bool overlaps)
    {
        var errors = SimEngine.Validate(Spec(Timeline(), ("a", "bar", Bar(0, 0, 50)), ("b", "bar", Bar(0, start, 40))));
        Assert.Equal(overlaps, errors.Any(e => e.Contains("overlap")));
        Assert.Empty(SimEngine.Validate(Spec(Timeline(), ("a", "bar", Bar(0, 0, 50)), ("b", "bar", Bar(1, start, 40)))));
    }

    [Theory]
    [InlineData(-20, true)]
    [InlineData(0, true)]           // the edges touch
    [InlineData(14, false)]
    public void Boxes_on_top_of_each_other_are_reported(double gap, bool reported)
    {
        var first = Timeline();
        var below = new SimZone { Id = "z", Label = "And then", X = 20, Y = first.Y + first.H + gap, W = 960, H = 100, TX = 10, TY = first.TY + first.TH + gap, TW = 580, TH = 100 };
        var spec = Spec(first, ("a", "bar", Bar(0, 0, 50)));
        spec = new SimSpec { Title = spec.Title, Zones = [first, below], Actors = spec.Actors, Keys = spec.Keys };
        Assert.Equal(reported, SimEngine.Validate(spec).Any(e => e.Contains("zones 't' and 'z' overlap or touch")));
    }

    [Fact]
    public void Rows_that_do_not_fit_and_times_past_the_end_are_reported()
    {
        var zone = Timeline();
        var low = new SimZone { Id = "t", Label = "Low", X = 20, Y = 100, W = 960, H = 100, CellH = 50, TW = 580, TH = 400, TX = 10, TY = 100, Axis = zone.Axis };
        Assert.Contains(SimEngine.Validate(Spec(low, ("a", "bar", Bar(0, 0, 10)))), e => e.Contains("has rows that need"));
        Assert.Contains(SimEngine.Validate(Spec(zone, ("a", "bar", Bar(0, 90, 20)))), e => e.Contains("spills out"));
        Assert.Contains(SimEngine.Validate(Spec(zone, ("a", "bar", new SimState { In = "t", Span = [1, 2, 3] }))), e => e.Contains("a span that isn't"));
    }

    [Fact]
    public void Page_parts_are_placed_in_page_units_on_both_canvases()
    {
        var spec = Spec(Window(), ("b", "button", new SimState { In = "w", Box = [40, 20, 100, 30] }));
        // The page is 800 wide on the wide canvas and 400 on the tall one, for 400 page units.
        Assert.Equal(new SimRect(101 + 80, 130 + 40, 200, 60), SimEngine.At(spec, 0, false).Actors[0].Box);
        Assert.Equal(new SimRect(99 + 40, 130 + 20, 100, 30), SimEngine.At(spec, 0, true).Actors[0].Box);
    }

    [Fact]
    public void Page_parts_may_overlap_but_must_stay_on_the_page()
    {
        SimState At(params double[] box) => new() { In = "w", Box = [.. box] };
        Assert.Empty(SimEngine.Validate(Spec(Window(), ("b", "button", At(40, 20, 100, 30)), ("p", "pointer", At(60, 30, 20, 20)))));
        Assert.Contains(SimEngine.Validate(Spec(Window(), ("b", "button", At(340, 20, 100, 30)))), e => e.Contains("spills out"));
        Assert.Contains(SimEngine.Validate(Spec(Window(), ("b", "button", At(0, 0, 0, 30)))), e => e.Contains("a box that isn't"));
    }

    [Fact]
    public void A_box_keeps_its_place_until_it_gets_a_new_one()
    {
        var spec = Spec(Window(), ("b", "button", new SimState { In = "w", Box = [40, 20, 100, 30] }));
        spec.Keys[1].Set["b"] = new SimState { Label = "Saving…" };
        var after = SimEngine.At(spec, 1, false).Actors[0];
        Assert.Equal("Saving…", after.Label);
        Assert.Equal(SimEngine.At(spec, 0, false).Actors[0].Box, after.Box);
    }

    [Fact]
    public void The_player_draws_the_address_the_ruler_and_the_new_kinds()
    {
        var window = Render<SimPlayer>(p => p.Add(x => x.AutoPlay, false).Add(x => x.Spec, Spec(Window(),
            ("Save", "button", new SimState { In = "w", Box = [40, 20, 100, 30] }),
            ("", "text", new SimState { In = "w", Box = [40, 60, 300, 45] }),
            ("name", "input", new SimState { In = "w", Box = [40, 120, 200, 50], Sub = "Your name" }))));
        var wide = window.Find(".scene-wide");
        Assert.Equal("shop.example/orders", wide.QuerySelector(".sim-url")!.TextContent);
        Assert.Equal("Save", wide.QuerySelector(".sim-button-label")!.TextContent);
        Assert.Equal(6, wide.QuerySelectorAll(".sim-greek").Length);
        Assert.Contains("Your name", wide.QuerySelectorAll(".sim-sub").Select(t => t.TextContent));

        var line = Render<SimPlayer>(p => p.Add(x => x.AutoPlay, false).Add(x => x.Spec, Spec(Timeline(marks: 1),
            ("layout", "bar", Bar(0, 0, 50)), ("tiny", "bar", Bar(1, 0, 1)), ("due", "mark", new SimState { In = "t", Span = [60] }))));
        wide = line.Find(".scene-wide");
        Assert.Equal(["0", "25", "50", "75", "100 ms"], wide.QuerySelectorAll(".sim-tick-label").Select(t => t.TextContent));
        Assert.Equal(["First", "Second"], wide.QuerySelectorAll(".sim-row-title").Select(t => t.TextContent));
        Assert.Equal("due", wide.QuerySelector(".sim-moment-label")!.TextContent);
        // A bar too short for its label is drawn without it.
        Assert.Equal(["layout"], wide.QuerySelectorAll(".sim-actor .sim-label").Select(t => t.TextContent));
    }

    /// <summary>An actor that isn't on stage yet already has its first state. A rule that sets the opacity of a state must not show it early.</summary>
    [Fact]
    public void A_state_never_shows_an_actor_before_its_time()
    {
        var css = File.ReadAllText(Path.Combine(TestContent.WwwRoot, "css", "app.css"));
        var rules = Regex.Matches(css, @"(?<sel>[^{}]+)\{(?<body>[^{}]*)\}")
            .Where(m => m.Groups["body"].Value.Contains("opacity:"))
            .SelectMany(m => m.Groups["sel"].Value.Split(','))
            .Select(s => s.Trim())
            .Where(s => Regex.IsMatch(s, @"\.sim-actor\.state-[a-z]+(:not\(\.off\))?$"))
            .ToList();
        Assert.NotEmpty(rules);
        Assert.All(rules, r => Assert.EndsWith(":not(.off)", r));
    }
}
