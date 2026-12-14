using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class DiagramEngineTests
{
    private static Lesson Sample() => new()
    {
        Id = "t",
        Diagram = new Diagram
        {
            Elements =
            [
                new DiagramElement { Id = "a", Kind = "box", X = 0, Y = 0, W = 100, H = 50, Visible = true },
                new DiagramElement { Id = "b", Kind = "box", X = 300, Y = 0, W = 100, H = 50 },
                new DiagramElement { Id = "obj", Kind = "chip", X = 10, Y = 100, W = 60, H = 20, Label = "obj" },
                new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b" },
            ],
        },
        Steps =
        [
            new LessonStep { Show = ["b", "ab"], Focus = ["b"], Flow = ["ab"] },
            new LessonStep { Show = ["obj"], Change = [new ElementChange { Id = "obj", X = 200, Label = "moved", Tone = "amber" }] },
            new LessonStep { Hide = ["a"] },
        ],
    };

    [Fact]
    public void Frame_zero_shows_only_initially_visible_elements()
    {
        var frame = DiagramEngine.FrameAt(Sample(), 0);
        Assert.True(frame["a"]!.Visible);
        Assert.False(frame["b"]!.Visible);
        Assert.False(frame["ab"]!.Visible);
    }

    [Fact]
    public void Show_and_hide_are_cumulative()
    {
        var lesson = Sample();
        Assert.True(DiagramEngine.FrameAt(lesson, 2)["b"]!.Visible);
        Assert.True(DiagramEngine.FrameAt(lesson, 2)["a"]!.Visible);
        Assert.False(DiagramEngine.FrameAt(lesson, 3)["a"]!.Visible);
    }

    [Fact]
    public void Focus_and_flow_apply_only_to_their_own_step()
    {
        var lesson = Sample();
        Assert.True(DiagramEngine.FrameAt(lesson, 1)["b"]!.Focused);
        Assert.True(DiagramEngine.FrameAt(lesson, 1)["ab"]!.Flowing);
        Assert.False(DiagramEngine.FrameAt(lesson, 2)["b"]!.Focused);
        Assert.False(DiagramEngine.FrameAt(lesson, 2)["ab"]!.Flowing);
    }

    [Fact]
    public void Changes_stick_and_keep_unchanged_values()
    {
        var lesson = Sample();
        var before = DiagramEngine.FrameAt(lesson, 1)["obj"]!;
        var after = DiagramEngine.FrameAt(lesson, 3)["obj"]!;
        Assert.Equal(10, before.X);
        Assert.Equal(200, after.X);
        Assert.Equal(100, after.Y);
        Assert.Equal("moved", after.Label);
        Assert.Equal("amber", after.Tone);
    }

    [Fact]
    public void Step_is_clamped()
    {
        var lesson = Sample();
        Assert.Equal(DiagramEngine.FrameAt(lesson, 3).Elements, DiagramEngine.FrameAt(lesson, 99).Elements);
        Assert.Equal(DiagramEngine.FrameAt(lesson, 0).Elements, DiagramEngine.FrameAt(lesson, -5).Elements);
    }

    [Fact]
    public void Elements_keep_authored_order() =>
        Assert.Equal(["a", "b", "obj", "ab"], DiagramEngine.FrameAt(Sample(), 2).Elements.Select(e => e.Element.Id));

    [Fact]
    public void Straight_arrow_is_clipped_to_box_edges()
    {
        var frame = DiagramEngine.FrameAt(Sample(), 1);
        var geo = DiagramEngine.Arrow(frame, frame["ab"]!);
        Assert.NotNull(geo);
        // a spans x 0..100, b spans x 300..400, both centred on y 25; 4 units of padding each side.
        Assert.Equal("M 104 25 L 296 25", geo!.Path);
        Assert.Equal(200, geo.LabelX);
        Assert.Equal(25, geo.LabelY);
    }

    [Fact]
    public void Curved_arrow_uses_a_quadratic_curve()
    {
        var lesson = Sample() with
        {
            Diagram = Sample().Diagram with
            {
                Elements = Sample().Diagram.Elements.Select(e => e.Id == "ab" ? e with { Curve = 40 } : e).ToList(),
            },
        };
        var frame = DiagramEngine.FrameAt(lesson, 1);
        var geo = DiagramEngine.Arrow(frame, frame["ab"]!)!;
        Assert.StartsWith("M 104 25 Q 200 65 296 25", geo.Path);
        Assert.Equal(45, geo.LabelY, 3);
    }

    [Fact]
    public void Arrow_to_missing_element_has_no_geometry()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram { Elements = [new DiagramElement { Id = "x", Kind = "arrow", From = "nope", To = "nada" }] },
        };
        var frame = DiagramEngine.FrameAt(lesson, 0);
        Assert.Null(DiagramEngine.Arrow(frame, frame["x"]!));
    }

    [Fact]
    public void Arrows_follow_moved_elements()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram
            {
                Elements =
                [
                    new DiagramElement { Id = "a", X = 0, Y = 0, W = 100, H = 50, Visible = true },
                    new DiagramElement { Id = "b", X = 300, Y = 0, W = 100, H = 50, Visible = true },
                    new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b", Visible = true },
                ],
            },
            Steps = [new LessonStep { Change = [new ElementChange { Id = "b", Y = 200 }] }],
        };
        var before = DiagramEngine.FrameAt(lesson, 0);
        var after = DiagramEngine.FrameAt(lesson, 1);
        Assert.NotEqual(DiagramEngine.Arrow(before, before["ab"]!)!.Path, DiagramEngine.Arrow(after, after["ab"]!)!.Path);
    }
}
