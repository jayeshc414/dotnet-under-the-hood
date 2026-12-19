using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class StageInfoTests
{
    private static Lesson Sample() => new()
    {
        Diagram = new Diagram
        {
            Legend = [new LegendItem { Tone = "blue", Label = "reference" }],
            Elements =
            [
                new DiagramElement { Id = "a" }, new DiagramElement { Id = "b" },
                new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b" },
                new DiagramElement { Id = "ba", Kind = "arrow", From = "b", To = "a", Dashed = true },
            ],
        },
        Steps =
        [
            new LessonStep { Metrics = [new StageMetric { Label = "Objects", Value = "0" }] },
            new LessonStep(),
            new LessonStep { Metrics = [new StageMetric { Label = "Objects", Value = "1", Tone = "warn" }], Flow = ["ab"] },
        ],
    };

    [Fact]
    public void Metrics_belong_to_their_own_step_and_do_not_carry_forward()
    {
        var lesson = Sample();
        Assert.Equal("0", StageInfo.MetricsAt(lesson, 1)[0].Value);
        Assert.Empty(StageInfo.MetricsAt(lesson, 2));
        Assert.Equal("1", StageInfo.MetricsAt(lesson, 3)[0].Value);
        Assert.Empty(StageInfo.MetricsAt(new Lesson { Steps = [new LessonStep()] }, 1));
        Assert.Empty(StageInfo.MetricsAt(lesson, 4));
    }

    [Fact]
    public void Legend_adds_the_connector_styles_the_diagram_uses()
    {
        var legend = StageInfo.Legend(Sample());
        Assert.Equal(["box", "arrow", "dashed", "packet"], legend.Select(l => l.Kind));
        Assert.Equal("reference", legend[0].Label);
    }

    [Fact]
    public void Zooming_scales_by_the_factor_and_keeps_the_focus_on_the_stage()
    {
        var cam = Camera.Fit(new Diagram { Width = 800, Height = 420 });
        var zoomed = cam.ZoomAround((700, 380), 1.6);
        Assert.Equal(cam.Scale * 1.6, zoomed.Scale, 6);
        var fx = zoomed.OffsetX + 700 * zoomed.Scale;
        var fy = zoomed.OffsetY + 380 * zoomed.Scale;
        Assert.InRange(fx, 0, Camera.StageWidth);
        Assert.InRange(fy, 0, Camera.StageHeight);
    }
}
