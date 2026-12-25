using System.Globalization;
using System.Text.Json;
using AngleSharp.Dom;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Components;
using UnderTheHood.Models;
using UnderTheHood.Services;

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

    [Theory]
    [InlineData(".sim-guess:first-child", "Not quite. You said x and y; the answer is Only y. x never changed.")]
    [InlineData(".sim-guess:last-child", "You called it: Only y. x never changed.")]
    [InlineData(".sim-skip", "The answer: Only y. x never changed.")]
    public void Options_answer_and_explanation_show_their_formatting_and_not_the_marks(string choice, string expected)
    {
        var spec = Spec();
        spec.Predict = new SimPredict { Prompt = "Which one?", Options = ["`x` **and** `y`", "Only `y`"], Answer = 1, Explanation = "`x` *never* changed.", RevealAt = 1 };
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        Assert.Equal(["<code>x</code> <strong>and</strong> <code>y</code>", "Only <code>y</code>"], cut.FindAll(".sim-guess").Select(b => b.InnerHtml.Trim()));

        cut.Find(choice).Click();
        cut.Find(".sim-scrub").Input("1");
        var reveal = cut.Find(".sim-reveal");
        Assert.Equal(expected, string.Join(' ', reveal.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Equal("<code>x</code> <em>never</em> changed.", reveal.QuerySelector(".sim-reveal-why")!.InnerHtml.Trim());
    }

    [Fact]
    public void The_note_shows_its_formatting_and_its_tooltip_plain_text()
    {
        var spec = Spec() with { Note = "Local run with `Explain`." };
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        Assert.Equal("Local run with <code>Explain</code>.", cut.Find(".sim-note").InnerHtml.Trim());
        Assert.Equal("Local run with Explain.", cut.Find(".sim-source").GetAttribute("title"));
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
    public void Full_screen_is_a_dialog_that_locks_the_page_and_closes_with_escape()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec()).Add(x => x.AutoPlay, false));
        Assert.Equal("figure", cut.Find(".sim-stage").GetAttribute("role"));

        cut.Find(".tool-full").Click();
        Assert.Contains("full", cut.Find(".sim-stage").ClassList);
        Assert.Equal("dialog", cut.Find(".sim-stage").GetAttribute("role"));
        Assert.Equal("true", cut.Find(".sim-stage").GetAttribute("aria-modal"));

        cut.Find(".sim-stage").KeyDown("Escape");
        Assert.DoesNotContain("full", cut.Find(".sim-stage").ClassList);
        Assert.Equal("figure", cut.Find(".sim-stage").GetAttribute("role"));
        Assert.Equal([true, false], ScrollLocks());
    }

    [Fact]
    public async Task Leaving_the_step_in_full_screen_gives_the_page_its_scrolling_back()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec()).Add(x => x.AutoPlay, false));
        cut.Find(".tool-full").Click();
        await DisposeComponentsAsync();
        Assert.Equal([true, false], ScrollLocks());
    }

    private IEnumerable<bool> ScrollLocks() => JSInterop.Invocations["uth.lockScroll"].Select(i => (bool)i.Arguments[1]!);

    [Fact]
    public async Task Space_plays_r_restarts_and_the_arrows_step_only_in_full_screen()
    {
        var spec = Spec();
        foreach (var k in spec.Keys) { k.Ms = 60_000; } // so that playing doesn't move on by itself
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        Task<bool> Press(string key) => cut.InvokeAsync(() => cut.Instance.OnKeyAsync(key));
        string Playing() => cut.Find(".sim-play").GetAttribute("aria-pressed")!;
        string At() => cut.Find(".sim-step").TextContent;

        Assert.True(await Press(" "));
        Assert.Equal("true", Playing());
        Assert.True(await Press(" "));
        Assert.Equal("false", Playing());

        Assert.False(await Press("ArrowRight")); // left to the lesson
        Assert.Equal("1/3", At());

        cut.Find(".tool-full").Click();
        Assert.True(await Press("ArrowRight"));
        Assert.True(await Press("ArrowRight"));
        Assert.Equal("3/3", At());
        Assert.Equal("Replay", cut.Find(".sim-play .lbl").TextContent);
        Assert.True(await Press("ArrowLeft"));
        Assert.Equal("2/3", At());

        Assert.True(await Press("r"));
        Assert.Equal("1/3", At());
        Assert.Equal("true", Playing());
    }

    [Fact]
    public async Task Keys_cannot_skip_the_question()
    {
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, Spec(predict: true)).Add(x => x.AutoPlay, false));
        cut.Find(".tool-full").Click();
        foreach (var key in new[] { " ", "r", "ArrowRight" })
        {
            Assert.True(await cut.InvokeAsync(() => cut.Instance.OnKeyAsync(key)));
        }
        Assert.NotNull(cut.Find(".sim-predict"));
        Assert.Equal("1/3", cut.Find(".sim-step").TextContent);
        Assert.Equal("false", cut.Find(".sim-play").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task The_lessons_arrow_keys_step_the_simulation_while_it_is_full_screen()
    {
        var cut = Render<UnderTheHood.Pages.LessonPage>(p => p.Add(x => x.LessonId, "resilience-polly").Add(x => x.Step, 4));
        cut.WaitForElement(".sim-skip").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".sim-predict")));
        cut.Find(".sim-scrub").Input("0"); // stops the play that skipping started
        var before = Services.GetRequiredService<NavigationManager>().Uri;

        cut.Find(".sim-stage .tool-full").Click();
        await cut.InvokeAsync(() => cut.Instance.OnKey("ArrowRight"));
        Assert.StartsWith("2/", cut.Find(".sim-step").TextContent);
        Assert.Equal(before, Services.GetRequiredService<NavigationManager>().Uri);

        cut.Find(".sim-stage .tool-full").Click();
        await cut.InvokeAsync(() => cut.Instance.OnKey("ArrowLeft"));
        cut.WaitForAssertion(() => Assert.EndsWith("#/resilience-polly/3", Services.GetRequiredService<NavigationManager>().Uri));
    }

    public static TheoryData<string, int> SimulatedSteps()
    {
        var data = new TheoryData<string, int>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(TestContent.WwwRoot, "content", "lessons"), "*.json"))
        {
            using var lesson = JsonDocument.Parse(File.ReadAllText(file));
            var steps = lesson.RootElement.GetProperty("steps");
            for (var i = 0; i < steps.GetArrayLength(); i++)
            {
                if (steps[i].TryGetProperty("sim", out _)) { data.Add(lesson.RootElement.GetProperty("id").GetString()!, i + 1); }
            }
        }
        return data;
    }

    /// <summary>
    /// The wide canvas is drawn at about 0.68 of its size beside the text on a laptop, the tall one at about 0.59 on a
    /// phone. These sizes come out at around 8 px there.
    /// </summary>
    [Theory]
    [MemberData(nameof(SimulatedSteps))]
    public async Task Text_in_the_drawings_stays_readable(string lessonId, int step)
    {
        var lesson = (await Services.GetRequiredService<ContentService>().GetLessonAsync(lessonId))!;
        var spec = lesson.Steps[step - 1].Sim!;
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        if (spec.Predict is not null) { cut.Find(".sim-skip").Click(); }

        var last = int.Parse(cut.Find(".sim-scrub").GetAttribute("max")!, CultureInfo.InvariantCulture);
        for (var k = 0; k <= last; k++)
        {
            cut.Find(".sim-scrub").Input(k.ToString(CultureInfo.InvariantCulture));
            foreach (var (canvas, least) in new[] { (".scene-wide", 12.0), (".scene-tall", 13.0) })
            {
                foreach (var text in cut.Find(canvas).QuerySelectorAll("text[style]").Where(t => t.Closest(".off") is null))
                {
                    var size = double.Parse(text.GetAttribute("style")!.Replace("font-size: ", "").Replace("px", ""), CultureInfo.InvariantCulture);
                    Assert.True(size >= least, $"{lessonId} step {step}, keyframe {k + 1}: \"{text.TextContent}\" is {size} units high on {canvas}, less than {least}");
                }
            }
        }
    }

    /// <summary>A mark that is still there was printed as it is, or has no partner in the lesson.</summary>
    [Theory]
    [MemberData(nameof(SimulatedSteps))]
    public async Task No_formatting_marks_are_left_around_the_picture(string lessonId, int step)
    {
        var lesson = (await Services.GetRequiredService<ContentService>().GetLessonAsync(lessonId))!;
        var spec = lesson.Steps[step - 1].Sim!;
        var cut = Render<SimPlayer>(p => p.Add(x => x.Spec, spec).Add(x => x.AutoPlay, false));
        var shown = cut.FindAll(".sim-predict, .sim-note").Select(e => e.TextContent).ToList();
        if (spec.Predict is { } predict)
        {
            cut.FindAll(".sim-guess")[predict.Answer == 0 ? 1 : 0].Click();
            cut.Find(".sim-scrub").Input(cut.Find(".sim-scrub").GetAttribute("max"));
            shown.Add(cut.Find(".sim-reveal").TextContent);
        }

        Assert.All(shown, text => Assert.DoesNotMatch(@"`|\*\*", text));
    }

    [Fact]
    public void Lesson_step_with_a_simulation_shows_the_player()
    {
        var cut = Render<UnderTheHood.Pages.LessonPage>(p => p.Add(x => x.LessonId, "resilience-polly").Add(x => x.Step, 2));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".sim-stage")));
        Assert.Empty(cut.FindAll(".diagram-card"));
    }
}
