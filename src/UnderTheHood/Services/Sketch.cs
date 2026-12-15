using System.Globalization;
using System.Text;

namespace UnderTheHood.Services;

/// <summary>
/// Builds slightly irregular outlines so diagram shapes look lightly hand-drawn.
/// The wobble is derived from the element id, so the same shape always looks the same.
/// </summary>
public static class Sketch
{
    /// <summary>A rounded rectangle whose edges bow by up to <paramref name="wobble"/> units.</summary>
    public static string Rect(double w, double h, double r, string seed, double wobble = 1.1)
    {
        r = Math.Max(0, Math.Min(r, Math.Min(w, h) / 2));
        var rng = new Jitter(seed);
        double J() => rng.Next() * wobble;

        var sb = new StringBuilder();
        // Each straight edge is a quadratic curve through a slightly displaced midpoint.
        sb.Append($"M {F(r + J())} {F(J() * .5)} ");
        sb.Append($"Q {F(w / 2)} {F(J())} {F(w - r)} {F(J() * .5)} ");
        sb.Append($"Q {F(w)} {F(0)} {F(w + J() * .4)} {F(r)} ");
        sb.Append($"Q {F(w + J())} {F(h / 2)} {F(w + J() * .4)} {F(h - r)} ");
        sb.Append($"Q {F(w)} {F(h)} {F(w - r)} {F(h + J() * .4)} ");
        sb.Append($"Q {F(w / 2)} {F(h + J())} {F(r)} {F(h + J() * .4)} ");
        sb.Append($"Q {F(0)} {F(h)} {F(J() * .4)} {F(h - r)} ");
        sb.Append($"Q {F(J())} {F(h / 2)} {F(J() * .4)} {F(r)} ");
        sb.Append($"Q {F(0)} {F(0)} {F(r)} {F(0)} Z");
        return sb.ToString();
    }

    private static string F(double v)
    {
        var r = Math.Round(v, 1);
        return (r == 0 ? 0 : r).ToString(CultureInfo.InvariantCulture); // never "-0"
    }

    /// <summary>Small deterministic generator (FNV-1a seed, xorshift steps) returning values in [-1, 1].</summary>
    private sealed class Jitter
    {
        private uint _state;

        public Jitter(string seed)
        {
            var hash = 2166136261u;
            foreach (var c in seed)
            {
                hash = (hash ^ c) * 16777619u;
            }
            _state = hash == 0 ? 1u : hash;
        }

        public double Next()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return _state / (double)uint.MaxValue * 2 - 1;
        }
    }
}
