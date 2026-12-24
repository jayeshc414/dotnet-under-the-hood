using UnderTheHood.Models;
using Box = UnderTheHood.Services.StructLayout.Box;

namespace UnderTheHood.Services;

/// <summary>An arrow of a structure scene as it is drawn: its line, the dot at its end, and the middle and width of its label.</summary>
public sealed record DrawnEdge(string Key, StructEdge Edge, string Path, double TipX, double TipY, double LabelX, double LabelY, double LabelW);

/// <summary>
/// Finds a way for every arrow of a structure scene: a curve where nothing is in between, else a line with rounded
/// corners that keeps to the gaps between the boxes. Labels go where they cover no text.
/// </summary>
public static class EdgeRoutes
{
    public const double LabelH = 24;

    private const double Lane = 6;   // how far off a box a line with corners runs
    private const double Bend = 30;  // what a corner costs, in units of length

    private readonly record struct Point(double X, double Y);
    private sealed record Line(string Path, List<Point> Points, Point Tip);

    /// <summary>One end of an arrow: the box or item it is at, and the box that item is in.</summary>
    private sealed record End(string Name, Box At, Box Host, StructNode Node, int Item)
    {
        public bool IsRow => Item >= 0 && StructLayout.RowLike(Node);
    }

    /// <summary>A place on an edge of a box where a line can start or end, and the first place outside the box from there.</summary>
    private readonly record struct Port(Point At, Point Out)
    {
        public bool Across => At.Y == Out.Y;
    }

    private readonly record struct Taken(Point A, Point B, string From, string To);

    public static IReadOnlyList<DrawnEdge> Draw(SceneFrame frame, bool tall)
    {
        var width = tall ? StructLayout.TallW : StructLayout.WideW;
        var boxes = frame.Nodes.Select(n => StructLayout.NodeBox(n, tall)).ToList();
        var texts = frame.Nodes.SelectMany(n => Texts(n, StructLayout.NodeBox(n, tall))).ToList();
        var taken = new List<Taken>();
        var labels = new List<Box>();
        var drawn = new List<DrawnEdge>();
        foreach (var e in frame.Edges)
        {
            if (Find(frame, e.From, tall) is not { } from || Find(frame, e.To, tall) is not { } to) continue;
            var line = Direct(from, to, width);
            if (Crosses(line.Points, from, to, boxes) && Around(from, to, boxes, width, taken) is { } corners)
            {
                line = Rounded(corners);
                for (var i = 1; i < corners.Count; i++) { taken.Add(new Taken(corners[i - 1], corners[i], e.From, e.To)); }
            }

            var label = new Box(0, 0, 0, 0);
            if (e.Label.Length > 0)
            {
                label = PlaceLabel(line.Points, e.Label.Length * 7.6 + 16, width, texts, labels);
                labels.Add(label);
            }
            drawn.Add(new DrawnEdge($"{e.From}->{e.To}", e, line.Path, line.Tip.X, line.Tip.Y, label.Cx, label.Cy, label.W));
        }
        return drawn;
    }

    private static End? Find(SceneFrame frame, string name, bool tall) =>
        StructLayout.Resolve(frame, name, tall) is { } r ? new End(name, r.Box, StructLayout.NodeBox(r.Node, tall), r.Node, r.Item) : null;

    // The plain way: a curve, or a line down and along the side of a box to one of its rows.
    private static Line Direct(End from, End to, double width)
    {
        var sideways = to.At.X > from.At.Right + 6 || to.At.Right < from.At.X - 6;
        return to.IsRow && !sideways && from.At.Bottom <= to.Host.Y && from.Node != to.Node
            ? Gutter(from.IsRow ? from.At with { Y = from.Host.Bottom - from.At.H } : from.At, to.At, to.Host)
            : Curve(from.At, from.IsRow, to.At, to.IsRow, width);
    }

