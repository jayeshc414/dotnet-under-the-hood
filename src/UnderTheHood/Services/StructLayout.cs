using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>
/// Sizes and places the parts of a structure scene. Nodes are placed by the lesson (x, y, width for each layout);
/// their height and the position of each item inside them follow from their kind and contents.
/// Shared by the component and the content tests, so a test can check that everything fits the canvas.
/// </summary>
public static class StructLayout
{
    public const double HeadH = 38, ColH = 28, RowH = 34, CellH = 54, ChipH = 30, ChipGap = 8, Pad = 8;
    public const double WideW = 1000, WideH = 620, TallW = 600, TallH = 820, Top = 72;

    public sealed record Box(double X, double Y, double W, double H)
    {
        public double Right => X + W;
        public double Bottom => Y + H;
        public double Cx => X + W / 2;
        public double Cy => Y + H / 2;
    }

    public static StructPos Pos(StructNode n, bool tall) => tall ? n.Tall : n.At;

    public static Box NodeBox(StructNode n, bool tall)
    {
        var p = Pos(n, tall);
        return new Box(p.X, p.Y, p.W, Height(n, p.W));
    }

    public static double Height(StructNode n, double w) => n.Kind switch
    {
        "rows" => HeadH + Math.Max(1, n.Items.Count) * RowH + Pad,
        "cells" => HeadH + CellH + Pad + 2,
        "grid" => HeadH + ColH + Math.Max(1, n.Items.Count) * RowH + Pad,
        "chips" => HeadH + ChipRows(n, w) * (ChipH + ChipGap) + Pad,
        _ => HeadH + (n.Sub.Length > 0 ? 34 : 4),
    };

    /// <summary>Each item's box relative to the node's top-left corner.</summary>
    public static List<Box> Items(StructNode n, double w)
    {
        var boxes = new List<Box>();
        switch (n.Kind)
        {
            case "rows":
                for (var i = 0; i < n.Items.Count; i++) boxes.Add(new Box(6, HeadH + 4 + i * RowH, w - 12, RowH - 4));
                break;
            case "grid":
                for (var i = 0; i < n.Items.Count; i++) boxes.Add(new Box(6, HeadH + ColH + 4 + i * RowH, w - 12, RowH - 4));
                break;
            case "cells":
            {
                var cw = (w - 12) / Math.Max(1, n.Items.Count);
                for (var i = 0; i < n.Items.Count; i++) boxes.Add(new Box(6 + i * cw, HeadH + 4, cw - 4, CellH));
                break;
            }
            case "chips":
            {
                double x = Pad, y = HeadH + 4;
                foreach (var item in n.Items)
                {
                    var cw = ChipW(item);
                    if (x + cw > w - Pad && x > Pad) { x = Pad; y += ChipH + ChipGap; }
                    boxes.Add(new Box(x, y, Math.Min(cw, w - 2 * Pad), ChipH));
                    x += cw + ChipGap;
                }
                break;
            }
        }
        return boxes;
    }

    /// <summary>Whether items are full-width rows (arrows meet them at the sides).</summary>
    public static bool RowLike(StructNode n) => n.Kind is "rows" or "grid";

    /// <summary>A grid's column edges (x of each column's left side, plus the right end), relative to the node.</summary>
    public static List<double> ColumnXs(StructNode n, double w)
    {
        var count = Math.Max(1, n.Columns.Count);
        var weights = n.Widths.Count == count ? n.Widths : Enumerable.Repeat(1.0, count).ToList();
        var total = weights.Sum();
        var xs = new List<double> { 6 };
        foreach (var wt in weights) xs.Add(xs[^1] + (w - 12) * wt / total);
        return xs;
    }

    private static double ChipW(StructItem i) => (i.Text.Length + (i.Value.Length > 0 ? i.Value.Length + 1 : 0)) * 9 + 24;

    private static int ChipRows(StructNode n, double w)
    {
        if (n.Items.Count == 0) return 1;
        var rows = 1;
        double x = Pad;
        foreach (var item in n.Items)
        {
            var cw = ChipW(item);
            if (x + cw > w - Pad && x > Pad) { rows++; x = Pad; }
            x += cw + ChipGap;
        }
        return rows;
    }

    /// <summary>The node box or the item box (in scene coordinates) an edge end names: "node" or "node/item".</summary>
    public static (Box Box, StructNode Node, int Item)? Resolve(SceneFrame f, string end, bool tall)
    {
        var parts = end.Split('/', 2);
        var node = f.Nodes.FirstOrDefault(n => n.Id == parts[0]);
        if (node is null) return null;
        var nb = NodeBox(node, tall);
        if (parts.Length == 1) return (nb, node, -1);
        var index = node.Items.FindIndex(i => i.Key == parts[1]);
        if (index < 0) return null;
        var ib = Items(node, nb.W)[index];
        return (new Box(nb.X + ib.X, nb.Y + ib.Y, ib.W, ib.H), node, index);
    }

    public const double SeqHeadH = 52, SeqRowH = 48;

    /// <summary>The box a sequence chart occupies in one layout.</summary>
    public static Box SeqBox(SeqChart c, bool tall)
    {
        var p = tall ? c.Tall : c.At;
        return new Box(p.X, p.Y, p.W, SeqHeadH + 12 + Math.Max(1, c.Messages.Count) * SeqRowH + 6);
    }

    /// <summary>The x of each actor's lifeline, in order.</summary>
    public static List<double> SeqColumns(SeqChart c, bool tall)
    {
        var b = SeqBox(c, tall);
        var n = Math.Max(1, c.Actors.Count);
        return Enumerable.Range(0, c.Actors.Count).Select(i => b.X + b.W * (i + 0.5) / n).ToList();
    }
}
