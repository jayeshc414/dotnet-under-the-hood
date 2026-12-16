using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>
/// Guards every lesson file. If you add or edit a lesson and break a reference, a bound or a quiz,
/// one of these tests names the lesson and the problem.
/// </summary>
public class ContentValidationTests
{
    private static readonly ContentService Content = TestContent.CreateService();

    public static TheoryData<string> AvailableLessonIds()
    {
        var data = new TheoryData<string>();
        foreach (var lesson in Content.GetCourseAsync().GetAwaiter().GetResult().AllLessons.Where(l => l.Available))
        {
            data.Add(lesson.Id);
        }
        return data;
    }

    [Fact]
    public async Task Every_planned_lesson_lists_its_key_topics()
    {
        var course = await Content.GetCourseAsync();
        Assert.All(course.AllLessons.Where(l => !l.Available), l =>
        {
            Assert.InRange(l.Topics.Count, 3, 7);
            Assert.All(l.Topics, t => Assert.False(string.IsNullOrWhiteSpace(t)));
            Assert.Equal(l.Topics.Count, l.Topics.Distinct().Count());
        });
    }

    [Fact]
    public async Task Course_has_twenty_seven_numbered_modules()
    {
        var course = await Content.GetCourseAsync();
        Assert.Equal("Under the Hood .NET", course.Title);
        Assert.Equal(27, course.Modules.Count);
        Assert.Equal(Enumerable.Range(1, 27), course.Modules.Select(m => m.Number));
        Assert.All(course.Modules, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Title));
            Assert.False(string.IsNullOrWhiteSpace(m.Summary));
            Assert.Contains(m.Level, new[] { "Beginner", "Intermediate", "Advanced", "Expert" });
            Assert.InRange(m.Lessons.Count, 4, 8);
        });
    }

    [Fact]
    public async Task Ids_are_unique_url_safe_and_not_reserved()
    {
        var course = await Content.GetCourseAsync();
        var moduleIds = course.Modules.Select(m => m.Id).ToList();
        var lessonIds = course.AllLessons.Select(l => l.Id).ToList();

        Assert.Equal(moduleIds.Count, moduleIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(lessonIds.Count, lessonIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(moduleIds.Concat(lessonIds), id =>
        {
            Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", id);
            Assert.False(HashRoute.IsReserved(id), $"'{id}' clashes with a page route");
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    public async Task Written_modules_are_complete(int number)
    {
        var course = await Content.GetCourseAsync();
        var module = course.Modules.Single(m => m.Number == number);
        Assert.All(module.Lessons, l => Assert.True(l.Available, $"{l.Id} should be available"));
    }

    [Fact]
    public async Task IQueryable_lesson_contrasts_sql_and_in_memory_filtering()
    {
        var lesson = await Content.GetLessonAsync("ienumerable-vs-iqueryable");
        Assert.NotNull(lesson);

        // The step that brings in the expression tree is the one that explains it.
        var tree = lesson.Steps.Single(s => s.Show.Contains("ex-gt"));
        Assert.Contains("Expression<Func", tree.Text);
        Assert.NotNull(tree.Question);

        // MetricsAt counts steps from 1. Rows sent to the app: 1,200 when SQL filters, the whole table when IEnumerable does.
        var sqlStep = lesson.Steps.FindIndex(s => s.Show.Contains("a-rows"));
        var memStep = lesson.Steps.FindIndex(s => s.Show.Contains("memfilter"));
        Assert.True(sqlStep >= 0 && memStep > sqlStep);
        Assert.Equal("1,200", StageInfo.MetricsAt(lesson, sqlStep + 1)[0].Value);
        Assert.Equal("1,000,000", StageInfo.MetricsAt(lesson, memStep + 1)[0].Value);
        Assert.Equal("risk", StageInfo.MetricsAt(lesson, memStep + 1)[0].Tone);

        Assert.NotNull(lesson.CaseStudy);
        Assert.Contains("ToQueryString", lesson.WrapUp.Code);
    }

    [Fact]
    public async Task Lesson_files_match_the_outline()
    {
        var course = await Content.GetCourseAsync();
        var available = course.AllLessons.Where(l => l.Available).Select(l => l.Id).ToHashSet();
        var files = Directory.GetFiles(TestContent.LessonsDir, "*.json").Select(Path.GetFileNameWithoutExtension).ToHashSet();

        Assert.Empty(available.Except(files!));   // marked available but no file
        Assert.Empty(files.Except(available)!);   // a file nobody links to
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Lesson_is_well_formed(string id)
    {
        var course = await Content.GetCourseAsync();
        var lesson = await Content.GetLessonAsync(id);
        Assert.NotNull(lesson);
        var info = course.FindLesson(id)!.Value.Lesson;

        Assert.Equal(id, lesson!.Id);
        Assert.Equal(info.Title, lesson.Title);
        Assert.False(string.IsNullOrWhiteSpace(lesson.Intro));
        Assert.InRange(lesson.Steps.Count, 4, 14);
        Assert.All(lesson.Steps, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Title));
            Assert.False(string.IsNullOrWhiteSpace(s.Text));
        });
        Assert.Contains(lesson.Steps, s => s.Question is not null);

        Assert.False(string.IsNullOrWhiteSpace(lesson.WrapUp.InterviewAnswer));
        Assert.False(string.IsNullOrWhiteSpace(lesson.WrapUp.Code));
        Assert.InRange(lesson.WrapUp.Traps.Count, 3, 8);
        Assert.InRange(lesson.Quiz.Count, 3, 5);

        foreach (var q in lesson.Steps.Select(s => s.Question).OfType<Question>().Concat(lesson.Quiz))
        {
            Assert.False(string.IsNullOrWhiteSpace(q.Prompt));
            Assert.InRange(q.Options.Count, 2, 6);
            Assert.InRange(q.Answer, 0, q.Options.Count - 1);
            Assert.Equal(q.Options.Count, q.Options.Distinct().Count());
            Assert.False(string.IsNullOrWhiteSpace(q.Explanation), $"'{q.Prompt}' needs an explanation");
        }
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Diagram_references_are_valid(string id)
    {
        var lesson = (await Content.GetLessonAsync(id))!;
        var elements = lesson.Diagram.Elements;
        var byId = elements.ToDictionary(e => e.Id);   // throws on duplicate ids

        Assert.NotEmpty(elements);
        foreach (var e in elements)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Id));
            Assert.Contains(e.Kind, DiagramElement.Kinds);
            Assert.True(e.Sprite.Length == 0 || Sprites.Names.Contains(e.Sprite), $"{id}/{e.Id}: unknown sprite '{e.Sprite}'");
            foreach (var l in lesson.Diagram.Legend)
            {
                Assert.True(DiagramElement.Tones.Contains(l.Tone), $"{id}: legend tone '{l.Tone}'");
                Assert.Contains(l.Kind, new[] { "box", "arrow", "dashed", "packet" });
                Assert.False(string.IsNullOrWhiteSpace(l.Label));
            }
            foreach (var m in lesson.Steps.SelectMany(st => st.Metrics))
            {
                Assert.True(StageMetric.Tones.Contains(m.Tone), $"{id}: metric tone '{m.Tone}'");
                Assert.False(string.IsNullOrWhiteSpace(m.Label));
            }
            Assert.All(lesson.Steps, st => Assert.True(st.Metrics.Count <= 3, $"{id}: at most 3 metrics per step"));
            Assert.All(lesson.Steps, st => Assert.True(StageMetric.StepKinds.Contains(st.Kind), $"{id}: step kind '{st.Kind}'"));
            if (lesson.CaseStudy is { } cs)
            {
                Assert.False(string.IsNullOrWhiteSpace(cs.Title) || string.IsNullOrWhiteSpace(cs.Question) || string.IsNullOrWhiteSpace(cs.Answer), $"{id}: incomplete case study");
            }
            Assert.True(DiagramElement.Tones.Contains(e.Tone), $"{id}/{e.Id}: unknown tone '{e.Tone}'");
            if (e.Kind == "arrow")
            {
                Assert.True(byId.TryGetValue(e.From, out var from) && from.Kind != "arrow", $"{id}/{e.Id}: bad 'from'");
                Assert.True(byId.TryGetValue(e.To, out var to) && to.Kind != "arrow", $"{id}/{e.Id}: bad 'to'");
                Assert.NotEqual(e.From, e.To);
            }
        }

        for (var i = 0; i < lesson.Steps.Count; i++)
        {
            var s = lesson.Steps[i];
            var where = $"{id} step {i + 1}";
            foreach (var r in s.Show.Concat(s.Hide).Concat(s.Focus).Concat(s.Change.Select(c => c.Id)))
            {
                Assert.True(byId.ContainsKey(r), $"{where}: unknown element '{r}'");
            }
            foreach (var r in s.Flow)
            {
                Assert.True(byId.TryGetValue(r, out var e) && e.Kind == "arrow", $"{where}: flow '{r}' is not an arrow");
            }
            foreach (var c in s.Change.Where(c => c.Tone is not null))
            {
                Assert.True(DiagramElement.Tones.Contains(c.Tone!), $"{where}: unknown tone '{c.Tone}'");
            }
        }
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Every_element_is_used_and_stays_inside_the_canvas(string id)
    {
        var lesson = (await Content.GetLessonAsync(id))!;
        var everShown = new HashSet<string>();

        for (var step = 0; step <= lesson.Steps.Count; step++)
        {
            var frame = DiagramEngine.FrameAt(lesson, step);
            foreach (var el in frame.Elements.Where(e => e.Visible))
            {
                everShown.Add(el.Element.Id);
                if (el.Element.Kind is "arrow" or "text")
                {
                    continue;
                }
                Assert.True(el.X >= 0 && el.Y >= 0 &&
                            el.X + el.Element.W <= lesson.Diagram.Width &&
                            el.Y + el.Element.H <= lesson.Diagram.Height,
                    $"{id}/{el.Element.Id} is outside the {lesson.Diagram.Width}x{lesson.Diagram.Height} canvas at step {step}");
            }
        }

        var neverShown = lesson.Diagram.Elements.Select(e => e.Id).Except(everShown).ToList();
        Assert.True(neverShown.Count == 0, $"{id}: never shown: {string.Join(", ", neverShown)}");
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Code_sample_highlights_losslessly(string id)
    {
        var code = (await Content.GetLessonAsync(id))!.WrapUp.Code;
        Assert.Equal(code, string.Concat(CSharpHighlighter.Tokenize(code).Select(t => t.Text)));
    }

    [Fact]
    public async Task Glossary_terms_are_unique_and_link_to_real_lessons()
    {
        var course = await Content.GetCourseAsync();
        var glossary = await Content.GetGlossaryAsync();
        Assert.NotEmpty(glossary);
        Assert.Equal(glossary.Count, glossary.Select(t => t.Term).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(glossary, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Definition));
            Assert.All(t.Lessons, l => Assert.True(course.FindLesson(l) is not null, $"{t.Term}: unknown lesson '{l}'"));
        });
    }

    [Fact]
    public async Task Planned_lesson_is_not_loaded()
    {
        var course = await Content.GetCourseAsync();
        var planned = course.AllLessons.First(l => !l.Available);
        Assert.Null(await Content.GetLessonAsync(planned.Id));
        Assert.Null(await Content.GetLessonAsync("no-such-lesson"));
    }
}