    // Picks a side of each end by where the other end is, then draws a curve leaving and entering along those sides.
    // Rows are left and right only (their tops and bottoms touch other rows); control points stay on the canvas.
    private static Line Curve(Box s, bool sRow, Box t, bool tRow, double width)
    {
        (double X, double Y, double Dx, double Dy) a, z;
        if (t.X > s.Right + 6) { a = (s.Right, s.Cy, 1, 0); z = (t.X, t.Cy, -1, 0); }
        else if (t.Right < s.X - 6) { a = (s.X, s.Cy, -1, 0); z = (t.Right, t.Cy, 1, 0); }
        else
        {
            var down = t.Y >= s.Cy;
            var sideS = t.Cx >= s.Cx ? (s.Right, s.Cy, 1.0, 0.0) : (s.X, s.Cy, -1.0, 0.0);
            var sideT = s.Cx <= t.Cx ? (t.X, t.Cy, -1.0, 0.0) : (t.Right, t.Cy, 1.0, 0.0);
            a = sRow ? sideS : down ? (s.Cx, s.Bottom, 0, 1) : (s.Cx, s.Y, 0, -1);
            z = tRow ? sideT : down ? (t.Cx, t.Y, 0, -1) : (t.Cx, t.Bottom, 0, 1);
            // From the side of a row to a box above or below: land near that side's corner, not the middle,
            // so the curve doesn't sweep back across the rows it left.
            if (sRow && !tRow) z = (a.Dx > 0 ? Math.Max(t.X + 24, t.Right - 28) : Math.Min(t.Right - 24, t.X + 28), z.Y, z.Dx, z.Dy);
        }

        var tip = new Point(z.X + z.Dx * 7, z.Y + z.Dy * 7);
        var dist = Math.Sqrt((tip.X - a.X) * (tip.X - a.X) + (tip.Y - a.Y) * (tip.Y - a.Y));
        // Two boxes close above each other: no further out than half the gap, or the curve would run into the box and back.
        double Reach(double dx) => dx != 0 ? Math.Clamp(dist * 0.35, 24, 60) : Math.Min(Math.Max(32, dist * 0.42), Math.Max(2, Math.Abs(tip.Y - a.Y) * 0.6));
        var c1 = new Point(Math.Clamp(a.X + a.Dx * Reach(a.Dx), 4, width - 4), a.Y + a.Dy * Reach(a.Dx));
        var c2 = new Point(Math.Clamp(tip.X + z.Dx * Reach(z.Dx), 4, width - 4), tip.Y + z.Dy * Reach(z.Dx));
        var points = new List<Point>();
        for (var i = 0; i <= 48; i++)
        {
            var (t1, u) = (i / 48.0, 1 - i / 48.0);
            double Mix(double p0, double p1, double p2, double p3) => u * u * u * p0 + 3 * u * u * t1 * p1 + 3 * u * t1 * t1 * p2 + t1 * t1 * t1 * p3;
            points.Add(new Point(Mix(a.X, c1.X, c2.X, tip.X), Mix(a.Y, c1.Y, c2.Y, tip.Y)));
        }
        return new Line($"M{N(a.X)} {N(a.Y)} C{N(c1.X)} {N(c1.Y)} {N(c2.X)} {N(c2.Y)} {N(tip.X)} {N(tip.Y)}", points, tip);
    }

    // From above into a row of a box: down to just above the box, along its side gutter, then into the row,
    // so the arrow doesn't cut across the rows on the way.
    private static Line Gutter(Box s, Box t, Box host)
    {
        var left = s.Cx <= host.Cx;
        var gx = left ? host.X - Lane : host.Right + Lane;
        var above = Math.Max(s.Bottom + 10, host.Y - 10);
        return Rounded([new(s.Cx, s.Bottom), new(s.Cx, above), new(gx, above), new(gx, t.Cy), new(left ? t.X - 1 : t.Right + 1, t.Cy)]);
    }

    private static Line Rounded(IReadOnlyList<Point> corners)
    {
        var path = new System.Text.StringBuilder($"M{N(corners[0].X)} {N(corners[0].Y)}");
        var points = new List<Point>();
        for (var i = 1; i < corners.Count; i++)
        {
            var (a, b) = (corners[i - 1], corners[i]);
            var length = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
            for (var d = 0.0; d < length; d += 4) { points.Add(new Point(a.X + (b.X - a.X) * d / length, a.Y + (b.Y - a.Y) * d / length)); }
            if (i == corners.Count - 1) { path.Append($" L{N(b.X)} {N(b.Y)}"); break; }
            var c = corners[i + 1];
            var next = Math.Abs(c.X - b.X) + Math.Abs(c.Y - b.Y);
            var r = Math.Min(8, Math.Min(length, next) / 2);
            path.Append($" L{N(b.X - Math.Sign(b.X - a.X) * r)} {N(b.Y - Math.Sign(b.Y - a.Y) * r)} Q{N(b.X)} {N(b.Y)} {N(b.X + Math.Sign(c.X - b.X) * r)} {N(b.Y + Math.Sign(c.Y - b.Y) * r)}");
        }
        points.Add(corners[^1]);
        return new Line(path.ToString(), points, corners[^1]);
    }

