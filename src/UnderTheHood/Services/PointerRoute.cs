namespace UnderTheHood.Services;

/// <summary>A frame or object of a memory scene, as far as pointers care.</summary>
public readonly record struct SceneBox(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
}

/// <summary>
/// The way a pointer takes from the edge of the box that holds a reference to the edge of the object it refers to.
/// It keeps to the gaps between boxes, so it never runs over a text or hides behind a box.
/// </summary>
public sealed record PointerRoute(string Path, double TipX, double TipY, bool Leftward)
{
    private const double Tip = 7;    // the dot at the end, off the object's edge
    private const double Clear = 9;  // off the boxes it passes

    /// <param name="from">The box the reference is in, <paramref name="y"/> the height of its slot.</param>
    /// <param name="to">The object, <paramref name="ty"/> the height to arrive at: its title or a field.</param>
    /// <param name="objects">Every object on the heap.</param>
    /// <param name="room">How far the handles of a pointer may be out beside the last column.</param>
    public static PointerRoute Find(SceneBox from, double y, SceneBox to, double ty, IReadOnlyList<SceneBox> objects, double room)
    {
        var way = to.X > from.Right ? 1 : to.Right < from.X ? -1 : 0;
        if (way == 0)
        {
            // Another object in the same column: out on the right and back in, short of the next column. A curve gets
            // three quarters of the way to its handles.
            var end = to.Right + Tip;
            var next = objects.Where(b => b.X > to.Right).Select(b => (b.X - to.Right) / 0.75 - 2).DefaultIfEmpty(room).Min();
            var reach = to.Right + Math.Min(18 + Math.Abs(ty - y) * 0.05, Math.Min(room, next));
            return new PointerRoute($"M{N(from.Right)} {N(y)} C{N(reach)} {N(y)} {N(reach)} {N(ty)} {N(end)} {N(ty)}", end, ty, false);
        }

        var start = way > 0 ? from.Right : from.X;
        var tip = way > 0 ? to.X - Tip : to.Right + Tip;
        var between = objects.Where(b => way > 0 ? b.X > start && b.Right < to.X : b.Right < start && b.X > to.Right).OrderBy(b => b.Y).ToList();
        var path = $"M{N(start)} {N(y)} ";
        if (between.Count == 0) return new PointerRoute(path + Bend(start, y, tip, ty), tip, ty, way < 0);

        // Past the columns in between: up or down in front of them, across between two boxes, and on to the object behind them.
        var near = way > 0 ? between.Min(b => b.X) : between.Max(b => b.Right);
        var far = way > 0 ? between.Max(b => b.Right) : between.Min(b => b.X);
        var across = Gaps(between).Select(g => g.To - g.From < 20 ? (g.From + g.To) / 2 : Math.Clamp(ty, g.From, g.To))
            .MinBy(h => Math.Abs(y - h) + Math.Abs(h - ty));
        return new PointerRoute($"{path}{Bend(start, y, near, across)} L{N(far)} {N(across)} {Bend(far, across, tip, ty)}", tip, ty, way < 0);
    }

    // The heights at which nothing is in the way: above the boxes, between them and below.
    private static IEnumerable<(double From, double To)> Gaps(List<SceneBox> boxes)
    {
        yield return (boxes[0].Y - Clear, boxes[0].Y - Clear);
        var bottom = boxes[0].Bottom + Clear;
        foreach (var b in boxes.Skip(1))
        {
            if (b.Y - Clear >= bottom) yield return (bottom, b.Y - Clear);
            bottom = Math.Max(bottom, b.Bottom + Clear);
        }
        yield return (bottom, double.MaxValue);
    }

    private static string Bend(double x, double y, double toX, double toY)
    {
        var pull = Math.Min(Math.Abs(toX - x) * 0.6, 70) * Math.Sign(toX - x);
        return $"C{N(x + pull)} {N(y)} {N(toX - pull)} {N(toY)} {N(toX)} {N(toY)}";
    }

    private static string N(double v) => DiagramEngine.F(v);
}
