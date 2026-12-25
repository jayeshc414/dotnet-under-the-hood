using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Components;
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
        Assert.Equal(info.Lessons, s.Lessons);
        Assert.True(SimIcons.Has(info.Icon), $"unknown icon '{info.Icon}'");
        if (s.Proof is { Source.Length: > 0 } proof)
        {
            Assert.True(File.Exists(Path.Combine(TestContent.RepoRoot, proof.Source)), $"no file at {proof.Source}");
        }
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

    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public async Task Best_choice_is_not_always_in_the_same_place(string id)
    {
        var s = (await Content.GetScenarioAsync(id))!;
        Assert.True(s.Stages.Select(st => st.Choices.FindIndex(c => c.Verdict == "best")).Distinct().Count() > 1, "the best choice has the same position in every stage");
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

    [Fact]
    public void Mark_labels_stay_inside_the_chart_and_never_touch()
    {
        // Two moments close together on a phone: the first label goes one row higher, so that the second line ends below it.
        // The label near the right edge goes left of its line.
        var labels = ScenarioRules.PlaceMarks([(130, "release starts"), (174, "rollback"), (355, "all back to normal")], 48, 366);
        Assert.Equal([new MarkLabel(130, 1, false, "release starts"), new MarkLabel(174, 0, false, "rollback"), new MarkLabel(355, 0, true, "all back to normal")], labels);
        Assert.Equal([135d, 179, 350], labels.Select(l => l.X));
        // Here the second label stands left of its line, right where the first line is, so the second one goes up.
        Assert.Equal([new MarkLabel(170, 0, false, "deploy"), new MarkLabel(260, 1, true, "rollback flag sent")],
            ScenarioRules.PlaceMarks([(170, "deploy"), (260, "rollback flag sent")], 48, 366));
        Assert.Empty(ScenarioRules.PlaceMarks([], 0, 100));
    }
}

public class ScenarioPageTests : BunitTestBase
{
    [Fact]
    public async Task List_links_every_scenario()
    {
        var total = (await Services.GetRequiredService<ContentService>().GetScenarioListAsync()).Count;
        var cut = Render<ScenariosPage>();
        cut.WaitForAssertion(() => Assert.Equal(total, cut.FindAll(".scenario-card").Count));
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
            Assert.Contains("Best answer", cut.FindAll(".choice")[best].TextContent);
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
    public async Task Each_stage_and_the_debrief_start_at_their_heading()
    {
        var scenario = (await Services.GetRequiredService<ContentService>().GetScenarioAsync("double-claim"))!;
        var cut = Render<ScenarioPage>(p => p.Add(x => x.ScenarioId, "double-claim"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".scenario-stage")));
        Assert.Empty(JSInterop.Invocations["uth.show"]);                        // opening the page doesn't scroll
        foreach (var stage in scenario.Stages)
        {
            await cut.FindAll(".choice-btn")[stage.Choices.FindIndex(c => c.Verdict == "best")].ClickAsync();
            await cut.Find(".scenario-nav .btn.primary").ClickAsync();
        }
        var targets = JSInterop.Invocations["uth.show"].Select(i => (string?)i.Arguments[0]).ToList();
        Assert.Equal([.. Enumerable.Repeat("#stage-title", scenario.Stages.Count - 1), "#debrief-title"], targets);
        Assert.NotNull(cut.Find("#debrief-title"));
    }

    [Fact]
    public async Task Area_filter_narrows_the_list_and_finished_ones_are_counted()
    {
        var list = await Services.GetRequiredService<ContentService>().GetScenarioListAsync();
        await Progress.RecordScenarioAsync("double-claim", 2, 3);
        var cut = Render<ScenariosPage>();
        cut.WaitForAssertion(() => Assert.Contains($"1 of {list.Count}", cut.Find(".scenario-progress").TextContent));

        var chip = cut.FindAll(".filter-chip").Single(b => b.TextContent.StartsWith("Data", StringComparison.Ordinal));
        await chip.ClickAsync();
        Assert.Equal(list.Count(s => s.Area == "Data"), cut.FindAll(".scenario-card").Count);
        Assert.Equal("true", cut.FindAll(".filter-chip").Single(b => b.TextContent.StartsWith("Data", StringComparison.Ordinal)).GetAttribute("aria-pressed"));
        await cut.FindAll(".filter-chip")[0].ClickAsync();
        Assert.Equal(list.Count, cut.FindAll(".scenario-card").Count);
    }