    /// <summary>Whether a line runs over a box. In the boxes it connects only the strip along the edge is its own.</summary>
    private static bool Crosses(List<Point> line, End from, End to, List<Box> boxes) => boxes.Any(b =>
    {
        var own = b == from.Host || b == to.Host;
        // Cells and chips are inside their box: getting out of it is part of the way.
        if (b == from.Host && from.Item >= 0 && !from.IsRow || b == to.Host && to.Item >= 0 && !to.IsRow) return false;
        var edge = own ? 8 : 2;
        return line.Any(p => p.X > b.X + edge && p.X < b.Right - edge && p.Y > b.Y + edge && p.Y < b.Bottom - edge);
    });

    private static List<Port> Ports(End e)
    {
        var (b, h) = (e.At, e.Host);
        var y = e.Item >= 0 ? b.Cy : b.H <= 80 ? b.Cy : b.Y + StructLayout.HeadH / 2;
        List<Port> sides = [new(new(b.X, y), new(h.X - Lane, y)), new(new(b.Right, y), new(h.Right + Lane, y))];
        List<Port> ends = [new(new(b.Cx, b.Y), new(b.Cx, h.Y - Lane)), new(new(b.Cx, b.Bottom), new(b.Cx, h.Bottom + Lane))];
        return e.IsRow ? sides : e.Item >= 0 ? ends : [.. ends, .. sides];
    }

    /// <summary>
    /// The shortest way around the boxes with few corners. Lines may run just off every box and midway between two; one
    /// that is already taken by another arrow is a detour worth avoiding, unless both start or end at the same place.
    /// </summary>
    private static List<Point>? Around(End from, End to, List<Box> boxes, double width, List<Taken> taken)
    {
        bool Free(Point a, Point b) => boxes.TrueForAll(x =>
            Math.Max(a.X, b.X) <= x.X - 2.5 || Math.Min(a.X, b.X) >= x.Right + 2.5 || Math.Max(a.Y, b.Y) <= x.Y - 2.5 || Math.Min(a.Y, b.Y) >= x.Bottom + 2.5);

        var starts = Ports(from).FindAll(p => Free(p.Out, p.Out));
        var ends = Ports(to).FindAll(p => Free(p.Out, p.Out));
        var xs = Lanes(boxes.SelectMany(b => new[] { b.X, b.Right }), starts.Concat(ends).Select(p => p.Out.X), 3, width - 3);
        var ys = Lanes(boxes.SelectMany(b => new[] { b.Y, b.Bottom }), starts.Concat(ends).Select(p => p.Out.Y), StructLayout.Top - 6, double.MaxValue);
        Point At(int node) => new(xs[node / 2 % xs.Count], ys[node / 2 / xs.Count]);
        int Node(Point p, bool across) => (ys.FindIndex(y => Math.Abs(y - p.Y) < 0.5) * xs.Count + xs.FindIndex(x => Math.Abs(x - p.X) < 0.5)) * 2 + (across ? 0 : 1);

        double Cost(Point a, Point b)
        {
            var length = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
            var tight = boxes.Exists(x => Math.Max(a.X, b.X) > x.X - 8 && Math.Min(a.X, b.X) < x.Right + 8 && Math.Max(a.Y, b.Y) > x.Y - 8 && Math.Min(a.Y, b.Y) < x.Bottom + 8);
            var busy = taken.Exists(t => t.From != from.Name && t.To != to.Name && (t.A.X == t.B.X) == (a.X == b.X) &&
                Math.Max(a.X, b.X) > Math.Min(t.A.X, t.B.X) - 4 && Math.Min(a.X, b.X) < Math.Max(t.A.X, t.B.X) + 4 &&
                Math.Max(a.Y, b.Y) > Math.Min(t.A.Y, t.B.Y) - 4 && Math.Min(a.Y, b.Y) < Math.Max(t.A.Y, t.B.Y) + 4);
            return length * (tight ? 1.1 : 1) * (busy ? 4 : 1);
        }

        var cost = new Dictionary<int, double>();
        var back = new Dictionary<int, int>();
        var queue = new PriorityQueue<int, double>();
        foreach (var p in starts) { var n = Node(p.Out, p.Across); cost[n] = 0; queue.Enqueue(n, 0); }
        var goals = ends.ToDictionary(p => Node(p.Out, p.Across));
        while (queue.TryDequeue(out var node, out var spent))
        {
            if (spent > cost[node]) continue;
            if (goals.TryGetValue(node, out var goal))
            {
                var way = new List<Point> { goal.At, goal.Out };
                for (var n = node; ; n = back[n]) { way.Add(At(n)); if (!back.ContainsKey(n)) { way.Add(starts.Find(p => Node(p.Out, p.Across) == n).At); break; } }
                way.Reverse();
                return Corners(way);
            }
            void Go(int next, double more)
            {
                if (cost.TryGetValue(next, out var known) && known <= spent + more) return;
                (cost[next], back[next]) = (spent + more, node);
                queue.Enqueue(next, spent + more);
            }
            Go(node ^ 1, Bend); // turn
            var (ix, iy) = (node / 2 % xs.Count, node / 2 / xs.Count);
            foreach (var step in new[] { -1, 1 })
            {
                var (nx, ny) = node % 2 == 0 ? (ix + step, iy) : (ix, iy + step);
                if (nx < 0 || ny < 0 || nx >= xs.Count || ny >= ys.Count) continue;
                var next = (ny * xs.Count + nx) * 2 + node % 2;
                var (a, b) = (At(node), At(next));
                if (Free(a, b)) { Go(next, Cost(a, b)); }
            }
        }
        return null;
    }

