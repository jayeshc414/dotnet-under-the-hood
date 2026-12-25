using System.Text.RegularExpressions;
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

    /// <summary>How many modules the course has. Other tests use it too, so adding one changes a single number.</summary>
    internal const int Modules = 35;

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
    public async Task Course_has_its_modules_numbered_in_order()
    {
        var course = await Content.GetCourseAsync();
        Assert.Equal("Under the Hood .NET", course.Title);
        Assert.Equal(Modules, course.Modules.Count);
        Assert.Equal(Enumerable.Range(1, Modules), course.Modules.Select(m => m.Number));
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

    [Fact]
    public async Task Every_lesson_in_the_outline_is_written()
    {
        // A module that is being written may still have planned lessons; every other one is complete.
        string[] inProgress = [];
        var course = await Content.GetCourseAsync();
        Assert.Empty(course.Modules.Where(m => !inProgress.Contains(m.Id)).SelectMany(m => m.Lessons).Where(l => !l.Available).Select(l => l.Id));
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
    public async Task Interview_drills_II_lessons_each_carry_drills()
    {
        var course = await Content.GetCourseAsync();
        var module = course.FindModule("interview-drills-2")!;
        Assert.All(module.Lessons.Where(l => l.Available), l => Assert.InRange(l.Drills, 12, 18));
        Assert.All(course.Modules.Where(m => m.Id != module.Id).SelectMany(m => m.Lessons), l => Assert.Equal(0, l.Drills));
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Simulations_are_valid(string id)
    {
        var lesson = (await Content.GetLessonAsync(id))!;
        for (var i = 0; i < lesson.Steps.Count; i++)
        {
            if (lesson.Steps[i].Sim is not { } sim) { continue; }
            var errors = SimEngine.Validate(sim);
            Assert.True(errors.Count == 0, $"{id} step {i + 1}: {string.Join("; ", errors)}");
        }
    }

    /// <summary>Every simulation written so far, as "lesson step step", so a regenerated lesson can't silently lose one.</summary>
    private static readonly string[] Simulated =
    [
        "async-state-machine 3", "boxing 8", "cache-patterns 2 6", "caching 5", "change-tracking 3", "concurrent-collections 6",
        "deferred-execution 4", "di-lifetimes 5", "dictionary-internals 7", "finalizers 2", "gc-generations 1 3 5", "il-and-jit 6 7",
        "jwt-in-depth 6", "kafka-basics 3", "lambdas-closures 4", "large-object-heap 1 4", "locks-and-sync 2", "messaging 2 6",
        "microservices 3", "middleware-pipeline 3", "n-plus-one 2", "oauth-oidc 4", "rabbitmq-dotnet 5", "resilience-polly 2 4",
        "sagas-in-practice 3", "sql-execution-plans 5", "sql-indexes-in-depth 4", "sync-context-deadlocks 4 7", "task-vs-valuetask 2",
        "transactions-isolation 6", "web-security 3",
    ];

    [Fact]
    public async Task Lessons_keep_their_simulations()
    {
        foreach (var entry in Simulated)
        {
            var parts = entry.Split(' ');
            var lesson = (await Content.GetLessonAsync(parts[0]))!;
            foreach (var n in parts.Skip(1)) { Assert.True(lesson.Steps[int.Parse(n) - 1].Sim is not null, $"{parts[0]} step {n} has no simulation"); }
        }
    }

    [Theory]
    [MemberData(nameof(AvailableLessonIds))]
    public async Task Fitted_simulations_keep_actors_inside_their_zones(string id)
    {
        var lesson = (await Content.GetLessonAsync(id))!;
        foreach (var raw in lesson.Steps.Select(s => s.Sim).OfType<SimSpec>())
        {
            var spec = SimModels.Resolve(raw);
            foreach (var tall in new[] { false, true })
            {
                var fit = SimFit.For(spec, tall);
                Assert.InRange(fit.Height, tall ? SimFit.MinTall : SimFit.MinWide, tall ? SimEngine.TallH : SimEngine.WideH);
                for (var k = 0; k < spec.Keys.Count; k++)
                {
                    var before = SimEngine.At(spec, k, tall);
                    var after = fit.Map(before);
                    for (var i = 0; i < before.Actors.Count; i++)
                    {
                        if (!before.Actors[i].Visible) { continue; }
                        var (was, now) = (before.Actors[i].Box, after.Actors[i].Box);
                        Assert.Equal((was.W, was.H), (now.W, now.H));
                        Assert.InRange(now.Y + now.H, 0, fit.Height + 0.5);
                        foreach (var z in spec.Zones)
                        {
                            var r = SimEngine.ZoneRect(z, tall);
                            if (was.X < r.X || was.X + was.W > r.X + r.W || was.Y < r.Y || was.Y + was.H > r.Y + r.H) { continue; }
                            var m = fit.Map(r);
                            Assert.True(now.Y >= m.Y - 0.5 && now.Y + now.H <= m.Y + m.H + 0.5,
                                $"{id} \"{spec.Title}\" keyframe {k + 1}: '{before.Actors[i].Actor.Id}' left zone '{z.Id}' on the {(tall ? "tall" : "wide")} canvas");
                        }
                    }
                }
            }
        }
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

        Assert.Equal(info.Drills, lesson.Drills.Count);
        Assert.Equal(lesson.Drills.Count, lesson.Drills.Select(d => d.Id).Distinct().Count());
        Assert.All(lesson.Drills, d =>
        {
            Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", d.Id);
            Assert.False(string.IsNullOrWhiteSpace(d.Question), d.Id);
            Assert.False(string.IsNullOrWhiteSpace(d.Answer), d.Id);
            Assert.False(string.IsNullOrWhiteSpace(d.Trap), d.Id);
            Assert.InRange(d.FollowUps.Count, 2, 3);
            Assert.All(d.FollowUps, f => Assert.False(string.IsNullOrWhiteSpace(f.Question) || string.IsNullOrWhiteSpace(f.Answer), d.Id));
            // About 30 seconds spoken: roughly 50 to 110 words.
            var words = InlineText.Plain(d.Answer).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert.True(words is >= 35 and <= 130, $"{id}/{d.Id}: answer is {words} words");
        });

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

        if (lesson.Scene is null)
        {
            Assert.NotEmpty(elements);
        }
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
    public async Task Scenes_have_a_valid_state_for_every_step(string id)
    {
        var lesson = (await Content.GetLessonAsync(id))!;
        if (lesson.Scene is not { } scene)
        {
            Assert.All(lesson.Steps, s => Assert.Null(s.Scene));
            return;
        }

        Assert.Contains(scene.Type, SceneSpec.Types);
        Assert.Empty(lesson.Diagram.Elements);
        Assert.NotEmpty(lesson.Diagram.Legend);
        foreach (var l in lesson.Diagram.Legend)
        {
            Assert.True(DiagramElement.Tones.Contains(l.Tone), $"{id}: legend tone '{l.Tone}'");
            Assert.False(string.IsNullOrWhiteSpace(l.Label));
        }
        for (var i = 0; i < lesson.Steps.Count; i++)
        {
            var where = $"{id} step {i + 1}";
            var f = lesson.Steps[i].Scene;
            Assert.True(f is not null, $"{where}: missing scene state");
            Assert.True(lesson.Steps[i].Show.Count + lesson.Steps[i].Focus.Count == 0, $"{where}: diagram ids in a scene lesson");
            Assert.False(string.IsNullOrWhiteSpace(SceneEngine.Describe(scene.Type, f!)), $"{where}: no description");
            switch (scene.Type)
            {
                case "memory":
                    Assert.NotEmpty(f!.Stack);
                    var objects = f.Heap.Select(o => o.Id).ToHashSet();
                    Assert.Equal(f.Heap.Count, objects.Count);
                    Assert.Equal(f.Stack.Count, f.Stack.Select(s => s.Id).Distinct().Count());
                    foreach (var slot in f.Stack.SelectMany(s => s.Slots).Concat(f.Heap.SelectMany(o => o.Fields)).Where(s => s.Ref.Length > 0))
                    {
                        Assert.True(objects.Contains(slot.Ref), $"{where}: '{slot.Name}' points at missing object '{slot.Ref}'");
                    }
                    Assert.All(f.Stack, s => Assert.Contains(s.State, new[] { "", "new", "popped", "hot" }));
                    Assert.All(f.Heap, o => Assert.Contains(o.State, new[] { "", "new", "garbage", "hot" }));
                    // Banded heaps: every object sits in a declared band, and only banded heaps name bands.
                    Assert.All(f.Heap, o => Assert.True(f.Regions.Count == 0 ? o.Region.Length == 0 : f.Regions.Contains(o.Region), $"{where}: {o.Id} region '{o.Region}'"));
                    // A pointer into a field must land on a field the target has.
                    foreach (var slot in f.Stack.SelectMany(s => s.Slots).Concat(f.Heap.SelectMany(o => o.Fields)).Where(s => s.RefField.Length > 0))
                    {
                        Assert.Contains(f.Heap.Single(o => o.Id == slot.Ref).Fields, x => x.Name == slot.RefField);
                    }
                    break;
                case "structure":
                    Assert.True(f!.Nodes.Count > 0 || f.Seq is not null, $"{where}: empty structure frame");
                    if (f.Seq is { } seq)
                    {
                        // Messages run between actors the chart has, and the chart fits both canvases.
                        Assert.NotEmpty(seq.Actors);
                        Assert.Equal(seq.Actors.Count, seq.Actors.Select(a => a.Id).Distinct().Count());
                        Assert.Equal(seq.Messages.Count, seq.Messages.Select(m => m.Id).Distinct().Count());
                        Assert.All(seq.Messages, m => Assert.True(seq.Actors.Any(a => a.Id == m.From) && seq.Actors.Any(a => a.Id == m.To), $"{where}: message '{m.Id}' ends"));
                        Assert.All(seq.Messages, m => Assert.Contains(m.State, SeqMessage.States));
                        Assert.All(seq.Messages, m => Assert.True(m.Tone.Length == 0 || DiagramElement.Tones.Contains(m.Tone), $"{where}: tone {m.Tone}"));
                        Assert.All(seq.Actors, a => Assert.True(a.Tone.Length == 0 || DiagramElement.Tones.Contains(a.Tone), $"{where}: tone {a.Tone}"));
                        foreach (var tall in new[] { false, true })
                        {
                            var b = UnderTheHood.Services.StructLayout.SeqBox(seq, tall);
                            var (cw, ch) = tall ? (600.0, 820.0) : (1000.0, 620.0);
                            Assert.True(b.W > 100 && b.X >= 0 && b.Right <= cw && b.Y >= UnderTheHood.Services.StructLayout.Top && b.Bottom <= ch - 6,
                                $"{where}: sequence at {b} outside the {(tall ? "tall" : "wide")} canvas");
                        }
                    }
                    Assert.Equal(f.Nodes.Count, f.Nodes.Select(n => n.Id).Distinct().Count());
                    foreach (var n in f.Nodes)
                    {
                        Assert.Contains(n.Kind, StructNode.Kinds);
                        Assert.Contains(n.State, StructNode.States);
                        Assert.All(n.Items, it => Assert.Contains(it.State, StructItem.States));
                        Assert.Equal(n.Items.Count, n.Items.Select(it => it.Key).Distinct().Count());
                        Assert.True(n.Tone.Length == 0 || DiagramElement.Tones.Contains(n.Tone), $"{where}: tone {n.Tone}");
                        Assert.All(n.Items, it => Assert.True(it.Tone.Length == 0 || DiagramElement.Tones.Contains(it.Tone), $"{where}: item tone {it.Tone}"));
                        if (n.Kind == "grid")
                        {
                            // A grid row has one value per column, and highlights only columns it has.
                            Assert.NotEmpty(n.Columns);
                            Assert.True(n.Widths.Count == 0 || n.Widths.Count == n.Columns.Count, $"{where}: '{n.Id}' widths");
                            Assert.All(n.Items, it => Assert.True(it.Cells.Count == n.Columns.Count, $"{where}: '{n.Id}' row '{it.Key}' has {it.Cells.Count} cells for {n.Columns.Count} columns"));
                            Assert.All(n.Items, it => Assert.All(it.HotCells, c => Assert.InRange(c, 0, n.Columns.Count - 1)));
                        }
                        else
                        {
                            Assert.Empty(n.Columns);
                            Assert.All(n.Items, it => Assert.Empty(it.Cells));
                        }
                        // Both layouts place every box, and every box fits its canvas.
                        foreach (var tall in new[] { false, true })
                        {
                            var b = UnderTheHood.Services.StructLayout.NodeBox(n, tall);
                            var (cw, ch) = tall ? (600.0, 820.0) : (1000.0, 620.0);
                            Assert.True(b.W > 40 && b.X >= 0 && b.Right <= cw && b.Y >= UnderTheHood.Services.StructLayout.Top && b.Bottom <= ch - 6,
                                $"{where}: '{n.Id}' at {b} outside the {(tall ? "tall" : "wide")} canvas");
                        }
                    }
                    // No box covers another, and stacked boxes keep a little air between them.
                    foreach (var tall in new[] { false, true })
                    {
                        var boxes = f.Nodes.Select(n => (n.Id, Box: UnderTheHood.Services.StructLayout.NodeBox(n, tall))).ToList();
                        if (f.Seq is { } chart) { boxes.Add(("sequence", UnderTheHood.Services.StructLayout.SeqBox(chart, tall))); }
                        for (var a = 0; a < boxes.Count; a++)
                        {
                            for (var b = a + 1; b < boxes.Count; b++)
                            {
                                var (one, two) = (boxes[a].Box, boxes[b].Box);
                                Assert.True(one.Right <= two.X || two.Right <= one.X || one.Bottom + 6 <= two.Y || two.Bottom + 6 <= one.Y,
                                    $"{where}: '{boxes[a].Id}' and '{boxes[b].Id}' touch on the {(tall ? "tall" : "wide")} canvas");
                            }
                        }
                    }
                    foreach (var e in f.Edges)
                    {
                        Assert.True(UnderTheHood.Services.StructLayout.Resolve(f, e.From, false) is not null, $"{where}: edge from '{e.From}'");
                        Assert.True(UnderTheHood.Services.StructLayout.Resolve(f, e.To, false) is not null, $"{where}: edge to '{e.To}'");
                    }
                    break;
                case "hashtable":
                    Assert.NotEmpty(f!.Buckets);
                    Assert.All(f.Buckets, b => Assert.InRange(b, -1, f.Entries.Count - 1));
                    Assert.All(f.Entries, e => Assert.InRange(e.Next, -1, f.Entries.Count - 1));
                    Assert.All(f.Entries, e => Assert.Contains(e.State, new[] { "", "new", "hot", "free", "empty" }));
                    if (f.Probe is { } p)
                    {
                        Assert.InRange(p.Bucket, 0, p.Mod - 1);
                        if (int.TryParse(p.Hash, out var hash)) Assert.Equal(hash % p.Mod, p.Bucket);
                    }
                    // Every used entry is reachable from exactly the bucket its cached hash selects.
                    for (var b = 0; b < f.Buckets.Count; b++)
                    {
                        for (var e = f.Buckets[b]; e >= 0; e = f.Entries[e].Next)
                        {
                            Assert.Equal(b, int.Parse(f.Entries[e].Hash) % f.Buckets.Count);
                        }
                    }
                    break;
                case "join":
                    Assert.NotNull(f!.Left);
                    Assert.NotNull(f.Right);
                    foreach (var link in f.Links)
                    {
                        Assert.Equal(2, link.Count);
                        Assert.InRange(link[0], 0, f.Left!.Rows.Count - 1);
                        Assert.InRange(link[1], 0, f.Right!.Rows.Count - 1);
                    }
                    if (f.Result is { } r)
                    {
                        Assert.Equal(r.Rows.Count, r.Rows.Select(x => x.Id).Distinct().Count());
                        Assert.All(r.Rows, x => Assert.Equal(r.Columns.Count, x.Cells.Count));
                        Assert.All(r.Rows, x => Assert.Contains(x.State, new[] { "", "outer", "removed", "dup" }));
                    }
                    break;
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
        var lesson = (await Content.GetLessonAsync(id))!;
        foreach (var (code, lang) in lesson.Steps.Select(s => s.Sim).OfType<SimSpec>().Select(s => (s.Code, s.Lang)).Append((lesson.WrapUp.Code, lesson.WrapUp.CodeLang)))
        {
            Assert.Contains(lang, CodeHighlighter.Languages);
            Assert.Equal(code, string.Concat(CodeHighlighter.Tokenize(code, lang).Select(t => t.Text)));
            Assert.Equal(code, string.Join('\n', CodeHighlighter.TokenizeLines(code, lang).Select(l => string.Concat(l.Select(t => t.Text)))));
        }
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

    /// <summary>The share card said "14 modules, .NET 9" long after both had changed. Nobody looks at it while working on the site.</summary>
    [Fact]
    public async Task Texts_outside_the_app_name_the_current_version_and_the_right_numbers()
    {
        var modules = (await Content.GetCourseAsync()).Modules.Count;
        var scenarios = (await Content.GetScenarioListAsync()).Count;
        foreach (var file in (string[])["README.md", "src/UnderTheHood/wwwroot/index.html", "tools/visual/share-card.html"])
        {
            var text = await File.ReadAllTextAsync(Path.Combine(TestContent.RepoRoot, file));
            Assert.Contains($".NET {Environment.Version.Major}", text);
            Assert.All(Regex.Matches(text, @"(\d+) modules"), m => Assert.True(int.Parse(m.Groups[1].Value) == modules, $"{file} says \"{m.Value}\", the course has {modules}"));
            Assert.All(Regex.Matches(text, @"(\d+) scenarios"), m => Assert.True(int.Parse(m.Groups[1].Value) == scenarios, $"{file} says \"{m.Value}\", there are {scenarios}"));
        }
    }

    [Fact]
    public async Task Planned_lesson_is_not_loaded()
    {
        // Every lesson is written now; any lesson marked planned again must have no file, so nothing loads for it.
        var course = await Content.GetCourseAsync();
        foreach (var planned in course.AllLessons.Where(l => !l.Available))
        {
            Assert.Null(await Content.GetLessonAsync(planned.Id));
        }
        Assert.Null(await Content.GetLessonAsync("no-such-lesson"));
    }
}
