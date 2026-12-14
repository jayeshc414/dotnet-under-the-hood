using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>How one element looks at a given step.</summary>
public sealed record ElementState(
    DiagramElement Element,
    bool Visible,
    double X,
    double Y,
    string Label,
    string Sub,
    string Tone,
    bool Focused,
    bool Flowing);

/// <summary>SVG path data for an arrow and the point where its label sits.</summary>
public sealed record ArrowGeometry(string Path, double LabelX, double LabelY);

/// <summary>The whole diagram at one step.</summary>
public sealed record DiagramFrame(IReadOnlyList<ElementState> Elements)
{
    public ElementState? this[string id] => Elements.FirstOrDefault(e => e.Element.Id == id);
}

/// <summary>
/// Replays the steps of a lesson to work out what the diagram looks like at any step.
/// Show, hide and change are cumulative; focus and flow apply only to the step that names them.
/// </summary>
public static class DiagramEngine
{
    /// <param name="step">1-based step number; 0 means "before the first step".</param>
    public static DiagramFrame FrameAt(Lesson lesson, int step)
    {
        step = Math.Clamp(step, 0, lesson.Steps.Count);

        var state = lesson.Diagram.Elements.ToDictionary(
            e => e.Id,
            e => new ElementState(e, e.Visible, e.X, e.Y, e.Label, e.Sub, e.Tone, false, false));

        for (var i = 0; i < step; i++)
        {
            var s = lesson.Steps[i];
            foreach (var id in s.Show)
            {
                if (state.TryGetValue(id, out var el)) state[id] = el with { Visible = true };
            }
            foreach (var id in s.Hide)
            {
                if (state.TryGetValue(id, out var el)) state[id] = el with { Visible = false };
            }
            foreach (var change in s.Change)
            {
                if (!state.TryGetValue(change.Id, out var el)) continue;
                state[change.Id] = el with
                {
                    X = change.X ?? el.X,
                    Y = change.Y ?? el.Y,
                    Label = change.Label ?? el.Label,
                    Sub = change.Sub ?? el.Sub,
                    Tone = change.Tone ?? el.Tone,
                };
            }
        }

        if (step > 0)
        {
            var current = lesson.Steps[step - 1];
            foreach (var id in current.Focus)
            {
                if (state.TryGetValue(id, out var el)) state[id] = el with { Focused = true };
            }
            foreach (var id in current.Flow)
            {
                if (state.TryGetValue(id, out var el)) state[id] = el with { Flowing = true };
            }
        }

        // Keep the authored order so later elements paint on top.
        return new DiagramFrame(lesson.Diagram.Elements.Select(e => state[e.Id]).ToList());
    }

    /// <summary>Geometry for an arrow between two elements, clipped to their edges.</summary>
    public static ArrowGeometry? Arrow(DiagramFrame frame, ElementState arrow)
    {
        var from = frame[arrow.Element.From];
        var to = frame[arrow.Element.To];
        if (from is null || to is null)
        {
            return null;
        }

        var (fx, fy) = Center(from);
        var (tx, ty) = Center(to);
        var (sx, sy) = ClipToEdge(from, tx, ty);
        var (ex, ey) = ClipToEdge(to, fx, fy);

        if (Math.Abs(arrow.Element.Curve) < 0.001)
        {
            return new ArrowGeometry(
                $"M {F(sx)} {F(sy)} L {F(ex)} {F(ey)}",
                (sx + ex) / 2,
                (sy + ey) / 2);
        }

        // Quadratic curve: push the control point sideways from the midpoint.
        var mx = (sx + ex) / 2;
        var my = (sy + ey) / 2;
        var dx = ex - sx;
        var dy = ey - sy;
        var len = Math.Max(Math.Sqrt(dx * dx + dy * dy), 0.001);
        var cx = mx - dy / len * arrow.Element.Curve;
        var cy = my + dx / len * arrow.Element.Curve;

        // The point on the curve at t = 0.5.
        return new ArrowGeometry(
            $"M {F(sx)} {F(sy)} Q {F(cx)} {F(cy)} {F(ex)} {F(ey)}",
            0.25 * sx + 0.5 * cx + 0.25 * ex,
            0.25 * sy + 0.5 * cy + 0.25 * ey);
    }

    public static (double X, double Y) Center(ElementState e) =>
        e.Element.Kind == "text" ? (e.X, e.Y) : (e.X + e.Element.W / 2, e.Y + e.Element.H / 2);

    /// <summary>The point where the line from the element's centre towards (tx, ty) leaves its rectangle.</summary>
    public static (double X, double Y) ClipToEdge(ElementState e, double tx, double ty)
    {
        var (cx, cy) = Center(e);
        if (e.Element.Kind == "text")
        {
            return (cx, cy);
        }

        var dx = tx - cx;
        var dy = ty - cy;
        if (Math.Abs(dx) < 0.0001 && Math.Abs(dy) < 0.0001)
        {
            return (cx, cy);
        }

        // Small gap so the arrow head does not touch the border.
        var hw = e.Element.W / 2 + 4;
        var hh = e.Element.H / 2 + 4;
        var scale = 1 / Math.Max(Math.Abs(dx) / hw, Math.Abs(dy) / hh);
        return (cx + dx * scale, cy + dy * scale);
    }

    public static string F(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
}
