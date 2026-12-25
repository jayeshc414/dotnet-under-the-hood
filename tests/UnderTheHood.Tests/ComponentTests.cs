using AngleSharp.Dom;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Components;
using UnderTheHood.Layout;
using UnderTheHood.Models;
using UnderTheHood.Pages;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class ComponentTests : BunitTestBase
{
    private static readonly Question SampleQuestion = new()
    {
        Prompt = "Pick **B**",
        Options = ["A", "B", "C"],
        Answer = 1,
        Explanation = "Because B.",
    };

    [Fact]
    public void QuestionCard_reveals_the_answer_after_a_pick()
    {
        int? picked = null;
        var cut = Render<QuestionCard>(p => p
            .Add(x => x.Question, SampleQuestion)
            .Add(x => x.SelectedChanged, v => picked = v));

        Assert.Empty(cut.FindAll(".feedback"));
        Assert.Equal("B", cut.Find(".prompt strong").TextContent);

        cut.FindAll(".option")[1].Click();

        Assert.Equal(1, picked);
        Assert.Contains("Correct", cut.Find(".feedback").TextContent);
        Assert.All(cut.FindAll(".option"), o => Assert.True(o.HasAttribute("disabled")));
    }

    [Fact]
    public void QuestionCard_without_reveal_only_marks_the_pick()
    {
        var cut = Render<QuestionCard>(p => p
            .Add(x => x.Question, SampleQuestion)
            .Add(x => x.RevealAnswer, false)
            .Add(x => x.LockAfterAnswer, false));

        cut.FindAll(".option")[2].Click();

        Assert.Contains("picked", cut.FindAll(".option")[2].ClassName);
        Assert.Empty(cut.FindAll(".feedback"));
        Assert.Empty(cut.FindAll(".option.right"));
        Assert.False(cut.FindAll(".option")[0].HasAttribute("disabled"));
    }

    [Fact]
    public void Quiz_scores_and_can_be_retaken()
    {
        (int Score, int Total)? result = null;
        var questions = new List<Question> { SampleQuestion, SampleQuestion with { Answer = 0 } };
        var cut = Render<Quiz>(p => p
            .Add(x => x.Questions, questions)
            .Add(x => x.OnFinished, r => result = r));

        cut.FindAll(".quiz-q")[0].QuerySelectorAll(".option")[1].Click(); // right
        cut.FindAll(".quiz-q")[1].QuerySelectorAll(".option")[2].Click(); // wrong
        Assert.Empty(cut.FindAll(".feedback"));                           // nothing revealed yet

        cut.Find(".btn.primary").Click();

        Assert.Equal((1, 2), result);
        Assert.Contains("1 / 2", cut.Find(".quiz-result").TextContent);
        Assert.Equal(2, cut.FindAll(".feedback").Count);

        cut.Find(".quiz-result .btn").Click();
        Assert.Empty(cut.FindAll(".quiz-result"));
        Assert.True(cut.Find(".btn.primary").HasAttribute("disabled"));
    }

    [Fact]
    public void CodeBlock_highlights_tokens()
    {
        var cut = Render<CodeBlock>(p => p.Add(x => x.Code, "var s = \"hi\"; // note"));
        Assert.Equal("var", cut.Find(".tok-k").TextContent);
        Assert.Equal("\"hi\"", cut.Find(".tok-s").TextContent);
        Assert.Equal("// note", cut.Find(".tok-c").TextContent);
        Assert.Equal("var s = \"hi\"; // note", cut.Find("pre code").TextContent);
    }

    [Fact]
    public void RichText_never_renders_raw_html()
    {
        var cut = Render<RichText>(p => p.Add(x => x.Text, "<script>alert(1)</script> and **bold**\n\nSecond"));
        Assert.Empty(cut.FindAll("script"));
        Assert.Equal(2, cut.FindAll("p").Count);
        Assert.Equal("bold", cut.Find("strong").TextContent);
    }

    [Fact]
    public void RichText_shows_code_inside_bold_and_italic_text()
    {
        var cut = Render<RichText>(p => p.Add(x => x.Text, "Return **`IQueryable<T>` and *never* a list**, *not `null`*."));
        Assert.Equal("Return <strong><code>IQueryable&lt;T&gt;</code> and <em>never</em> a list</strong>, <em>not <code>null</code></em>.", cut.Find("p").InnerHtml.Trim());
    }

    [Fact]
    public void ModulePage_shows_summaries_with_their_formatting()
    {
        var cut = Render<ModulePage>(p => p.Add(x => x.ModuleId, "generics-linq"));
        cut.WaitForAssertion(() => Assert.Equal("Where", cut.Find("p code").TextContent));
        Assert.DoesNotContain("`", cut.Markup);
    }

    [Fact]
    public void StepTimeline_reports_clicks_and_marks_questions()
    {
        var steps = new List<LessonStep>
        {
            new() { Title = "One" },
            new() { Title = "Two", Question = SampleQuestion },
            new() { Title = "Three" },
        };
        int? selected = null;
        var cut = Render<StepTimeline>(p => p
            .Add(x => x.Steps, steps)
            .Add(x => x.Current, 2)
            .Add(x => x.OnSelect, n => selected = n));

        var buttons = cut.FindAll("button");
        Assert.Equal(4, buttons.Count);
        Assert.Contains("has-q", buttons[1].ClassName);
        Assert.Equal("step", buttons[1].GetAttribute("aria-current"));
        Assert.Contains("seen", buttons[0].ClassName);

        buttons[3].Click();
        Assert.Equal(4, selected);

        Assert.Equal("Step 2 of 3", cut.Find(".tl-count").TextContent);
        Assert.Equal("2", buttons[1].TextContent);
        Assert.Equal("Step 2: Two", buttons[1].GetAttribute("aria-label"));
        var items = cut.FindAll(".timeline li");
        Assert.Contains("visited", items[0].ClassName);
        Assert.Contains("at", items[1].ClassName);
        Assert.DoesNotContain("visited", items[2].ClassName);
        Assert.Equal("Garbage collector", StepTimeline.ShortLabel("Garbage collector: who frees memory"));
    }

    [Fact]
    public void DiagramView_zoom_toggles_between_fit_and_zoomed()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram { Elements = [new DiagramElement { Id = "a", Label = "A", Visible = true }] },
        };
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0))
            .Add(x => x.Caption, "Test"));

        var zoom = cut.Find(".stage-tools .tool");
        Assert.Equal("false", zoom.GetAttribute("aria-pressed"));
        Assert.Contains("Zoom in", zoom.TextContent);
        zoom.Click();
        Assert.Equal("true", cut.Find(".stage-tools .tool").GetAttribute("aria-pressed"));
        Assert.Contains("Fit", cut.Find(".stage-tools .tool").TextContent);
        Assert.Contains("scale(", cut.Find("g.camera").GetAttribute("style"));
        var zoomed = cut.Find("g.camera").GetAttribute("style");
        cut.Find(".stage-tools .tool").Click();
        var fitted = cut.Find("g.camera").GetAttribute("style");
        Assert.NotEqual(zoomed, fitted);
    }

    [Fact]
    public void DiagramView_stage_shows_metrics_legend_and_pause()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram { Elements = [new DiagramElement { Id = "a", Label = "A", Visible = true }] },
        };
        var replays = 0;
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0))
            .Add(x => x.Metrics, [new StageMetric { Label = "Heap objects", Value = "1", Tone = "risk" }, new StageMetric { Label = "Copies", Value = "0" }])
            .Add(x => x.Legend, [new LegendItem { Tone = "blue", Label = "reference" }, new LegendItem { Kind = "dashed", Label = "weaker link" }])
            .Add(x => x.OnReplay, () => replays++));

        var metrics = cut.FindAll(".stage-metrics .metric");
        Assert.Equal(2, metrics.Count);
        Assert.Contains("metric-risk", metrics[0].ClassName);
        Assert.DoesNotContain("metric-", metrics[1].ClassName);
        Assert.Equal("1", metrics[0].QuerySelector(".mv-final")!.TextContent);

        Assert.Equal(2, cut.FindAll(".stage-legend li").Count);
        Assert.NotNull(cut.Find(".stage-legend .lg-swatch.tone-blue"));
        Assert.NotNull(cut.Find(".stage-legend .lg-line.dashed"));
        Assert.NotNull(cut.Find("svg[role=img] .grid"));

        cut.FindAll(".stage-tools .tool").Single(b => b.TextContent.Contains("Replay")).Click();
        Assert.Equal(1, replays);

        cut.FindAll(".stage-tools .tool").Single(b => b.TextContent.Contains("Pause")).Click();
        Assert.Contains("paused", cut.Find(".stage").ClassName);
        Assert.Equal("true", cut.FindAll(".stage-tools .tool").Single(b => b.TextContent.Contains("Play")).GetAttribute("aria-pressed"));
        Assert.NotNull(cut.Find("[aria-label='Show the diagram full screen']"));
    }

    [Fact]
    public void DiagramView_draws_arrows_only_when_both_ends_are_visible()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram
            {
                Elements =
                [
                    new DiagramElement { Id = "a", Visible = true },
                    new DiagramElement { Id = "b", X = 300 },
                    new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b", Visible = true },
                ],
            },
            Steps = [new LessonStep { Show = ["b"], Flow = ["ab"] }],
        };
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0)));
        Assert.Contains("off", cut.Find("[data-id=ab] path").ClassName);
        Assert.Empty(cut.FindAll(".dg-packet"));

        cut.Render(p => p.Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 1)));
        Assert.DoesNotContain("off", cut.Find("[data-id=ab] path").ClassName);
        Assert.NotNull(cut.Find(".dg-packet animateMotion"));
    }

    [Fact]
    public void DiagramView_marks_newly_shown_parts_as_entering_and_staggers_arrows_after_shapes()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram
            {
                Elements =
                [
                    new DiagramElement { Id = "a", Visible = true },
                    new DiagramElement { Id = "b", X = 300 },
                    new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b", Visible = true },
                ],
            },
            Steps = [new LessonStep { Show = ["b"] }, new LessonStep()],
        };
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0)));

        // Step 1: "b" appears, and the arrow appears with it because both ends are now shown.
        cut.Render(p => p.Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 1)));
        Assert.Contains("enter", cut.Find("[data-id=b]").ClassName);
        Assert.DoesNotContain("enter", cut.Find("[data-id=a]").ClassName);
        Assert.Contains("enter", cut.Find("[data-id=ab]").ClassName);
        Assert.Contains("--d: 0ms", cut.Find("[data-id=b]").GetAttribute("style"));
        Assert.Contains("--d: 90ms", cut.Find("[data-id=ab]").GetAttribute("style"));
        Assert.NotNull(cut.Find("[data-id=ab] mask .dg-reveal"));

        // Step 2 changes nothing, so nothing enters again.
        cut.Render(p => p.Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 2)));
        Assert.Empty(cut.FindAll(".enter"));
    }

    [Fact]
    public async Task DiagramView_can_rewind_without_transitions()
    {
        var lesson = (await TestContent.CreateService().GetLessonAsync("clr-basics"))!;
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 1))
            .Add(x => x.Instant, true));
        Assert.Contains("instant", cut.Find("svg[role=img]").ClassName);
    }

    [Fact]
    public void HomePage_lists_all_modules_and_marks_planned_ones()
    {
        UsePlannedModule("interview-drills-2");
        var cut = Render<HomePage>();
        cut.WaitForState(() => cut.FindAll(".module-card").Count > 0);

        Assert.Equal(ContentValidationTests.Modules, cut.FindAll(".module-card").Count);
        Assert.Contains("Under the Hood .NET", cut.Markup);
        Assert.DoesNotContain("Coming soon", cut.FindAll(".module-card")[0].TextContent);
        Assert.Contains("Coming soon", cut.FindAll(".module-card")[^1].TextContent);
        Assert.Contains("#/clr-basics/1", cut.Find(".hero .btn.primary").GetAttribute("href"));
    }

    [Fact]
    public async Task HomePage_offers_to_continue()
    {
        await Progress.RecordStepAsync("il-and-jit", 3);
        var cut = Render<HomePage>();
        cut.WaitForState(() => cut.FindAll(".module-card").Count > 0);
        var cta = cut.Find(".hero .btn.primary");
        Assert.Contains("Continue", cta.TextContent);
        Assert.Equal("#/il-and-jit/3", cta.GetAttribute("href"));
    }

    [Fact]
    public async Task ModulePage_shows_lessons_with_status()
    {
        await Progress.RecordQuizAsync("clr-basics", 4, 4);
        var cut = Render<ModulePage>(p => p.Add(x => x.ModuleId, "platform"));
        cut.WaitForState(() => cut.FindAll(".lesson-row").Count > 0);

        Assert.Equal(5, cut.FindAll(".lesson-row").Count);
        Assert.Contains("done", cut.FindAll(".lesson-row")[0].ClassName);
        Assert.Contains("4/4", cut.FindAll(".lesson-row")[0].TextContent);
        Assert.Equal("#/module/csharp-basics", cut.Find(".pager a").GetAttribute("href"));
    }

    [Fact]
    public void ModulePage_planned_lessons_are_not_links()
    {
        UsePlannedModule("interview-drills-2");
        var cut = Render<ModulePage>(p => p.Add(x => x.ModuleId, "interview-drills-2"));
        cut.WaitForState(() => cut.FindAll(".lesson-row").Count > 0);
        Assert.Empty(cut.FindAll("a.lesson-row"));
        Assert.Equal(8, cut.FindAll(".badge.soon").Count);
    }

    [Fact]
    public void ModulePage_lists_each_lessons_key_topics()
    {
        var cut = Render<ModulePage>(p => p.Add(x => x.ModuleId, "realtime"));
        cut.WaitForState(() => cut.FindAll(".lesson-row").Count > 0);
        var lists = cut.FindAll(".lesson-row .topics");
        Assert.Equal(cut.FindAll(".lesson-row").Count, lists.Count);
        Assert.Contains("Device registration tokens", cut.Markup);
    }

    [Fact]
    public async Task ProgressPage_summarises_and_resets()
    {
        await Progress.RecordQuizAsync("clr-basics", 3, 4);
        await Progress.RecordStepAsync("il-and-jit", 2);
        var cut = Render<ProgressPage>();
        cut.WaitForState(() => cut.FindAll(".module-progress li").Count > 0);

        var live = (await TestContent.CreateService().GetCourseAsync()).AllLessons.Count(l => l.Available);
        Assert.Equal(100 / live, cut.Instance.CoursePercent); // 1 finished lesson
        Assert.Contains("75%", cut.Markup);

        cut.Find(".danger-zone .btn.danger").Click();
        cut.Find(".danger-zone .btn.danger").Click(); // confirm
        cut.WaitForAssertion(() => Assert.Contains("Progress erased", cut.Markup));
        Assert.Empty((await Progress.GetAsync()).Lessons);
    }

    [Fact]
    public void GlossaryPage_filters_terms()
    {
        var cut = Render<GlossaryPage>(p => p.Add(x => x.Query, "hostfxr"));
        cut.WaitForState(() => cut.FindAll(".spinner").Count == 0);
        var terms = cut.FindAll("dt").Select(t => t.TextContent).ToList();
        Assert.Contains("hostfxr", terms);
        Assert.DoesNotContain("Boxing", terms);
        Assert.NotEmpty(cut.FindAll(".links a"));
    }

    [Fact]
    public void SearchPage_shows_highlighted_results()
    {
        var cut = Render<SearchPage>(p => p.Add(x => x.Query, "metadata"));
        cut.WaitForState(() => cut.FindAll(".result").Count > 0);
        Assert.NotEmpty(cut.FindAll(".result mark"));
        Assert.All(cut.FindAll(".result"), r => Assert.StartsWith("#/", r.GetAttribute("href")));
    }

    [Fact]
    public void SearchPage_typing_updates_the_url()
    {
        var nav = Services.GetRequiredService<BunitNavigationManager>();
        var cut = Render<SearchPage>();
        cut.Find("input").Input("jit");
        cut.WaitForAssertion(() => Assert.EndsWith("#/search?q=jit", nav.Uri));
    }

    [Fact]
    public void Layout_toggles_the_theme()
    {
        var cut = Render<MainLayout>(p => p.AddChildContent("<p>child</p>"));
        var toggle = cut.Find(".theme-toggle");
        Assert.Equal("Switch to dark theme", toggle.GetAttribute("aria-label"));

        cut.InvokeAsync(() => cut.Find(".theme-toggle").Click());

        cut.WaitForAssertion(() => Assert.Equal("Switch to light theme", cut.Find(".theme-toggle").GetAttribute("aria-label")));
        Assert.Equal("dark", Store.Items[ThemeService.StorageKey]);
        JSInterop.VerifyInvoke("uth.setTheme");
    }

    [Fact]
    public void Layout_highlights_the_active_section()
    {
        var cut = Render<MainLayout>(p => p.Add(x => x.Route, new HashRoute(RouteKind.Glossary)));
        var active = cut.FindAll(".site-nav a.active");
        Assert.Single(active);
        Assert.Equal("Glossary", active[0].TextContent);
    }

    [Fact]
    public void DiagramView_draws_the_scene_in_layers_on_a_fixed_stage()
    {
        var lesson = new Lesson
        {
            Title = "Boxing",
            Diagram = new Diagram
            {
                Width = 500, Height = 310,
                Elements =
                [
                    new DiagramElement { Id = "z", Kind = "zone", W = 400, H = 200, Label = "Heap", Visible = true, Sprite = "heap" },
                    new DiagramElement { Id = "a", Label = "A", Visible = true, Sprite = "jit" },
                    new DiagramElement { Id = "b", X = 300, Label = "B", Visible = true },
                    new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b", Visible = true },
                    new DiagramElement { Id = "t", Kind = "chip", W = 60, H = 26, Label = "a very long tag label", Visible = true },
                ],
            },
        };
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0))
            .Add(x => x.LessonTitle, "Boxing")
            .Add(x => x.Caption, "1. Start"));

        var svg = cut.Find("svg[role=img]");
        Assert.Equal("0 0 1000 620", svg.GetAttribute("viewBox"));
        Assert.Equal("Boxing — 1. Start", svg.GetAttribute("aria-label"));
        // 500×310 fits 960×580 at scale 580/310 = 1.871 (height limits), then is centred horizontally.
        Assert.Equal("transform: translate(32.3px, 20px) scale(1.871);", cut.Find("g.camera").GetAttribute("style"));
        Assert.NotNull(cut.Find("g.camera > g.grid [data-id=z]"));
        Assert.NotNull(cut.Find("g.camera > g.links [data-id=ab]"));
        Assert.NotNull(cut.Find("g.camera > g.nodes [data-id=a]"));
        Assert.NotNull(cut.Find("g.camera > g.tags [data-id=t]"));
        Assert.NotNull(cut.Find("g.camera > g.callouts"));

        var tag = cut.Find("[data-id=t]");
        Assert.Equal(2, tag.QuerySelectorAll("rect").Length); // body and hard shadow
        Assert.Equal("spacingAndGlyphs", tag.QuerySelector("text")!.GetAttribute("lengthAdjust"));
        Assert.Equal("a very long tag label", tag.QuerySelector("text")!.TextContent);

        Assert.NotNull(cut.Find("[data-id=a] use.sp-jit"));
        Assert.NotNull(cut.Find("[data-id=z] use.sp-heap"));
        Assert.Equal(Sprites.All.Count, cut.FindAll("defs symbol").Count);
    }

    [Fact]
    public void DiagramView_full_screen_is_an_overlay_with_a_step_bar()
    {
        var lesson = new Lesson { Diagram = new Diagram { Elements = [new DiagramElement { Id = "a", Label = "A", Visible = true }] } };
        var nexts = 0;
        var cut = Render<DiagramView>(p => p
            .Add(x => x.Diagram, lesson.Diagram)
            .Add(x => x.Frame, DiagramEngine.FrameAt(lesson, 0))
            .Add(x => x.StepLabel, "STEP 2 / 8 · Boxing")
            .Add(x => x.CanBack, true).Add(x => x.CanNext, true)
            .Add(x => x.OnNext, () => nexts++));

        Assert.Empty(cut.FindAll(".full-bar"));
        cut.InvokeAsync(() => cut.Find("[aria-label='Show the diagram full screen']").Click());
        cut.WaitForAssertion(() => Assert.Contains("full", cut.Find(".stage").ClassName));
        Assert.Equal("dialog", cut.Find(".stage").GetAttribute("role"));
        Assert.Equal("STEP 2 / 8 · Boxing", cut.Find(".full-step").TextContent);
        cut.Find(".full-bar [aria-label='Next step']").Click();
        Assert.Equal(1, nexts);

        cut.Find(".stage").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.WaitForAssertion(() => Assert.DoesNotContain(" full", cut.Find(".stage").ClassName));
    }
}
