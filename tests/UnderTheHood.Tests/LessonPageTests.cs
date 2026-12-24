using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Pages;

namespace UnderTheHood.Tests;

public class LessonPageTests : BunitTestBase
{
    private BunitNavigationManager Nav => Services.GetRequiredService<BunitNavigationManager>();

    private IRenderedComponent<LessonPage> RenderLesson(string id, int step = 1, bool recap = false)
    {
        var cut = Render<LessonPage>(p => p
            .Add(x => x.LessonId, id)
            .Add(x => x.Step, step)
            .Add(x => x.Recap, recap));
        cut.WaitForState(() => cut.FindAll(".spinner").Count == 0);
        return cut;
    }

    [Fact]
    public void Renders_the_requested_step_with_diagram_and_timeline()
    {
        var cut = RenderLesson("clr-basics", 2);

        Assert.Contains("Step 2 / 9", cut.Find(".step-count").TextContent);
        Assert.Contains("hostfxr", cut.Find(".step-card h2").TextContent);
        Assert.Equal(10, cut.FindAll(".timeline button").Count); // 9 steps + recap
        Assert.Contains("current", cut.FindAll(".timeline button")[1].ClassName);
        Assert.NotNull(cut.Find("svg[role=img]"));
    }

    [Fact]
    public void Diagram_shows_only_what_the_step_has_revealed()
    {
        var cut = RenderLesson("clr-basics", 1);
        Assert.DoesNotContain("hidden", cut.Find("[data-id=cmd]").ClassName);
        Assert.Contains("hidden", cut.Find("[data-id=gc]").ClassName);

        cut.Render(p => p.Add(x => x.Step, 7));
        Assert.DoesNotContain("hidden", cut.Find("[data-id=gc]").ClassName);
        Assert.Contains("focus", cut.Find("[data-id=gc]").ClassName);
    }

    [Fact]
    public void Next_navigates_to_the_next_step_url()
    {
        var cut = RenderLesson("clr-basics", 1);
        cut.Find(".controls .btn.primary").Click();
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/2", Nav.Uri));
    }

    [Fact]
    public void Back_is_disabled_on_the_first_step()
    {
        var cut = RenderLesson("clr-basics", 1);
        Assert.True(cut.Find(".controls .btn").HasAttribute("disabled"));
    }

