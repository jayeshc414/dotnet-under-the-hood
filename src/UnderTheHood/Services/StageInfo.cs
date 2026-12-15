using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Works out what the diagram stage shows around the scene: metric cards and the legend.</summary>
public static class StageInfo
{
    /// <summary>The metrics in force at a 1-based step: the latest step at or before it that sets any.</summary>
    public static IReadOnlyList<StageMetric> MetricsAt(Lesson lesson, int step)
    {
        for (var i = Math.Min(step, lesson.Steps.Count) - 1; i >= 0; i--)
        {
            if (lesson.Steps[i].Metrics.Count > 0)
            {
                return lesson.Steps[i].Metrics;
            }
        }
        return [];
    }

    /// <summary>
    /// The lesson's own legend, followed by entries for the connector styles its diagram uses
    /// (solid, dashed, and the moving dot), so every diagram explains its lines.
    /// </summary>
    public static IReadOnlyList<LegendItem> Legend(Lesson lesson)
    {
        var items = new List<LegendItem>(lesson.Diagram.Legend);
        var arrows = lesson.Diagram.Elements.Where(e => e.Kind == "arrow").ToList();
        if (arrows.Any(a => !a.Dashed) && !items.Any(i => i.Kind == "arrow"))
        {
            items.Add(new LegendItem { Kind = "arrow", Label = "points to / calls" });
        }
        if (arrows.Any(a => a.Dashed) && !items.Any(i => i.Kind == "dashed"))
        {
            items.Add(new LegendItem { Kind = "dashed", Label = "weaker link" });
        }
        if (lesson.Steps.Any(s => s.Flow.Count > 0) && !items.Any(i => i.Kind == "packet"))
        {
            items.Add(new LegendItem { Kind = "packet", Label = "data moving" });
        }
        return items;
    }
}
