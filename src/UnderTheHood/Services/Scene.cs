using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Maps a lesson's own diagram coordinates into the fixed 1000×620 stage, centred.</summary>
public sealed record Camera(double Scale, double OffsetX, double OffsetY)
{
    public const double StageWidth = 1000;
    public const double StageHeight = 620;

    /// <summary>The largest uniform scale that fits the diagram inside the stage with a small margin.</summary>
    public static Camera Fit(Diagram diagram, double margin = 20)
    {
        var w = Math.Max(diagram.Width, 1);
        var h = Math.Max(diagram.Height, 1);
        var scale = Math.Min((StageWidth - 2 * margin) / w, (StageHeight - 2 * margin) / h);
        return new Camera(scale, (StageWidth - w * scale) / 2, (StageHeight - h * scale) / 2);
    }

    /// <summary>
    /// Scales the view by <paramref name="factor"/> around a point in diagram coordinates. The point ends up
    /// halfway between where it was on the stage and the stage centre, so an off-centre focus stays in view.
    /// </summary>
    public Camera ZoomAround((double X, double Y) focus, double factor)
    {
        var scale = Scale * factor;
        var sx = OffsetX + focus.X * Scale;
        var sy = OffsetY + focus.Y * Scale;
        // Pull the focus towards the stage centre so it stays in view after zooming.
        sx = (sx + StageWidth / 2) / 2;
        sy = (sy + StageHeight / 2) / 2;
        return new Camera(scale, sx - focus.X * scale, sy - focus.Y * scale);
    }

    /// <summary>The same transform as CSS, which can transition (user units equal CSS px inside the SVG).</summary>
    public string Style =>
        $"transform: translate({DiagramEngine.F(OffsetX)}px, {DiagramEngine.F(OffsetY)}px) scale({Scale.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)});";

    public string Transform =>
        $"translate({DiagramEngine.F(OffsetX)} {DiagramEngine.F(OffsetY)}) scale({Scale.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)})";
}

/// <summary>
/// Everything the stage draws for one step, split into the layers it is drawn in:
/// areas (zones) under links, links under nodes, tags on top, then an optional callout.
/// Built from the lesson data; no step has hand-written markup.
/// </summary>
public sealed record SceneState(
    IReadOnlyList<ElementState> Areas,
    IReadOnlyList<ElementState> Links,
    IReadOnlyList<ElementState> Nodes,
    IReadOnlyList<ElementState> Tags,
    IReadOnlyList<StageMetric> Metrics,
    string? Callout,
    Camera Camera)
{
    public static SceneState Build(Lesson lesson, DiagramFrame frame, int step)
    {
        var all = frame.Elements;
        return new SceneState(
            Areas: all.Where(e => e.Element.Kind == "zone").ToList(),
            Links: all.Where(e => e.Element.Kind == "arrow").ToList(),
            Nodes: all.Where(e => e.Element.Kind is "box" or "text").ToList(),
            Tags: all.Where(e => e.Element.Kind == "chip").ToList(),
            Metrics: StageInfo.MetricsAt(lesson, step),
            Callout: null,
            Camera: Camera.Fit(lesson.Diagram));
    }

    /// <summary>The same layers for a bare diagram (used when there is no lesson, e.g. in tests).</summary>
    public static SceneState Build(Diagram diagram, DiagramFrame frame) =>
        Build(new Lesson { Diagram = diagram }, frame, 0);
}
