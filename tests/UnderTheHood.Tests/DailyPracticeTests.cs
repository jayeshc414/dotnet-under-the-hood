using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Components;
using UnderTheHood.Models;
using UnderTheHood.Pages;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>Today's session: which questions it picks, and the page that asks them one at a time.</summary>
public class DailyPracticeTests : BunitTestBase
{
    private PracticeService Practice => Services.GetRequiredService<PracticeService>();

    private async Task<DailySession> AnswerAllAsync(Func<int, string> mark)
    {
        var session = await Practice.GetTodayAsync();
        for (var i = 0; i < session.Items.Count; i++)
        {
            await Progress.MarkDrillAsync(session.Items[i].Group, session.Items[i].Drill.Id, mark(i));
        }
        return await Practice.GetTodayAsync();
    }

    [Fact]
    public async Task First_session_has_five_new_questions_from_five_topics()
    {
        var session = await Practice.GetTodayAsync();
        Assert.Equal(PracticeService.PerDay, session.Items.Count);
        Assert.Equal(PracticeService.PerDay, session.Items.Select(i => i.Group).Distinct().Count());
        Assert.Equal(0, session.Done);
        Assert.Equal(0, session.Streak);
        Assert.False(session.IsFinished);
        Assert.True(session.HasMore);
    }

    [Fact]
    public async Task Session_stays_the_same_all_day_and_survives_a_reload()
    {
        var first = await Practice.GetTodayAsync();
        await Progress.MarkDrillAsync(first.Items[0].Group, first.Items[0].Drill.Id, DrillMark.Again);
        Clock.Advance(TimeSpan.FromHours(3));

        var reloaded = await new PracticeService(Services.GetRequiredService<ContentService>(), new ProgressService(Store, Clock)).GetTodayAsync();
        Assert.Equal(first.Items.Select(i => i.Key), reloaded.Items.Select(i => i.Key));
        Assert.Equal(1, reloaded.Done);
    }

    [Fact]
    public async Task Next_day_starts_with_what_was_marked_again()
    {
        var first = await AnswerAllAsync(i => i is 1 or 3 ? DrillMark.Again : DrillMark.Knew);
        Clock.NextDay();

        var second = await Practice.GetTodayAsync();
        Assert.Equal([first.Items[1].Key, first.Items[3].Key], second.Items.Take(2).Select(i => i.Key));
        Assert.Equal(PracticeService.PerDay, second.Items.Count);
        Assert.Empty(second.Items.Skip(2).Select(i => i.Key).Intersect(first.Items.Select(i => i.Key)));   // the rest is new
        Assert.Equal(0, second.Done);
    }

    [Fact]
    public async Task The_longest_overdue_question_comes_first()
    {
        await Progress.MarkDrillAsync("drills-sql", (await DrillIdsAsync("drills-sql"))[4], DrillMark.Knew);         // due on day 7
        Clock.Advance(TimeSpan.FromDays(8));
        await Progress.MarkDrillAsync("drills-aspnet", (await DrillIdsAsync("drills-aspnet"))[2], DrillMark.Again);   // due on day 9
        Clock.Advance(TimeSpan.FromDays(2));

        var session = await Practice.GetTodayAsync();
        Assert.Equal(["drills-sql", "drills-aspnet"], session.Items.Take(2).Select(i => i.Group));
    }

