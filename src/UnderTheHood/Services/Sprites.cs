using System.Globalization;
using System.Text;

namespace UnderTheHood.Services;

/// <summary>One path of a sprite and the class that colours it.</summary>
public sealed record SpritePart(string Class, string D);

/// <summary>A small isometric picture, drawn once per diagram as an SVG &lt;symbol&gt; on a 40×40 grid.</summary>
public sealed record Sprite(string Name, IReadOnlyList<SpritePart> Parts);

/// <summary>
/// The site's own isometric sprites for .NET subjects, built from 30° blocks so they share one style.
/// Faces use the classes iso-top, iso-left and iso-right; line details use iso-mark.
/// </summary>
public static class Sprites
{
    private static readonly double Tan30 = Math.Tan(Math.PI / 6);

    public static readonly IReadOnlyList<Sprite> All =
    [
        new("clr", [.. Block(20, 6, 14, 14), Mark("M20 13.5 L26 16.9 L20 20.4 L14 16.9 Z")]),
        new("jit", [.. Block(20, 6, 14, 14), Mark("M29 23 L25.5 28.5 L29.5 28.5 L26 34")]),
        new("heap", [.. Block(20, 20, 15, 5, "g2"), .. Block(20, 13, 13, 5, "g1"), .. Block(20, 6, 11, 5, "g0")]),
        new("stack", [.. Block(20, 21, 12, 4), .. Block(20, 14.5, 12, 4), .. Block(20, 8, 12, 4)]),
        new("threads", [.. Block(20, 8, 6, 6), .. Block(11, 13, 6, 6), .. Block(29, 13, 6, 6), .. Block(20, 18, 6, 6)]),
        new("gc", [.. Block(20, 6, 14, 14), Mark("M15.5 14.5 A5 2.9 0 1 1 20 17.9 M20 17.9 l-2.6 -0.6 M20 17.9 l-1.2 2.1")]),
        new("kestrel", [.. Block(20, 6, 14, 14), Mark("M9 19.5 L17 24 M9 23.5 L17 28 M9 27.5 L17 32")]),
        new("request", [.. Block(20, 20, 11, 4), Mark("M20 7 L20 16 M16.5 12.5 L20 16 L23.5 12.5")]),
    ];

    public static readonly IReadOnlySet<string> Names =
        All.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// An isometric block: <paramref name="cx"/> is the centre line, <paramref name="top"/> the highest point,
    /// <paramref name="half"/> half the width and <paramref name="depth"/> the height of the side faces.
    /// </summary>
    private static SpritePart[] Block(double cx, double top, double half, double depth, string extra = "")
    {
        var hh = half * Tan30;
        var suffix = extra.Length == 0 ? "" : " " + extra;
        return
        [
            new("iso-left" + suffix, Poly((cx - half, top + hh), (cx, top + 2 * hh), (cx, top + 2 * hh + depth), (cx - half, top + hh + depth))),
            new("iso-right" + suffix, Poly((cx, top + 2 * hh), (cx + half, top + hh), (cx + half, top + hh + depth), (cx, top + 2 * hh + depth))),
            new("iso-top" + suffix, Poly((cx, top), (cx + half, top + hh), (cx, top + 2 * hh), (cx - half, top + hh))),
        ];
    }

    private static SpritePart Mark(string d) => new("iso-mark", d);

    private static string Poly(params (double X, double Y)[] points)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < points.Length; i++)
        {
            sb.Append(i == 0 ? "M" : " L")
              .Append(Math.Round(points[i].X, 2).ToString(CultureInfo.InvariantCulture)).Append(' ')
              .Append(Math.Round(points[i].Y, 2).ToString(CultureInfo.InvariantCulture));
        }
        return sb.Append(" Z").ToString();
    }
}
