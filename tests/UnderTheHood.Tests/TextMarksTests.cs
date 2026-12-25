using System.Text.RegularExpressions;
using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>
/// What a reader would see of the texts: no `ticks`, no **stars** and no \n that were printed as they are.
/// Whatever stands in `code` may look like anything.
/// </summary>
public partial class TextMarksTests
{
    private static readonly ContentService Content = TestContent.CreateService();

    [GeneratedRegex(@"`|\*\*|\\n|\\u[0-9a-fA-F]{4}|(?<![\w*])\*(?=\w)")]
    private static partial Regex Leftover();

    private static IEnumerable<string> Leftovers(string text) =>
        InlineText.Parse(text).SelectMany(s =>
            s.Kind == SpanKind.Code ? []
            : s.HasMarks ? Leftovers(s.Text)
            : Leftover().IsMatch(s.Text) ? [s.Text]
            : (IEnumerable<string>)[]);

    private static void AssertClean(IEnumerable<(string Where, string Text)> texts) =>
        Assert.Empty(texts.SelectMany(t => Leftovers(t.Text).Select(l => $"{t.Where}: \"{l}\"")));

    private static IEnumerable<(string, string)> Of(string where, Question? q) => q is null ? [] :
        [(where, q.Prompt), .. q.Options.Select(o => (where, o)), (where, q.Explanation)];

    private static IEnumerable<(string, string)> Of(Lesson l)
    {
        yield return ("intro", l.Intro);
        if (l.CaseStudy is { } c)
        {
            foreach (var t in (string[])[c.Title, c.Question, c.Answer]) { yield return ("case study", t); }
        }

        foreach (var (i, s) in l.Steps.Index())
        {
            var where = $"step {i + 1}";
            foreach (var t in (string[])[s.Title, s.Text, s.KeyIdea]) { yield return (where, t); }
            foreach (var t in Of(where + " question", s.Question)) { yield return t; }
            if (s.Sim is not { } sim) { continue; }

            yield return (where + " note", sim.Note);
            foreach (var k in sim.Keys) { yield return (where + " caption", k.Caption); }
            if (sim.Predict is { } p)
            {
                foreach (var t in (string[])[p.Prompt, .. p.Options, p.Explanation]) { yield return (where + " guess", t); }
            }
        }

        yield return ("interview answer", l.WrapUp.InterviewAnswer);
        foreach (var t in l.WrapUp.Traps) { yield return ("trap", t); }
        foreach (var t in l.Quiz.SelectMany(q => Of("quiz", q))) { yield return t; }
        foreach (var d in l.Drills)
        {
            foreach (var t in (string[])[d.Question, d.Answer, d.Proof, d.Trap, .. d.FollowUps.SelectMany(f => (string[])[f.Question, f.Answer])]) { yield return ("drill " + d.Id, t); }
        }
    }

    private static IEnumerable<(string, string)> Of(Scenario s)
    {
        yield return ("setup", s.Setup);
        foreach (var (i, stage) in s.Stages.Index())
        {
            var where = $"stage {i + 1}";
            yield return (where, stage.Prompt);
            foreach (var c in stage.Choices) { yield return (where + " choice", c.Text); yield return (where + " consequence", c.Consequence); }
            foreach (var e in stage.Evidence)
            {
                foreach (var t in (string[])[e.Caption, e.Text, .. e.Rows.SelectMany(r => r)]) { yield return ($"{where}, {e.Title}", t); }
            }
        }

        yield return ("debrief", s.Debrief);
        yield return ("proof", s.Proof?.Note ?? "");
        foreach (var f in s.FollowUps) { yield return ("follow-up", f.Question); yield return ("follow-up", f.Answer); }
    }

    [Theory]
    [MemberData(nameof(ContentValidationTests.AvailableLessonIds), MemberType = typeof(ContentValidationTests))]
    public async Task Lesson_texts_show_no_marks(string id) => AssertClean(Of((await Content.GetLessonAsync(id))!));

    [Theory]
    [MemberData(nameof(ScenarioContentTests.ScenarioIds), MemberType = typeof(ScenarioContentTests))]
    public async Task Scenario_texts_show_no_marks(string id) => AssertClean(Of((await Content.GetScenarioAsync(id))!));

    [Fact]
    public async Task Glossary_shows_no_marks() => AssertClean((await Content.GetGlossaryAsync()).Select(g => (g.Term, g.Definition)));

    [Fact]
    public async Task Summaries_show_no_marks()
    {
        var course = await Content.GetCourseAsync();
        AssertClean([.. course.Modules.Select(m => (m.Id, m.Summary)), .. course.AllLessons.Select(l => (l.Id, l.Summary)), .. (await Content.GetScenarioListAsync()).Select(s => (s.Id, s.Summary))]);
    }

    /// <summary>Titles are printed as they are, so they can't carry any formatting at all.</summary>
    [Fact]
    public async Task Titles_are_plain_text()
    {
        var course = await Content.GetCourseAsync();
        IEnumerable<string> plain =
        [
            .. course.Modules.Select(m => m.Title),
            .. course.AllLessons.SelectMany(l => (string[])[l.Title, .. l.Topics]),
            .. (await Content.GetScenarioListAsync()).SelectMany(s => (string[])[s.Title, s.Area]),
            .. (await Content.GetGlossaryAsync()).Select(g => g.Term),
        ];
        Assert.DoesNotContain(plain, t => InlineText.Plain(t) != t || Leftover().IsMatch(t));
    }

    [Theory]
    [InlineData("a ` tick", 1)]
    [InlineData("an **open mark", 1)]
    [InlineData("one.\\n\\nTwo", 1)]
    [InlineData("an *open mark", 1)]
    [InlineData("**bold with `code` and a ` tick**", 1)]
    [InlineData("`{**path}` and **`a ** b`**, `\\n`, 2 * 3 and COUNT(*)", 0)]
    public void Leftover_marks_are_found(string text, int count) => Assert.Equal(count, Leftovers(text).Count());
}