    [Fact]
    public async Task Streak_grows_with_each_finished_day_and_ends_after_a_missed_one()
    {
        Assert.Equal(1, (await AnswerAllAsync(_ => DrillMark.Knew)).Streak);
        Clock.NextDay();
        Assert.Equal(1, (await Practice.GetTodayAsync()).Streak);          // yesterday still counts until today is over
        Assert.Equal(2, (await AnswerAllAsync(_ => DrillMark.Again)).Streak);
        Assert.Equal(2, (await Progress.GetAsync()).Daily.Finished.Count);

        Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, (await Practice.GetTodayAsync()).Streak);
        Assert.Equal(1, (await AnswerAllAsync(_ => DrillMark.Knew)).Streak);
    }

    [Fact]
    public async Task Finished_day_is_recorded_once_and_five_more_keeps_it()
    {
        await AnswerAllAsync(_ => DrillMark.Knew);
        await Practice.GetTodayAsync();
        var more = await Practice.AddMoreAsync();
        Assert.Equal(2 * PracticeService.PerDay, more.Items.Count);
        Assert.Equal(more.Items.Count, more.Items.Select(i => i.Key).Distinct().Count());
        Assert.False(more.IsFinished);
        Assert.Equal(1, more.Streak);
        await AnswerAllAsync(_ => DrillMark.Knew);
        Assert.Single((await Progress.GetAsync()).Daily.Finished);
    }

    [Fact]
    public async Task Finished_scenario_comes_back_the_next_day_as_a_story()
    {
        await Progress.RecordScenarioAsync("double-claim", 2, 4);
        Assert.DoesNotContain((await Practice.GetTodayAsync()).Items, i => i.IsStory);

        Clock.NextDay();
        var session = await Practice.GetTodayAsync();
        var story = session.Items[0];
        var scenario = (await Services.GetRequiredService<ContentService>().GetScenarioAsync("double-claim"))!;
        Assert.Equal("scenario/double-claim", story.Key);
        Assert.Contains(scenario.Title, story.Drill.Question);
        Assert.Equal(scenario.Debrief, story.Drill.Answer);
        Assert.Equal(scenario.FollowUps.Count, story.Drill.FollowUps.Count);
        Assert.Equal("#/scenario/double-claim", story.FromHref);

        await Progress.MarkDrillAsync(story.Group, story.Drill.Id, DrillMark.Knew);
        Assert.Equal(1, (await Practice.GetTodayAsync()).Done);
    }

    [Fact]
    public async Task A_session_has_at_most_two_stories()
    {
        foreach (var id in new[] { "double-claim", "p99-after-deploy", "backplane-outage" })
        {
            await Progress.RecordScenarioAsync(id, 1, 4);
        }
        Clock.NextDay();
        var session = await Practice.GetTodayAsync();
        Assert.Equal(PracticeService.StoriesPerDay, session.Items.Count(i => i.IsStory));
        Assert.Equal(PracticeService.PerDay, session.Items.Count);
        Assert.Equal(1, (await Practice.AddMoreAsync()).Items.Skip(PracticeService.PerDay).Count(i => i.IsStory));
    }

    [Fact]
    public async Task Planned_questions_that_no_longer_exist_are_left_out()
    {
        var first = await Practice.GetTodayAsync();
        await Progress.UpdateDailyAsync(d => d with { Items = ["drills-gone/what", .. d.Items.Skip(1)] });
        Assert.Equal(first.Items.Skip(1).Select(i => i.Key), (await Practice.GetTodayAsync()).Items.Select(i => i.Key));
        await Progress.UpdateDailyAsync(d => d with { Items = ["drills-gone/what"] });
        Assert.Equal(PracticeService.PerDay, (await Practice.GetTodayAsync()).Items.Count);
    }

    [Fact]
    public async Task Home_page_card_knows_the_state_without_loading_lessons()
    {
        Assert.Equal((0, 5, 0), await PeekAsync());
        var session = await Practice.GetTodayAsync();
        await Progress.MarkDrillAsync(session.Items[0].Group, session.Items[0].Drill.Id, DrillMark.Knew);
        Assert.Equal((1, 5, 0), await PeekAsync());
        await AnswerAllAsync(_ => DrillMark.Knew);
        Assert.Equal((5, 5, 1), await PeekAsync());
        Clock.NextDay();
        Assert.Equal((0, 5, 1), await PeekAsync());

        async Task<(int, int, int)> PeekAsync() { var p = await Practice.PeekAsync(); return (p.Done, p.Total, p.Streak); }
    }

    [Fact]
    public void Page_asks_one_question_at_a_time_and_sums_up()
    {
        UseDrills("clr-basics");
        var cut = RenderDaily();
        Assert.Equal("0 of 3 done", cut.Find(".daily-dots").GetAttribute("aria-label"));
        Assert.Contains("Question 1 of 3", cut.Find(".daily-count").TextContent);
        Assert.Single(cut.FindAll(".drill"));
        Assert.Contains("Question first?", cut.Find(".drill").TextContent);

        Answer(cut, ".drill-knew");
        Assert.Contains("in 7 days", cut.Find(".drill-when").TextContent);
        Next(cut, "Next question");
        Assert.Contains("Question second?", cut.Find(".drill").TextContent);
        Assert.DoesNotContain("Answer second.", cut.Markup);               // the next card starts closed

        Answer(cut, ".drill-again");
        Assert.Contains("tomorrow", cut.Find(".drill-when").TextContent);
        Next(cut, "Next question");
        Answer(cut, ".drill-knew");
        Next(cut, "Finish");

        cut.WaitForElement(".daily-done");
        Assert.Equal("Done for today", cut.Find("h1").TextContent);
        Assert.Contains("2 known, 1 to practise again", cut.Find(".daily-done").TextContent);
        Assert.Equal(["back in 7 days", "back tomorrow", "back in 7 days"], cut.FindAll(".daily-list .when").Select(w => w.TextContent.Trim()));
        Assert.Equal("1", cut.Find(".daily-head .streak b").TextContent);
        Assert.Single(cut.FindAll(".week-strip .done"));
        Assert.DoesNotContain("Five more", cut.Markup);                    // all three questions are done
    }

    [Fact]
    public async Task Page_continues_where_you_stopped()
    {
        UseDrills("clr-basics");
        await Practice.GetTodayAsync();
        await Progress.MarkDrillAsync("clr-basics", "first", DrillMark.Knew);
        var cut = RenderDaily();
        Assert.Contains("Question 2 of 3", cut.Find(".daily-count").TextContent);
        Assert.Contains("Question second?", cut.Find(".drill").TextContent);
    }

    [Fact]
    public void Changing_the_mark_before_moving_on_is_fine()
    {
        UseDrills("clr-basics");
        var cut = RenderDaily();
        Answer(cut, ".drill-knew");
        cut.Find(".drill-again").Click();
        cut.WaitForAssertion(() => Assert.Contains("tomorrow", cut.Find(".drill-when").TextContent));
        Assert.Equal("1 of 3 done", cut.Find(".daily-dots").GetAttribute("aria-label"));
        Assert.Contains("Question first?", cut.Find(".drill").TextContent);
    }

    [Fact]
    public void Midnight_starts_a_new_session()
    {
        UseDrills("clr-basics");
        var cut = RenderDaily();
        Answer(cut, ".drill-knew");
        Next(cut, "Next question");
        Clock.NextDay();
        Answer(cut, ".drill-again");                                      // the second question, but the day is over
        cut.WaitForAssertion(() => Assert.Contains("of 3", cut.Find(".daily-count").TextContent));
        Assert.Equal("1 of 3 done", cut.Find(".daily-dots").GetAttribute("aria-label"));
        Assert.Contains("Question third?", cut.Find(".drill").TextContent);   // still new, so it comes before the one due in six days
    }

    [Fact]
    public async Task Five_more_goes_on_with_new_questions()
    {
        await AnswerAllAsync(_ => DrillMark.Knew);
        var cut = RenderDaily();
        cut.Find(".daily-done button").Click();
        cut.WaitForElement(".daily-question");
        Assert.Contains("Question 6 of 10", cut.Find(".daily-count").TextContent);
    }

    [Fact]
    public async Task Stories_get_two_minutes_and_a_label()
    {
        await Progress.RecordScenarioAsync("double-claim", 2, 4);
        Clock.NextDay();
        var cut = RenderDaily();
        Assert.Contains("two minutes", cut.Find(".drill-hint").TextContent);
        Assert.Equal("Incident story", cut.Find(".drill .q-label").TextContent);
        Assert.Single(cut.FindAll(".drill-clock.long"));
    }

    [Fact]
    public async Task Daily_card_links_to_the_session()
    {
        var cut = Render<DailyCard>();
        cut.WaitForElement(".daily-card");
        Assert.Equal("#/practice/today", cut.Find("a").GetAttribute("href"));
        Assert.StartsWith("Start", cut.Find("a").TextContent);

        await AnswerAllAsync(_ => DrillMark.Knew);
        cut = Render<DailyCard>();
        cut.WaitForElement(".daily-card");
        Assert.StartsWith("Look back", cut.Find("a").TextContent);
        Assert.Contains("Done for today", cut.Markup);
        Assert.Equal("Practised on 1 of the last 7 days", cut.Find(".week-strip").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Practice_page_lists_what_is_due_first()
    {
        UseDrills("clr-basics");
        await Progress.MarkDrillAsync("clr-basics", "second", DrillMark.Again);
        Clock.NextDay();
        var cut = Render<PracticePage>();
        cut.WaitForState(() => cut.FindAll(".practice-filter").Count > 0);
        Assert.StartsWith("Due today (1)", cut.Find(".practice-filter button[aria-pressed=true]").TextContent);
        Assert.Contains("Question second?", cut.Find(".practice-list .drill").TextContent);
        Assert.Single(cut.FindAll(".daily-card"));
    }

    private async Task<List<string>> DrillIdsAsync(string lessonId) =>
        [.. (await Services.GetRequiredService<ContentService>().GetLessonAsync(lessonId))!.Drills.Select(d => d.Id)];

    private IRenderedComponent<DailyPage> RenderDaily()
    {
        var cut = Render<DailyPage>();
        cut.WaitForState(() => cut.FindAll(".daily-dots").Count > 0);
        return cut;
    }

    private static void Answer(IRenderedComponent<DailyPage> cut, string mark)
    {
        cut.WaitForElement(".drill-reveal").Click();
        cut.WaitForElement(mark).Click();
    }

    private static void Next(IRenderedComponent<DailyPage> cut, string label)
    {
        var button = cut.WaitForElement(".daily-nav button");
        Assert.StartsWith(label, button.TextContent);
        button.Click();
        cut.WaitForState(() => cut.FindAll(".daily-nav .primary").All(b => b != button));
    }
}

public class BrowserClockTests
{
    [Theory]
    [InlineData(330, 5.5)]
    [InlineData(-300, -5)]
    [InlineData(0, 0)]
    public void Uses_the_browsers_distance_from_utc(int minutes, double hours)
    {
        var clock = new BrowserClock();
        clock.SetOffset(minutes);
        Assert.Equal(TimeSpan.FromHours(hours), clock.GetLocalNow().Offset);
    }

    [Fact]
    public void Ignores_an_impossible_offset()
    {
        var clock = new BrowserClock();
        clock.SetOffset(5000);
        Assert.Equal(TimeSpan.Zero, clock.GetLocalNow().Offset);
    }
}
