using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Models;
using UnderTheHood.Pages;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class ScenarioContentTests
{
    private static readonly ContentService Content = TestContent.CreateService();

    public static TheoryData<string> ScenarioIds()
    {
        var data = new TheoryData<string>();
        foreach (var s in Content.GetScenarioListAsync().GetAwaiter().GetResult()) data.Add(s.Id);
        return data;
    }

    [Fact]
    public async Task Scenario_list_matches_the_files()
    {
        var list = await Content.GetScenarioListAsync();
        Assert.True(list.Count >= 3);
        Assert.Equal(list.Count, list.Select(s => s.Id).Distinct().Count());
        var files = Directory.GetFiles(Path.Combine(TestContent.WwwRoot, "content", "scenarios"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).ToHashSet();
        Assert.Equal(files, list.Select(s => s.Id).ToHashSet());
        Assert.All(list, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Title));
            Assert.False(string.IsNullOrWhiteSpace(s.Summary));
            Assert.Contains(s.Level, new[] { "mid", "senior" });
            Assert.InRange(s.Minutes, 3, 30);
        });
    }

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public async Task Scenario_is_well_formed(string id)
    {
        var s = await Content.GetScenarioAsync(id);
        Assert.NotNull(s);
        Assert.Equal(id, s.Id);
        var info = (await Content.GetScenarioListAsync()).Single(i => i.Id == id);
        Assert.Equal(info.Title, s.Title);
        var lessons = (await Content.GetCourseAsync()).AllLessons.Where(l => l.Available).Select(l => l.Id).ToHashSet();
        var errors = ScenarioRules.Validate(s, lessons);
        Assert.True(errors.Count == 0, string.Join("; ", errors));
    }

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public async Task Prose_highlights_cleanly(string id)
    {
        var s = (await Content.GetScenarioAsync(id))!;
        var texts = new[] { s.Setup, s.Debrief }
            .Concat(s.Stages.SelectMany(st => new[] { st.Prompt }.Concat(st.Choices.SelectMany(c => new[] { c.Text, c.Consequence }))))
            .Concat(s.FollowUps.SelectMany(f => new[] { f.Question, f.Answer }));
        foreach (var t in texts)
        {
            Assert.True(t.Count(c => c == '`') % 2 == 0, $"unbalanced backticks in: {t}");
            Assert.True(System.Text.RegularExpressions.Regex.Matches(t, @"\*\*").Count % 2 == 0, $"unbalanced bold in: {t}");
        }
    }

    [Fact]
    public void Validation_catches_broken_scenarios()
    {
        var s = new Scenario
        {
            Title = "t", Setup = "s", Debrief = "d",
            Stages =
            [
                new ScenarioStage
                {
                    Title = "a", Prompt = "p",
                    Evidence = [new Evidence { Kind = "chart", Title = "c", X = ["1", "2"], Series = [new ChartSeries { Label = "x", Points = [1] }], Marks = [new ChartMark { At = 5 }] }],
                    Choices = [new ScenarioChoice { Text = "a", Verdict = "ok", Consequence = "c" }, new ScenarioChoice { Text = "b", Verdict = "meh", Consequence = "c" }],
                },
            ],
            Lessons = ["no-such-lesson"],
        };
        var errors = ScenarioRules.Validate(s, new HashSet<string>());
        Assert.Contains(errors, e => e.Contains("1 stages"));
        Assert.Contains(errors, e => e.Contains("exactly one best"));
        Assert.Contains(errors, e => e.Contains("unknown verdict 'meh'"));
        Assert.Contains(errors, e => e.Contains("1 points for 2 x values"));
        Assert.Contains(errors, e => e.Contains("off the chart"));
        Assert.Contains(errors, e => e.Contains("unknown lesson 'no-such-lesson'"));
        Assert.Contains(errors, e => e.Contains("proof"));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(7, 8)]
    [InlineData(55, 60)]
    [InlineData(118, 120)]
    [InlineData(10068, 12000)]
    [InlineData(2423, 3000)]
    public void Axis_tops_are_round(double max, double top) => Assert.Equal(top, ScenarioRules.NiceMax(max));
}

