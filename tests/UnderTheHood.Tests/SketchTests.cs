using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class SketchTests
{
    [Fact]
    public void Same_seed_gives_the_same_outline()
    {
        Assert.Equal(Sketch.Rect(140, 56, 10, "box-1"), Sketch.Rect(140, 56, 10, "box-1"));
        Assert.NotEqual(Sketch.Rect(140, 56, 10, "box-1"), Sketch.Rect(140, 56, 10, "box-2"));
    }

    [Fact]
    public void Outline_is_a_closed_path_that_stays_close_to_the_box()
    {
        var d = Sketch.Rect(200, 60, 12, "zone", wobble: 1.5);
        Assert.StartsWith("M ", d);
        Assert.EndsWith("Z", d);
        var numbers = d.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            .Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.All(numbers, n => Assert.InRange(n, -2, 202));
        Assert.DoesNotContain(",", d); // invariant culture
    }

    [Fact]
    public void Radius_is_clamped_to_half_the_shorter_side()
    {
        var d = Sketch.Rect(100, 30, 99, "chip", wobble: 0);
        Assert.StartsWith("M 15 0 ", d);
    }
}
