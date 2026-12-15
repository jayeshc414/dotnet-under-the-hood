using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class StagePlayerTests
{
    [Fact]
    public void Diff_lists_exits_moves_enters_in_z_order_and_changed_metrics()
    {
        var lesson = new Lesson
        {
            Diagram = new Diagram
            {
                Elements =
                [
                    new DiagramElement { Id = "a", Visible = true },
                    new DiagramElement { Id = "b" },
                    new DiagramElement { Id = "t", Kind = "chip" },
                    new DiagramElement { Id = "ab", Kind = "arrow", From = "a", To = "b" },
                    new DiagramElement { Id = "old", Visible = true },
                ],
            },
            Steps =
            [
                new LessonStep { Metrics = [new StageMetric { Label = "N", Value = "0" }] },
                new LessonStep
                {
                    Show = ["ab", "t", "b"], Hide = ["old"],
                    Change = [new ElementChange { Id = "a", X = 50 }],
                    Metrics = [new StageMetric { Label = "N", Value = "1" }],
                },
            ],
        };
        var s1 = SceneState.Build(lesson, DiagramEngine.FrameAt(lesson, 1), 1);
        var s2 = SceneState.Build(lesson, DiagramEngine.FrameAt(lesson, 2), 2);

        var diff = StagePlayer.Diff(s1, s2);
        Assert.Equal(["old"], diff.Exits);
        Assert.Equal(["a"], diff.Moves);
        Assert.Equal(["b", "t", "ab"], diff.Enters); // nodes, then tags, then links
        Assert.Equal([0], diff.ChangedMetrics);

        Assert.True(StagePlayer.Diff(s2, s2).IsEmpty);
        Assert.Empty(StagePlayer.Diff(null, s1).ChangedMetrics);
    }
}
