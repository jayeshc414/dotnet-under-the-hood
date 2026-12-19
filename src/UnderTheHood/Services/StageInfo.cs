using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Works out what the diagram stage shows around the scene: metric cards and the legend.</summary>
public static class StageInfo
{
    /// <summary>
    /// The metrics a 1-based step sets itself. A step without metrics shows none, rather than
    /// repeating an earlier step's numbers as if they still described this one.
    /// </summary>
    public static IReadOnlyList<StageMetric> MetricsAt(Lesson lesson, int step) =>
        step >= 1 && step <= lesson.Steps.Count ? lesson.Steps[step - 1].Metrics : [];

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