public class ScenarioPageTests : BunitTestBase
{
    [Fact]
    public void List_links_every_scenario()
    {
        var cut = Render<ScenariosPage>();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".scenario-card").Count));
        Assert.Contains(cut.FindAll(".scenario-card h2 a"), a => a.GetAttribute("href") == "#/scenario/double-claim");
    }

    [Fact]
    public async Task Picking_choices_reveals_consequences_and_the_debrief_records_the_score()
    {
        var scenario = (await Services.GetRequiredService<ContentService>().GetScenarioAsync("double-claim"))!;
        var cut = Render<ScenarioPage>(p => p.Add(x => x.ScenarioId, "double-claim"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".scenario-stage")));
        Assert.NotEmpty(cut.FindAll(".evidence"));

        // Awaited clicks: Click() alone may return before the handler has run when the renderer is still busy.
        for (var i = 0; i < scenario.Stages.Count; i++)
        {
            var choices = scenario.Stages[i].Choices;
            var wrong = choices.FindIndex(c => c.Verdict != "best");
            var best = choices.FindIndex(c => c.Verdict == "best");
            if (i == 0)
            {
                // A wrong pick first: its consequence shows, and there is no way forward yet.
                await cut.FindAll(".choice-btn")[wrong].ClickAsync();
                Assert.Single(cut.FindAll(".consequence"));
                Assert.Empty(cut.FindAll(".scenario-nav .btn.primary"));
            }
            await cut.FindAll(".choice-btn")[best].ClickAsync();
            Assert.Contains("Best move", cut.FindAll(".choice")[best].TextContent);
            Assert.All(cut.FindAll(".choice-btn"), b => Assert.True(b.HasAttribute("disabled")));
            await cut.Find(".scenario-nav .btn.primary").ClickAsync();
        }

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".scenario-debrief")));
        Assert.Contains($"{scenario.Stages.Count - 1} of {scenario.Stages.Count}", cut.Find(".score").TextContent);
        Assert.NotEmpty(cut.FindAll(".followup"));
        Assert.Contains("Barrier", cut.Find(".scenario-debrief").TextContent);
        Assert.NotEmpty(cut.FindAll(".scenario-lessons a"));

        var saved = await Progress.GetScenarioAsync("double-claim");
        Assert.Equal(scenario.Stages.Count - 1, saved!.FirstTryBest);

        await cut.Find(".scenario-debrief .btn").ClickAsync(); // start again
        Assert.NotNull(cut.Find(".scenario-stage"));
    }

    [Fact]
    public void Unknown_scenario_says_so()
    {
        var cut = Render<ScenarioPage>(p => p.Add(x => x.ScenarioId, "nope"));
        cut.WaitForAssertion(() => Assert.Contains("not found", cut.Find("h1").TextContent));
    }

    [Fact]
    public void Chart_has_a_table_view_and_a_hover_readout()
    {
        var ev = new Evidence
        {
            Kind = "chart", Title = "Latency", Unit = "ms", X = ["0s", "1s", "2s"],
            Series = [new ChartSeries { Label = "p99", Points = [50, 60, 9000] }, new ChartSeries { Label = "p50", Points = [40, 45, 8000] }],
            Marks = [new ChartMark { At = 1, Label = "deploy" }],
        };
        var cut = Render<UnderTheHood.Components.EvidenceView>(p => p.Add(x => x.Item, ev));
        Assert.Equal(2, cut.FindAll(".ev-legend li").Count);
        Assert.Contains("deploy at 1s", cut.Find("svg").GetAttribute("aria-label"));
        Assert.Equal(3, cut.FindAll(".ev-data tbody tr").Count);
        cut.FindAll(".ev-hit")[2].MouseEnter();
        Assert.Contains("p99: 9,000 ms", cut.Find(".ev-tip").TextContent);
    }
}
