using UnderTheHood.Components;
using UnderTheHood.Models;
using UnderTheHood.Pages;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class PracticeTests : BunitTestBase
{
    private static Drill TestDrill() => new()
    {
        Id = "gc-modes",
        Question = "What does server GC change?",
        Answer = "One heap per core.",
        FollowUps = [new() { Question = "And DATAS?", Answer = "It sizes heaps to the load." }, new() { Question = "When not?", Answer = "Tiny containers." }],
        Proof = "44 MB vs 1.3 GB (local).",
        Trap = "Server GC is always faster.",
    };

    [Fact]
    public void Drill_answer_is_hidden_until_revealed()
    {
        var cut = RenderComponent<DrillCard>(p => p.Add(x => x.LessonId, "drills-runtime").Add(x => x.Drill, TestDrill()));
        Assert.Contains("What does server GC change?", cut.Markup);
        Assert.DoesNotContain("One heap per core", cut.Markup);
        Assert.DoesNotContain("Server GC is always faster", cut.Markup);
        Assert.Empty(cut.FindAll(".drill-knew"));

        cut.Find(".drill-reveal").Click();
        Assert.Contains("One heap per core", cut.Markup);
        Assert.Equal(2, cut.FindAll(".drill-followups li").Count);
        Assert.Contains("44 MB vs 1.3 GB", cut.Find(".drill-proof").TextContent);
        Assert.Contains("always faster", cut.Find(".drill-trap").TextContent);

        cut.Find(".drill-hide").Click();
        Assert.DoesNotContain("One heap per core", cut.Markup);
    }

    [Fact]
    public async Task Marking_a_drill_saves_it_and_raises_the_callback()
    {
        string? raised = null;
        var cut = RenderComponent<DrillCard>(p => p
            .Add(x => x.LessonId, "drills-runtime").Add(x => x.Drill, TestDrill())
            .Add(x => x.OnMarked, m => raised = m));
        cut.Find(".drill-reveal").Click();
        cut.Find(".drill-again").Click();

        Assert.Equal(DrillMark.Again, raised);
        Assert.Equal("true", cut.Find(".drill-again").GetAttribute("aria-pressed"));
        Assert.Equal("false", cut.Find(".drill-knew").GetAttribute("aria-pressed"));
        Assert.Contains("is-again", cut.Find(".drill").ClassName);
        Assert.Equal(DrillMark.Again, await new ProgressService(Store).GetDrillMarkAsync("drills-runtime", "gc-modes"));

        cut.Find(".drill-knew").Click();
        Assert.Equal(DrillMark.Knew, await new ProgressService(Store).GetDrillMarkAsync("drills-runtime", "gc-modes"));
    }

    [Fact]
    public void Saved_mark_shows_on_the_card()
    {
        var cut = RenderComponent<DrillCard>(p => p
            .Add(x => x.LessonId, "drills-runtime").Add(x => x.Drill, TestDrill()).Add(x => x.InitialMark, DrillMark.Knew));
        Assert.Equal("Knew it", cut.Find(".drill-badge").TextContent);
    }

    [Fact]
    public void Recap_lists_the_lessons_drills()
    {
        UseDrills("clr-basics");
        var cut = RenderComponent<LessonPage>(p => p.Add(x => x.LessonId, "clr-basics").Add(x => x.Step, 1).Add(x => x.Recap, true));
        cut.WaitForState(() => cut.FindAll(".spinner").Count == 0);
        Assert.Equal(3, cut.FindAll(".drill-list .drill").Count);
        Assert.Contains("Q1", cut.Find(".drill").TextContent);
        Assert.Equal("#/practice", cut.Find(".drills a").GetAttribute("href"));
    }

    [Fact]
    public void Lessons_without_drills_have_no_drill_section()
    {
        var cut = RenderComponent<LessonPage>(p => p.Add(x => x.LessonId, "clr-basics").Add(x => x.Step, 1).Add(x => x.Recap, true));
        cut.WaitForState(() => cut.FindAll(".spinner").Count == 0);
        Assert.Empty(cut.FindAll(".drills"));
    }

    [Fact]
    public async Task Practice_page_brings_back_the_again_drills()
    {
        UseDrills("clr-basics");
        await Progress.MarkDrillAsync("clr-basics", "first", DrillMark.Again);
        await Progress.MarkDrillAsync("clr-basics", "second", DrillMark.Knew);

        var cut = RenderPractice();

        var cards = cut.FindAll(".practice-list .drill");
        Assert.Single(cards);
        Assert.Contains("Question first?", cards[0].TextContent);
        Assert.Equal("true", cut.Find(".practice-filter button[aria-pressed=true]").GetAttribute("aria-pressed"));
        Assert.Contains("Again (1)", cut.Find(".practice-filter").TextContent);
        Assert.Contains("Not tried (1)", cut.Find(".practice-filter").TextContent);
        Assert.Contains("All (3)", cut.Find(".practice-filter").TextContent);
        Assert.Equal("#/clr-basics/recap", cut.Find(".practice-from").GetAttribute("href"));
    }

    [Fact]
    public async Task Practice_page_keeps_a_card_after_it_is_remarked_then_counts_it()
    {
        UseDrills("clr-basics");
        await Progress.MarkDrillAsync("clr-basics", "first", DrillMark.Again);
        var cut = RenderPractice();

        cut.WaitForElement(".drill-reveal").Click();
        cut.WaitForElement(".drill-knew").Click();
        cut.WaitForAssertion(() => Assert.Contains("Again (0)", cut.Find(".practice-filter").TextContent));

        Assert.Single(cut.FindAll(".practice-list .drill"));   // stays until you switch filter
        Assert.Contains("Again (0)", cut.Find(".practice-filter").TextContent);
        Assert.Equal(DrillMark.Knew, await new ProgressService(Store).GetDrillMarkAsync("clr-basics", "first"));

        cut.FindAll(".practice-filter button").Single(b => b.TextContent.StartsWith("All")).Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".practice-list .drill").Count));
        cut.FindAll(".practice-filter button").Single(b => b.TextContent.StartsWith("Again")).Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".practice-list .drill")));
        Assert.Contains("Nothing to practise again", cut.Find(".practice-empty").TextContent);
    }

    [Fact]
    public void Practice_page_starts_with_untried_drills_when_nothing_is_marked()
    {
        UseDrills("clr-basics");
        var cut = RenderPractice();
        Assert.StartsWith("Not tried", cut.Find(".practice-filter button[aria-pressed=true]").TextContent);
        Assert.Equal(3, cut.FindAll(".practice-list .drill").Count);
    }

    private IRenderedComponent<PracticePage> RenderPractice()
    {
        var cut = RenderComponent<PracticePage>();
        cut.WaitForState(() => cut.FindAll(".practice-filter").Count > 0, TimeSpan.FromSeconds(5));
        return cut;
    }
}
