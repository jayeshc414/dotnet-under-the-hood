using UnderTheHood.Components;
using UnderTheHood.Models;

namespace UnderTheHood.Tests;

public class SimPlayerTests : BunitTestBase
{
    private static SimSpec Spec(bool predict = false) => new()
    {
        Title = "demo",
        Zones = [new SimZone { Id = "a", Label = "Zone A", X = 20, Y = 100, W = 400, H = 200 }],
        Actors = [new SimActor { Id = "x", Kind = "object", Label = "X" }],
        Counters = [new SimCounter { Id = "n", Label = "Count", Value = "0" }],
        Code = "var x = 1;\nvar y = 2;",
        Keys =
        [
            new SimKey { Caption = "First", Set = { ["x"] = new SimState { In = "a" } }, Lines = [1] },
            new SimKey { Caption = "Second", Counters = { ["n"] = "5" }, Lines = [2] },
            new SimKey { Caption = "Third" },
        ],
        Predict = predict ? new SimPredict { Prompt = "How many?", Options = ["1", "5"], Answer = 1, Explanation = "Five.", RevealAt = 1 } : null,
    };

    [Fact]
    public void Steps_forward_and_back_updating_caption_counters_and_code()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec()).Add(x => x.AutoPlay, false));
        Assert.Contains("First", cut.Find(".sim-caption").TextContent);
        Assert.Contains("sim-line on", cut.FindAll(".sim-line")[0].ClassName);

        cut.Find("button[aria-label='Next step']").Click();
        Assert.Contains("Second", cut.Find(".sim-caption").TextContent);
        Assert.Equal("5", cut.Find(".sim-count").TextContent);
        Assert.Contains("on", cut.FindAll(".sim-line")[1].ClassName);

        cut.Find("button[aria-label='Previous step']").Click();
        Assert.Contains("First", cut.Find(".sim-caption").TextContent);
        Assert.Equal("0", cut.Find(".sim-count").TextContent);
    }

    [Fact]
    public void Scrubbing_jumps_to_a_keyframe()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec()).Add(x => x.AutoPlay, false));
        cut.Find(".sim-scrub").Input("2");
        Assert.Contains("Third", cut.Find(".sim-caption").TextContent);
        Assert.Contains("3/3", cut.Find(".sim-step").TextContent);
    }

    [Fact]
    public void Prediction_is_asked_first_and_revealed_at_its_keyframe()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec(predict: true)).Add(x => x.AutoPlay, false));
        Assert.NotNull(cut.Find(".sim-predict"));
        Assert.True(cut.Find(".sim-play").HasAttribute("disabled"));

        cut.FindAll(".sim-guess")[0].Click(); // guesses "1", which is wrong
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".sim-predict")));
        cut.Find(".sim-scrub").Input("1"); // scrubbing stops the autoplay the guess started
        var reveal = cut.Find(".sim-reveal");
        Assert.Contains("wrong", reveal.ClassName);
        Assert.Contains("Five.", reveal.TextContent);
    }

    [Fact]
    public void Plays_to_the_end_on_its_own()
    {
        var spec = Spec();
        foreach (var k in spec.Keys) { k.Ms = 200; }
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        cut.Find(".sim-play").Click();
        cut.WaitForAssertion(() => Assert.Contains("Third", cut.Find(".sim-caption").TextContent), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Equal("false", cut.Find(".sim-play").GetAttribute("aria-pressed")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Sliders_rebuild_the_model()
    {
        var spec = new SimSpec
        {
            Title = "retries", Model = "retry-amplification",
            Sliders = [new SimSlider { Id = "attempts", Label = "Attempts", Min = 1, Max = 5, Value = 3 }, new SimSlider { Id = "layers", Label = "Layers", Min = 1, Max = 3, Value = 3 }],
        };
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        Assert.Contains("Model", cut.Find(".sim-source").TextContent);
        cut.FindAll(".sim-slider input")[1].Change("1");
        cut.Find(".sim-scrub").Input("4");
        cut.WaitForAssertion(() => Assert.Contains("3 calls", cut.Find(".sim-caption").TextContent));
    }

    [Fact]
    public void Lesson_step_with_a_simulation_shows_the_player()
    {
        var cut = Render<UnderTheHood.Pages.LessonPage>(p => p.Add(x => x.LessonId, "resilience-polly").Add(x => x.Step, 2));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".sim-stage")));
        Assert.Empty(cut.FindAll(".diagram-card"));
    }
}