    [Fact]
    public void A_question_blocks_next_until_answered()
    {
        var cut = RenderLesson("clr-basics", 3); // step 3 asks about runtimeconfig.json
        var next = cut.Find(".controls .btn.primary");
        Assert.True(next.HasAttribute("disabled"));
        Assert.Contains("Answer the question", cut.Markup);

        cut.FindAll(".question .option")[0].Click(); // a wrong answer still counts as answered

        // The answer handler is async, so wait for the re-render.
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Not quite", cut.Find(".feedback").TextContent);
            Assert.Contains("right", cut.FindAll(".question .option")[1].ClassName);
            Assert.False(cut.Find(".controls .btn.primary").HasAttribute("disabled"));
        });
        cut.Find(".controls .btn.primary").Click();
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/4", Nav.Uri));
    }

    [Fact]
    public async Task A_question_passed_before_does_not_block_again()
    {
        await Progress.RecordStepAsync("clr-basics", 5);
        var cut = RenderLesson("clr-basics", 3);
        Assert.False(cut.Find(".controls .btn.primary").HasAttribute("disabled"));
    }

    [Fact]
    public void Timeline_cannot_skip_past_an_unanswered_question()
    {
        var cut = RenderLesson("clr-basics", 1);
        cut.FindAll(".timeline button")[6].Click(); // try to jump to step 7
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/3", Nav.Uri));
        Assert.Contains("Step 3 has a question", cut.Find(".gate-note").TextContent);
    }

    [Fact]
    public void Timeline_can_go_back_freely()
    {
        var cut = RenderLesson("clr-basics", 6);
        cut.FindAll(".timeline button")[1].Click();
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/2", Nav.Uri));
    }

    [Fact]
    public void Last_step_leads_to_the_recap()
    {
        var cut = RenderLesson("dotnet-versions", 7);
        var next = cut.Find(".controls .btn.primary");
        Assert.Contains("Recap", next.TextContent);
        next.Click();
        cut.WaitForAssertion(() => Assert.EndsWith("#/dotnet-versions/recap", Nav.Uri));
    }

    [Fact]
    public async Task Visiting_a_step_records_progress()
    {
        RenderLesson("il-and-jit", 4);
        var p = await Progress.GetLessonAsync("il-and-jit");
        Assert.Equal(4, p.MaxStep);
        Assert.Equal(4, p.LastStep);
    }

    [Fact]
    public void Step_beyond_the_end_is_clamped()
    {
        var cut = RenderLesson("clr-basics", 99);
        Assert.Contains("Step 9 / 9", cut.Find(".step-count").TextContent);
    }

    [Fact]
    public void Recap_shows_interview_answer_code_traps_and_quiz()
    {
        var cut = RenderLesson("clr-basics", recap: true);
        Assert.Contains("How to answer this in an interview", cut.Markup);
        Assert.NotEmpty(cut.FindAll("pre code .tok-k"));
        Assert.Equal(5, cut.FindAll(".traps li").Count);
        Assert.Equal(4, cut.FindAll(".quiz-q").Count);
        Assert.Contains("Next: From C# to machine code", cut.Markup);
    }

    [Fact]
    public async Task Finishing_the_quiz_completes_the_lesson()
    {
        var lesson = (await TestContent.CreateService().GetLessonAsync("clr-basics"))!;
        var cut = RenderLesson("clr-basics", recap: true);

        var check = cut.Find(".quiz .btn.primary");
        Assert.True(check.HasAttribute("disabled"));

        for (var i = 0; i < lesson.Quiz.Count; i++)
        {
            var index = i;
            cut.WaitForAssertion(() => Assert.False(cut.FindAll(".quiz-q")[index].QuerySelectorAll(".option")[0].HasAttribute("disabled")));
            await cut.FindAll(".quiz-q")[i].QuerySelectorAll(".option")[lesson.Quiz[i].Answer].ClickAsync(new());
            cut.WaitForAssertion(() => Assert.Contains("picked", cut.FindAll(".quiz-q")[index].QuerySelectorAll(".option")[lesson.Quiz[index].Answer].ClassName));
        }
        await cut.Find(".quiz .btn.primary").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains($"{lesson.Quiz.Count} / {lesson.Quiz.Count}", cut.Find(".quiz-result").TextContent));
        var p = await Progress.GetLessonAsync("clr-basics");
        Assert.True(p.Completed);
        Assert.Equal(lesson.Quiz.Count, p.BestQuizScore);
    }

    [Fact]
    public void Unknown_lesson_shows_not_found()
    {
        var cut = RenderLesson("does-not-exist");
        Assert.Contains("Nothing here", cut.Markup);
    }

    [Fact]
    public void Planned_lesson_says_coming_later()
    {
        UsePlannedModule("interview-drills-2");
        var cut = RenderLesson("drills-runtime");
        Assert.Contains("planned but not written yet", cut.Markup);
    }

    [Fact]
    public async Task Arrow_keys_move_between_steps()
    {
        var cut = RenderLesson("clr-basics", 2);
        await cut.InvokeAsync(() => cut.Instance.OnKey("ArrowRight"));
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/3", Nav.Uri));
        await cut.InvokeAsync(() => cut.Instance.OnKey("ArrowLeft"));
        cut.WaitForAssertion(() => Assert.EndsWith("#/clr-basics/1", Nav.Uri));
    }

    [Fact]
    public void Registers_keyboard_handler()
    {
        RenderLesson("clr-basics", 1);
        JSInterop.VerifyInvoke("uth.registerKeys");
    }

    [Fact]
    public void Lesson_header_has_breadcrumb_chips_lede_and_outline_link()
    {
        var cut = RenderLesson("clr-basics", 1);

        var crumbs = cut.Find(".lesson-head .crumbs").TextContent;
        Assert.Contains("01. The .NET platform", crumbs);
        Assert.Contains("Lesson 1 of 5", crumbs);
        Assert.Equal("The CLR: what runs your code", cut.Find(".lesson-head h1").TextContent);

        var chips = cut.FindAll(".meta-chips .chip");
        Assert.Equal(3, chips.Count);
        Assert.Contains("12 min", chips[0].TextContent);
        Assert.Contains("Beginner", chips[1].TextContent);
        Assert.Contains("9 steps", chips[2].TextContent);

        Assert.NotNull(cut.Find(".lesson-head .lede code")); // inline code in the summary renders as code
        Assert.NotNull(cut.Find("#curriculum"));

        cut.InvokeAsync(() => cut.Find(".outline-link").Click());
        cut.WaitForAssertion(() => JSInterop.VerifyInvoke("uth.showOutline"));
    }

    [Fact]
    public void A_step_without_the_diagram_ends_its_full_screen_and_unlocks_the_page()
    {
        var cut = RenderLesson("gc-generations", 2);
        cut.InvokeAsync(() => cut.Find(".diagram-card .tool-full").Click());
        cut.WaitForAssertion(() => Assert.Equal("dialog", cut.Find(".diagram-card").GetAttribute("role")));
        Assert.Equal(true, JSInterop.VerifyInvoke("uth.lockScroll").Arguments[1]);

        cut.Render(p => p.Add(x => x.Step, 3)); // a simulation: the diagram is gone
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".sim-stage")));
        cut.WaitForAssertion(() => Assert.Equal(false, JSInterop.Invocations["uth.lockScroll"].Last().Arguments[1]));
        Assert.NotEmpty(JSInterop.Invocations["uth.showStep"]);
    }

    [Fact]
    public void Long_code_goes_on_lines_and_the_scene_makes_room()
    {
        var cut = RenderLesson("boxing", 2);
        Assert.Equal(["object o = n;", "// box: allocate, copy, store the reference"], cut.Find("svg.scene-tall").QuerySelectorAll(".sc-code-text").Select(t => t.TextContent));
        Assert.Contains("translate(0px, 24px)", cut.Find("svg.scene-tall > .sc-move").GetAttribute("style"));
        Assert.Single(cut.Find("svg.scene-wide").QuerySelectorAll(".sc-code-text"));
        Assert.Contains("translate(0px, 0px)", cut.Find("svg.scene-wide > .sc-move").GetAttribute("style"));
    }

    [Fact]
    public void Sequence_chart_draws_actors_and_messages_and_reports_them()
    {
        var cut = RenderLesson("middleware-pipeline", 2);
        var wide = cut.Find("svg.scene-wide");
        Assert.Equal(5, wide.QuerySelectorAll(".sq-actor").Length);
        Assert.Equal(8, wide.QuerySelectorAll(".sq-msg").Length);
        Assert.Contains(wide.QuerySelectorAll(".sq-note"), t => t.TextContent == "Timing: in");
        Assert.Contains("Client → A: GET /orders", cut.Find(".what-changed").TextContent);
    }

    [Fact]
    public void Grid_scene_draws_columns_cells_and_reports_new_result_rows()
    {
        var cut = RenderLesson("sql-grouping", 2);
        var wide = cut.Find("svg.scene-wide");
        Assert.Contains(wide.QuerySelectorAll(".st-colname"), t => t.TextContent == "SUM(Total)");
        Assert.Contains(wide.QuerySelectorAll(".st-gridval"), t => t.TextContent == "260.00");
        Assert.Contains("GROUP BY CustomerId: 5 rows", cut.Find(".what-changed").TextContent);
    }

    [Fact]
    public void Step_panel_has_kind_case_study_changes_key_idea_and_named_next()
    {
        var cut = RenderLesson("boxing", 1);
        Assert.Equal("Step 1 / 8", cut.Find(".step-count").TextContent);
        Assert.Equal("setup", cut.Find(".kind-pill").TextContent);
        Assert.Contains("logger", cut.Find(".case-study .cs-title").TextContent);
        Assert.NotNull(cut.Find(".case-study details summary"));
        Assert.True(cut.Find(".controls .btn.secondary").HasAttribute("disabled"));
        Assert.Contains("Next: Boxing: object o = n;", cut.Find(".controls .btn.primary").TextContent);
        Assert.Contains("n = 42", cut.Find(".what-changed").TextContent);

        var two = RenderLesson("boxing", 2);
        Assert.Equal("insight", two.Find(".kind-pill").TextContent);
        Assert.Empty(two.FindAll(".case-study"));
        Assert.Contains("heap allocation", two.Find(".key-idea").TextContent);
        Assert.Contains("Int32 (boxed) allocated", two.Find(".what-changed").TextContent);
        Assert.Contains("o → Int32 (boxed)", two.Find(".what-changed").TextContent);
        Assert.Contains("Step 2 of 8", two.Find("[role=status]").TextContent);

        var last = RenderLesson("boxing", 8);
        Assert.Equal("recap", last.Find(".kind-pill").TextContent);
        Assert.Contains("Recap and quiz", last.Find(".controls .btn.primary").TextContent);
        Assert.Contains("Strings and immutability", last.Find(".up-next").TextContent);
    }

    [Fact]
    public void Short_titles_cut_at_a_word()
    {
        Assert.Equal("Boxing: object o = n;", UnderTheHood.Services.StepPanel.ShortTitle("Boxing: `object o = n;`"));
        Assert.Equal("The garbage collector…", UnderTheHood.Services.StepPanel.ShortTitle("The garbage collector manages memory"));
    }

    [Fact]
    public void Below_the_lesson_comes_the_curriculum_and_faq()
    {
        UsePlannedModule("interview-drills-2");
        var cut = RenderLesson("boxing", 1);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("section#curriculum")));
        var cur = cut.Find("section#curriculum");
        Assert.StartsWith($"{ContentValidationTests.Modules} modules · ", cur.QuerySelector(".eyebrow")!.TextContent);
        Assert.Equal(ContentValidationTests.Modules, cur.QuerySelectorAll(".cur-card").Length);
        Assert.Equal("page", cur.QuerySelector("a[href='#/boxing/1']")!.GetAttribute("aria-current"));
        Assert.True(cur.QuerySelectorAll(".cur-lessons .planned").Length > 0);
        Assert.True(cur.QuerySelectorAll(".faq details summary h3").Length >= 4);
    }
}