    [Fact]
    public void Recap_links_to_incidents_that_use_the_lesson()
    {
        var cut = Render<LessonPage>(p => p.Add(x => x.LessonId, "transactions-isolation").Add(x => x.Recap, true));
        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll(".lesson-scenarios a"), a => a.GetAttribute("href") == "#/scenario/double-claim"));
    }

    [Fact]
    public void Recap_shows_the_closest_incidents_first()
    {
        var cut = Render<LessonPage>(p => p.Add(x => x.LessonId, "resilience-polly").Add(x => x.Recap, true));
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".lesson-scenarios a").Count));
        Assert.Contains("#/scenario/one-slow-service", cut.FindAll(".lesson-scenarios a").Take(2).Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public void Code_evidence_colours_added_and_removed_lines()
    {
        var ev = new Evidence { Kind = "code", Title = "The change", Lang = "diff", Code = " app.UseRouting();\n-app.UseAuthentication();\n+app.UseAuthorization();" };
        Assert.Empty(ScenarioRules.ValidateEvidence(ev));
        var cut = Render<UnderTheHood.Components.EvidenceView>(p => p.Add(x => x.Item, ev));
        Assert.Equal(3, cut.FindAll(".dl").Count);
        Assert.Equal("+app.UseAuthorization();", cut.Find(".dl-add").TextContent);
        Assert.Equal("-app.UseAuthentication();", cut.Find(".dl-del").TextContent);

        Assert.Contains(ScenarioRules.ValidateEvidence(new Evidence { Kind = "code", Title = "t", Lang = "diff", Code = "x" }), e => e.Contains("diff line"));
        Assert.Contains(ScenarioRules.ValidateEvidence(new Evidence { Kind = "code", Title = "t", Lang = "cobol", Code = "x" }), e => e.Contains("cobol"));
        Assert.Contains(ScenarioRules.ValidateEvidence(new Evidence { Kind = "code", Title = "t" }), e => e.Contains("needs code"));
    }

    [Fact]
    public void Table_evidence_shows_bold_and_code_and_other_code_languages_are_coloured()
    {
        var table = new Evidence { Kind = "table", Title = "Two places", Columns = ["Cookie", "Next call"], Rows = [["`SameSite=Lax`", "**401**"]] };
        Assert.Empty(ScenarioRules.ValidateEvidence(table));
        var cut = Render<EvidenceView>(p => p.Add(x => x.Item, table));
        Assert.Equal("401", cut.Find("td strong").TextContent);
        Assert.Equal("SameSite=Lax", cut.Find("td code").TextContent);
        Assert.Contains(ScenarioRules.ValidateEvidence(new Evidence { Kind = "table", Title = "The `cookie`", Columns = ["a"], Rows = [["b"]] }), e => e.Contains("plain text"));

        var razor = new Evidence { Kind = "code", Title = "The page", Lang = "razor", Code = "<td>@order.Number</td>" };
        Assert.Empty(ScenarioRules.ValidateEvidence(razor));
        Assert.NotEmpty(Render<EvidenceView>(p => p.Add(x => x.Item, razor)).FindAll("code span"));
    }

    [Fact]
    public void Unknown_scenario_says_so()
    {
        var cut = Render<ScenarioPage>(p => p.Add(x => x.ScenarioId, "nope"));
        cut.WaitForAssertion(() => Assert.Contains("not found", cut.Find("h1").TextContent));
    }

    [Fact]
    public async Task No_marked_line_runs_through_another_label()
    {
        var content = Services.GetRequiredService<ContentService>();
        var charts = 0;
        foreach (var info in await content.GetScenarioListAsync())
        {
            foreach (var ev in (await content.GetScenarioAsync(info.Id))!.Stages.SelectMany(s => s.Evidence).Where(e => e.Marks.Count > 1))
            {
                foreach (var svg in Render<EvidenceView>(p => p.Add(x => x.Item, ev)).FindAll("svg.ev-chart"))
                {
                    charts++;
                    var marks = svg.QuerySelectorAll(".ev-mark").Zip(svg.QuerySelectorAll(".ev-mark-label"), (line, text) =>
                    {
                        var x = Number(text, "x");
                        var width = text.TextContent.Length * 6.3;
                        return (Line: Number(line, "x1"), Top: Number(line, "y1"), Y: Number(text, "y"), From: text.GetAttribute("text-anchor") == "end" ? x - width : x, Width: width, Text: text.TextContent);
                    }).ToList();
                    Assert.Equal(ev.Marks.Count, marks.Count);
                    foreach (var a in marks)
                    {
                        Assert.True(a.From >= 0 && a.Top >= 0, $"{info.Id}: '{a.Text}' leaves the chart");
                        foreach (var b in marks.Where(b => b != a))
                        {
                            Assert.False(b.Top < a.Y && b.Line > a.From && b.Line < a.From + a.Width, $"{info.Id}, {ev.Title}: the line of '{b.Text}' runs through '{a.Text}'");
                            Assert.False(a.Y == b.Y && a.From < b.From + b.Width && b.From < a.From + a.Width, $"{info.Id}, {ev.Title}: '{a.Text}' and '{b.Text}' overlap");
                        }
                    }
                }
            }
        }
        Assert.True(charts >= 4, $"only {charts} charts with several marks");

        static double Number(AngleSharp.Dom.IElement e, string name) => double.Parse(e.GetAttribute(name)!, System.Globalization.CultureInfo.InvariantCulture);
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
