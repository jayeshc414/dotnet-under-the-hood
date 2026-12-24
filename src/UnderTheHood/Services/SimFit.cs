using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>
/// Cuts the horizontal bands that no actor ever uses out of a simulation's canvas, so zones hug what they hold, and
/// gives stacked zones joined by an arrow enough room to see it. Content places zones on a roomy canvas; this decides
/// how tall the drawing really needs to be.
/// </summary>
public sealed class SimFit
{
    /// <summary>The least height worth drawing: below this a stage looks like a strip.</summary>
    public const double MinWide = 230, MinTall = 320;

    /// <summary>The least room between two stacked zones with an arrow from one to the other.</summary>
    public const double LinkGap = 40;

    private const double Margin = 10, MinZone = 78, ActorAbove = 6, ActorBelow = 12;

    private readonly List<(double From, double To, double Cut)> _bands;

    private SimFit(double height, List<(double, double, double)> bands) { Height = height; _bands = bands; }

    /// <summary>The canvas height after the empty bands are gone. A band with a negative cut is stretched instead.</summary>
    public double Height { get; }

    /// <summary>Where a point at <paramref name="y"/> on the original canvas ends up.</summary>
    public double Y(double y)
    {
        var cut = 0.0;
        foreach (var (from, to, size) in _bands)
        {
            if (y <= from) { break; }
            cut += y >= to ? size : size * (y - from) / (to - from);
        }
        return y - cut;
    }

    public SimRect Map(SimRect r)
    {
        var top = Y(r.Y);
        return new SimRect(r.X, top, r.W, Y(r.Y + r.H) - top);
    }

    /// <summary>Moves an actor without ever changing its size.</summary>
    public SimRect MapActor(SimRect r) => r with { Y = Y(r.Y) };

    public SimFrame Map(SimFrame f) => f with { Actors = f.Actors.Select(a => a with { Box = MapActor(a.Box) }).ToList() };

    /// <summary>Finds the bands of the wide or tall canvas that stay empty in every keyframe.</summary>
    public static SimFit For(SimSpec spec, bool tall)
    {
        var height = tall ? SimEngine.TallH : SimEngine.WideH;
        var used = new List<(double From, double To)>();
        foreach (var z in spec.Zones)
        {
            var r = SimEngine.ZoneRect(z, tall);
            // The empty part of a page or a timeline means something, so those zones keep their height.
            if (z.Look == "window" || z.Axis is not null) { used.Add((r.Y - Margin, r.Y + r.H + Margin)); continue; }
            used.Add((r.Y - Margin, Math.Min(r.Y + MinZone, r.Y + r.H)));
            used.Add((r.Y + r.H - 8, r.Y + r.H + Margin));
        }
        for (var k = 0; k < spec.Keys.Count; k++)
        {
            foreach (var a in SimEngine.At(spec, k, tall).Actors)
            {
                if (a.Visible) { used.Add((a.Box.Y - ActorAbove, a.Box.Y + a.Box.H + ActorBelow)); }
            }
        }
        if (used.Count == 0) { return new SimFit(height, []); }

        // An arrow between zones that sit one above the other needs room: keep the gap, or stretch it when it is too small.
        var stretch = new List<(double From, double To, double Cut)>();
        foreach (var (from, to) in LinkedGaps(spec, tall))
        {
            used.Add((from, Math.Min(to, from + LinkGap)));
            if (to - from is >= 1 and < LinkGap && (stretch.Count == 0 || from >= stretch[^1].To)) { stretch.Add((from, to, to - from - LinkGap)); }
        }

        used.Sort();
        var free = new List<(double From, double To)>();
        var at = 0.0;
        foreach (var (from, to) in used)
        {
            if (from > at) { free.Add((at, from)); }
            at = Math.Max(at, to);
        }
        if (at < height) { free.Add((at, height)); }

        // Keep a sensible minimum by cutting a little less of every band.
        var empty = free.Sum(b => b.To - b.From);
        var min = Math.Min(height, tall ? MinTall : MinWide);
        var share = empty <= 0 ? 0 : Math.Min(1, Math.Max(0, height - min) / empty);
        var cut = empty * share;
        // Stretching may use what was cut, but never more than the canvas.
        var extra = -stretch.Sum(b => b.Cut);
        var give = extra <= 0 ? 0 : Math.Min(1, cut / extra);
        var bands = free.Select(b => (b.From, b.To, Cut: (b.To - b.From) * share)).Concat(stretch.Select(b => (b.From, b.To, Cut: b.Cut * give))).OrderBy(b => b.From).ToList();
        return new SimFit(height - cut + extra * give, bands);
    }

    /// <summary>The gaps between linked zones that sit one above the other, from the top down.</summary>
    private static IEnumerable<(double From, double To)> LinkedGaps(SimSpec spec, bool tall)
    {
        var zones = spec.Zones.ToDictionary(z => z.Id, z => SimEngine.ZoneRect(z, tall), StringComparer.Ordinal);
        var gaps = new HashSet<(double, double)>();
        foreach (var l in spec.Links)
        {
            if (!zones.TryGetValue(l.From, out var a) || !zones.TryGetValue(l.To, out var b)) { continue; }
            var (upper, lower) = a.Y <= b.Y ? (a, b) : (b, a);
            var sideways = upper.X + upper.W <= lower.X || lower.X + lower.W <= upper.X;
            if (!sideways && lower.Y >= upper.Y + upper.H) { gaps.Add((upper.Y + upper.H, lower.Y)); }
        }
        return gaps.Order();
    }
}

/// <summary>Estimates text widths for the site's sans font, so labels can be sized to fit their box without measuring in the browser.</summary>
public static class SimText
{
    /// <summary>The width of <paramref name="text"/> in ems (semi-bold).</summary>
    public static double Ems(string text)
    {
        var w = 0.0;
        foreach (var c in text)
        {
            w += c switch
            {
                'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.29,
                ' ' or 't' or 'f' or 'r' or '(' or ')' or '[' or ']' or '/' or '"' or '-' => 0.38,
                'm' or 'w' or 'M' or 'W' or '@' or '%' or '→' or '…' or '—' => 0.92,
                >= 'A' and <= 'Z' => 0.7,
                >= '0' and <= '9' => 0.64,
                '<' or '>' or '=' or '+' or '_' or '×' => 0.62,
                _ => 0.59,
            };
        }
        return w;
    }

    /// <summary>The largest font size up to <paramref name="max"/> at which the text fits <paramref name="width"/>, but never below <paramref name="min"/>.</summary>
    public static double Fit(string text, double width, double max, double min)
    {
        var ems = Ems(text);
        return ems <= 0 ? max : Math.Clamp(width / ems, min, max);
    }
}