    // Just before and after every box edge, and midway between two that are close.
    private static List<double> Lanes(IEnumerable<double> edges, IEnumerable<double> ports, double least, double most)
    {
        var sorted = edges.Distinct().Order().ToList();
        var middles = sorted.Zip(sorted.Skip(1)).Where(p => p.Second - p.First < 60).Select(p => (p.First + p.Second) / 2);
        var lanes = new List<double>();
        foreach (var v in ports.Concat(middles).Concat(sorted.SelectMany(v => new[] { v - Lane, v + Lane })))
        {
            if (v >= least && v <= most && !lanes.Exists(l => Math.Abs(l - v) < 0.5)) { lanes.Add(v); }
        }
        lanes.Sort();
        return lanes;
    }

    private static List<Point> Corners(List<Point> way)
    {
        var corners = new List<Point> { way[0] };
        for (var i = 1; i < way.Count - 1; i++)
        {
            var (a, b, c) = (corners[^1], way[i], way[i + 1]);
            var straight = Math.Abs(a.X - b.X) < 0.6 && Math.Abs(b.X - c.X) < 0.6 || Math.Abs(a.Y - b.Y) < 0.6 && Math.Abs(b.Y - c.Y) < 0.6;
            if (!straight) { corners.Add(b); }
        }
        corners.Add(way[^1]);
        return corners;
    }

    /// <summary>The place along a line where its label covers the least text, as near its middle as that allows.</summary>
    private static Box PlaceLabel(List<Point> line, double w, double width, List<Box> texts, List<Box> labels)
    {
        var ends = new[] { line[0], line[^1] };
        var middle = line.Count / 2;
        return line.Select((p, i) =>
        {
            var box = new Box(Math.Clamp(p.X - w / 2, 4, width - w - 4), p.Y - LabelH / 2, w, LabelH);
            var covered = texts.Sum(t => Shared(box, t)) + 3 * labels.Sum(l => Shared(box, l));
            var hidden = ends.Count(e => e.X > box.X - 2 && e.X < box.Right + 2 && e.Y > box.Y - 2 && e.Y < box.Bottom + 2) * 20; // the arrow's own ends
            return (Box: box, Cost: covered + hidden + 60.0 * Math.Abs(i - middle) / line.Count);
        }).MinBy(x => x.Cost).Box;
    }

    /// <summary>How much of two boxes is the same area.</summary>
    public static double Shared(Box a, Box b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    /// <summary>The places in a box where there is text.</summary>
    public static IEnumerable<Box> Texts(StructNode n, Box b)
    {
        yield return new Box(b.X + 12, b.Y + 12, Math.Min(b.W - 24, TextFit.Mono(n.Title, 16)), 18);
        if (n.Sub.Length > 0)
        {
            var w = Math.Min(b.W - 24, TextFit.Sans(n.Sub, 14));
            yield return n.Kind == "box" ? new Box(b.X + 12, b.Y + StructLayout.HeadH + 11, w, 16) : new Box(b.Right - 12 - w, b.Y + 12, w, 18);
        }
        if (n.Kind == "grid") { yield return new Box(b.X + 8, b.Y + StructLayout.HeadH + 9, b.W - 16, 14); }
        var items = StructLayout.Items(n, b.W);
        for (var i = 0; i < items.Count; i++)
        {
            var (it, ib) = (n.Items[i], new Box(b.X + items[i].X, b.Y + items[i].Y, items[i].W, items[i].H));
            var (y, h) = (ib.Y + 7, ib.H - 14);
            if (n.Kind != "rows") { yield return new Box(ib.X + 6, y, ib.W - 12, h); continue; }
            yield return new Box(ib.X + 10, y, Math.Min(ib.W - 20, TextFit.Mono(it.Text, 15)), h);
            var value = Math.Min(ib.W - 20, TextFit.Mono(it.Value, 15));
            if (value > 0) { yield return new Box(ib.Right - 10 - value, y, value, h); }
        }
    }

    private static string N(double v) => DiagramEngine.F(v);
}
