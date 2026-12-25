using Bunit;
using UnderTheHood.Components.Scenes;
using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>Scenes must be readable at any size: code on lines that fit, labels at (nearly) their own size, and a picture that ends where the drawing ends.</summary>
public partial class SceneFitTests : BunitTestBase
{
    private static readonly ContentService Lessons = TestContent.CreateService();

    /// <summary>The lessons drawn as scenes instead of diagrams.</summary>
    public static TheoryData<string> SceneLessons() => LessonsWith(_ => true);

    public static TheoryData<string> MemoryLessons() => LessonsWith(s => s.Type == "memory");

    private static TheoryData<string> LessonsWith(Func<SceneSpec, bool> wanted)
    {
        var data = new TheoryData<string>();
        foreach (var info in Lessons.GetCourseAsync().GetAwaiter().GetResult().AllLessons.Where(l => l.Available))
        {
            if (Lessons.GetLessonAsync(info.Id).GetAwaiter().GetResult()?.Scene is { } scene && wanted(scene)) { data.Add(info.Id); }
        }
        return data;
    }

    private static string Dense(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static IEnumerable<(string Where, SceneFrame Frame)> Frames(Lesson lesson) =>
        lesson.Steps.Select((s, i) => (Where: $"{lesson.Id} step {i + 1}", s.Scene, s.Sim)).Where(x => x.Scene is not null && x.Sim is null).Select(x => (x.Where, x.Scene!));

    [Theory]
    [MemberData(nameof(SceneLessons))]
    public async Task Code_strips_break_into_lines_that_fit(string id)
    {
        var lesson = await Lessons.GetLessonAsync(id);
        foreach (var (where, f) in Frames(lesson!))
        {
            foreach (var tall in new[] { false, true })
            {
                var max = CodeStrip.MaxLetters(tall);
                var lines = CodeStrip.Lines(f.Code, max);
                Assert.True(lines.Count <= (tall ? 4 : 3), $"{where}: {lines.Count} lines");
                Assert.All(lines, l => Assert.True(l.Text.Length + l.Indent <= max, $"{where}: '{l.Text}'"));
                Assert.Equal(Dense(f.Code), Dense(string.Concat(lines.Select(l => l.Code + l.Note))));
            }
        }
    }

    [Theory]
    // a comment that doesn't fit beside its code gets a line of its own
    [InlineData("builder.Services.AddScoped<Cart>();   // how to create it, and when to make a new one",
        "builder.Services.AddScoped<Cart>();", "// how to create it, and when to make a new one")]
    // an option keeps its value, and a chain breaks before a dot
    [InlineData("dotnet restore && dotnet build --no-restore -c Release && dotnet test --no-build -c Release",
        "dotnet restore && dotnet build --no-restore", "-c Release && dotnet test --no-build -c Release")]
    [InlineData("var q = orders.Where(o => o.Total > 100).Select(o => o.Id);", "var q = orders.Where(o => o.Total > 100)", ".Select(o => o.Id);")]
    // clauses of a query start a line, and the head of a for loop stays whole
    [InlineData("SELECT CustomerId, COUNT(*), SUM(Total) FROM Orders GROUP BY CustomerId;", "SELECT CustomerId, COUNT(*), SUM(Total) FROM Orders", "GROUP BY CustomerId;")]
    [InlineData("for (var i = 0; i < 100; i++) await credential.GetTokenAsync(ctx);", "for (var i = 0; i < 100; i++)", "await credential.GetTokenAsync(ctx);")]
    public void Code_breaks_where_a_reader_would_break_it(string code, params string[] lines) =>
        Assert.Equal(lines, CodeStrip.Lines(code, 53).Select(l => l.Text));

    [Fact]
    public void Comments_are_told_from_code_on_every_line()
    {
        var one = Assert.Single(CodeStrip.Lines("""Get("http://a"); // done""", 53));
        Assert.Equal("""Get("http://a"); """, one.Code);
        Assert.Equal("// done", one.Note);

        var many = CodeStrip.Lines("await next(context);   // before it: on the way in · after it: on the way out", 53);
        Assert.Equal(2, many.Count);
        Assert.Equal("", many[1].Code); // the comment goes on over the line end
        Assert.Equal(2, many[1].Indent);

        Assert.Equal(["object o = n;", "// box: allocate, copy, store the reference"], // whole, though a part would fit above
            CodeStrip.Lines("object o = n;   // box: allocate, copy, store the reference", 53).Select(l => l.Text));

        var two = CodeStrip.Lines("var p2 = p1;   // struct: copies data      var c2 = c1;   // class: copies the reference", 53);
        Assert.Equal(["var p2 = p1;   ", "var c2 = c1;   "], two.Select(l => l.Code));
    }

    [Theory]
    [InlineData("GetOrAdd + 50 ms factory, 64 threads", "GetOrAdd + 50 ms", "factory, 64 threads")]
    [InlineData("Distinct().OrderByDescending().Skip(1) → 95", "Distinct().OrderByDescending()", ".Skip(1) → 95")]
    [InlineData("seen (2 → 3)", "seen", "(2 → 3)")]
    [InlineData("SQLAZURECONNSTR", "SQLAZURECONNSTR")]
    public void A_cell_breaks_near_its_middle_or_not_at_all(string text, params string[] lines) => Assert.Equal(lines, CodeStrip.Halves(text));

    [Fact]
    public void Texts_shrink_a_little_before_they_are_squeezed()
    {
        Assert.Equal(default, TextFit.In(100, 100, 15));
        Assert.Equal(new TextFit("90", "font-size: 13.5px"), TextFit.In(100, 90, 15));
        Assert.Equal(new TextFit("50", "font-size: 12.9px"), TextFit.In(100, 50, 15));

        Assert.Equal((80, 100), TextFit.Share(80, 100, 200));     // room for both: each keeps its size
        Assert.Equal((80, 120), TextFit.Share(160, 240, 200));    // too narrow: both give way alike
    }

    [Fact]
    public void Columns_follow_the_lesson_unless_a_text_would_not_fit()
    {
        Assert.Equal([100, 200], StructLayout.Columns([1, 2], [90, 190], 300));
        Assert.Equal([150, 150], StructLayout.Columns([1, 2], [140, 130], 300).Select(x => Math.Round(x)), (a, b) => Math.Abs(a - b) <= 7);
        Assert.Equal([200, 100], StructLayout.Columns([1, 1], [400, 200], 300));
    }

    [Theory]
    [MemberData(nameof(MemoryLessons))]
    public async Task Pointers_keep_to_the_gaps_between_boxes(string id)
    {
        var lesson = await Lessons.GetLessonAsync(id);
        var faults = new List<string>();
        foreach (var (where, f) in Frames(lesson!))
        {
            foreach (var tall in new[] { false, true })
            {
                var cut = Render<MemoryScene>(p => p.Add(c => c.Frame, f).Add(c => c.Tall, tall).Add(c => c.Bottom, MemoryLayout.Needed(f, tall)));
                var boxes = cut.FindAll(".sc-move").Select(g =>
                {
                    var at = Numbers(g.GetAttribute("style")!);
                    var size = g.QuerySelector(".sc-box")!;
                    return new SceneBox(at[0], at[1], Numbers(size.GetAttribute("width")!)[0], Numbers(size.GetAttribute("height")!)[0]);
                }).ToList();
                foreach (var path in cut.FindAll(".sc-ptr"))
                {
                    var hidden = Points(path.GetAttribute("d")!).Where(p => boxes.Any(b => p.X > b.X + 2 && p.X < b.Right - 2 && p.Y > b.Y + 2 && p.Y < b.Bottom - 2)).ToList();
                    if (hidden.Count > 0) { faults.Add($"{where} ({(tall ? "tall" : "wide")}): {path.GetAttribute("d")} runs through a box at {hidden[0]}"); }
                }
            }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    public static TheoryData<string> StructureLessons() => LessonsWith(s => s.Type == "structure");

    [Theory]
    [MemberData(nameof(StructureLessons))]
    public async Task Arrows_go_around_boxes_and_their_labels_cover_no_text(string id)
    {
        var faults = new List<string>();
        foreach (var (where, f) in Frames((await Lessons.GetLessonAsync(id))!))
        {
            foreach (var tall in new[] { false, true })
            {
                var boxes = f.Nodes.Select(n => (n.Id, Box: StructLayout.NodeBox(n, tall))).ToList();
                var texts = f.Nodes.SelectMany(n => EdgeRoutes.Texts(n, StructLayout.NodeBox(n, tall))).ToList();
                foreach (var e in EdgeRoutes.Draw(f, tall))
                {
                    var name = $"{where} ({(tall ? "tall" : "wide")}): {e.Key}";
                    var ends = new[] { StructLayout.Resolve(f, e.Edge.From, tall)!.Value, StructLayout.Resolve(f, e.Edge.To, tall)!.Value };
                    // A cell or chip is inside its box; a row starts at the box's edge.
                    var passed = boxes.Where(b => !ends.Any(x => x.Node.Id == b.Id && x.Item >= 0 && !StructLayout.RowLike(x.Node)));
                    foreach (var (box, b) in passed)
                    {
                        var edge = ends.Any(x => x.Node.Id == box) ? 9 : 3;
                        if (Points(e.Path).Any(p => p.X > b.X + edge && p.X < b.Right - edge && p.Y > b.Y + edge && p.Y < b.Bottom - edge)) { faults.Add($"{name} runs over '{box}'"); }
                    }
                    if (e.LabelW == 0) continue;
                    var label = new StructLayout.Box(e.LabelX - e.LabelW / 2, e.LabelY - EdgeRoutes.LabelH / 2, e.LabelW, EdgeRoutes.LabelH);
                    var covered = texts.Sum(t => EdgeRoutes.Shared(label, t));
                    if (covered > 40) { faults.Add($"{name}: the label '{e.Edge.Label}' covers {covered:0} of text"); }
                }
            }
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    private static double[] Numbers(string text) =>
        [.. System.Text.RegularExpressions.Regex.Matches(text, @"-?\d+(\.\d+)?").Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture))];

    /// <summary>Points along a path of curves (C, Q) and lines (L).</summary>
    private static IEnumerable<(double X, double Y)> Points(string path)
    {
        (double X, double Y) at = default;
        foreach (var part in System.Text.RegularExpressions.Regex.Matches(path, "[MCLQ][^MCLQ]*").Select(m => m.Value))
        {
            var n = Numbers(part);
            var to = (X: n[^2], Y: n[^1]);
            if (part[0] != 'M')
            {
                var (a, b) = part[0] switch { 'C' => ((X: n[0], Y: n[1]), (X: n[2], Y: n[3])), 'Q' => ((X: n[0], Y: n[1]), (X: n[0], Y: n[1])), _ => (at, to) };
                for (var i = 1; i < 60; i++)
                {
                    var (t, u) = (i / 60.0, 1 - i / 60.0);
                    double Mix(double p0, double p1, double p2, double p3) => u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
                    yield return (Mix(at.X, a.X, b.X, to.X), Mix(at.Y, a.Y, b.Y, to.Y));
                }
            }
            at = to;
        }
    }

    [Theory]
    [MemberData(nameof(SceneLessons))]
    public async Task Pictures_end_where_the_drawing_ends(string id)
    {
        var lesson = await Lessons.GetLessonAsync(id);
        var scene = lesson!.Scene!;
        var fit = new SceneFit(scene.Type, lesson.Steps.Where(s => s.Sim is null).Select(s => s.Scene!).ToList());
        var sizes = lesson.Steps.Where(s => s.Sim is null).Select(s => (Frame: s.Scene!, Size: fit.At(s.Scene!))).ToList();
        Assert.Single(sizes.Select(s => s.Size.Wide).Distinct()); // one height for the lesson: the page doesn't jump
        foreach (var (f, size) in sizes)
        {
            foreach (var (tall, height, full) in new[] { (false, size.Wide, StructLayout.WideH), (true, size.Tall, StructLayout.TallH) })
            {
                var extra = CodeStrip.Extra(f.Code, tall);
                Assert.InRange(height, tall ? SceneFit.MinTall : SceneFit.MinWide, full * 1.15);
                var bottom = scene.Type switch
                {
                    "structure" => StructLayout.Bottom(f, tall),
                    "memory" => MemoryLayout.Needed(f, tall),
                    "join" => JoinLayout.For(tall).Bottom(f),
                    _ => HashLayout.For(tall).Bottom(f),
                };
                Assert.True(height >= extra + bottom + 4, $"{id}: cut off at {height}");
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\*)\*\*(?!\*)|`")]
    private static partial System.Text.RegularExpressions.Regex Markup();

    /// <summary>The letters' advance in ems and the font size of every style whose texts may be made to fit.</summary>
    private static readonly Dictionary<string, double> MonoSizes = new()
    {
        ["st-title"] = 16, ["st-text"] = 15, ["st-val"] = 15, ["st-gridval"] = 14.5, ["sq-label"] = 13.5, ["sq-title"] = 15,
        ["sc-box-title"] = 15, ["sc-box-owner"] = 12, ["sc-slot-name"] = 15, ["sc-slot-value"] = 15,
    };

    [Theory]
    [MemberData(nameof(SceneLessons))]
    public async Task Texts_in_scenes_stay_readable(string id)
    {
        const double Most = 1.4; // at first only the letters get smaller (to 0.86), the rest is squeezing
        var tight = new List<string>();
        var lesson = await Lessons.GetLessonAsync(id);
        var scene = lesson!.Scene!;
        foreach (var (where, f) in Frames(lesson))
        {
            foreach (var tall in new[] { false, true })
            {
                var cut = Render<SceneCanvas>(p => p.Add(c => c.Type, scene.Type).Add(c => c.Frame, f).Add(c => c.Tall, tall));
                // boxes show plain text: ** and ` would be visible
                tight.AddRange(cut.FindAll("text[class^=st-], text[class^=sq-]").Where(t => Markup().IsMatch(t.TextContent)).Select(t => $"{where}: '{t.TextContent}' shows markup characters"));
                foreach (var t in cut.FindAll("text[textLength]"))
                {
                    var css = t.GetAttribute("class")!.Split(' ');
                    if (!MonoSizes.TryGetValue(css[0], out var size)) continue;
                    if (css.Contains("small")) size = 13;
                    if (css.Contains("ref")) size = 12;
                    var need = TextFit.Mono(t.TextContent, size);
                    var room = double.Parse(t.GetAttribute("textLength")!, System.Globalization.CultureInfo.InvariantCulture);
                    if (need / room > Most) { tight.Add($"{where} ({(tall ? "tall" : "wide")}): '{t.TextContent}' needs {need:0} but has {room:0}"); }
                }
            }
        }
        Assert.True(tight.Count == 0, string.Join("\n", tight));
    }
}
