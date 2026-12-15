namespace UnderTheHood.Models;

public sealed record Diagram
{
    public double Width { get; set; } = 800;
    public double Height { get; set; } = 450;
    public List<DiagramElement> Elements { get; set; } = [];

    /// <summary>What the colours mean in this diagram, shown under the stage.</summary>
    public List<LegendItem> Legend { get; set; } = [];
}

/// <summary>One legend entry: a swatch in a tone ("box"), or a solid or dashed connector ("arrow", "dashed").</summary>
public sealed record LegendItem
{
    public string Kind { get; set; } = "box";
    public string Tone { get; set; } = "slate";
    public string Label { get; set; } = "";
}

/// <summary>
/// One shape in a diagram. Kinds: box, zone, chip, text, arrow.
/// Arrows join two other elements (<see cref="From"/> and <see cref="To"/>) and follow them when they move.
/// </summary>
public sealed record DiagramElement
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "box";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 140;
    public double H { get; set; } = 56;
    public string Label { get; set; } = "";
    public string Sub { get; set; } = "";
    public string Tone { get; set; } = "slate";

    /// <summary>Visible before the first step.</summary>
    public bool Visible { get; set; }

    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public bool Dashed { get; set; }

    /// <summary>An isometric sprite drawn on the element's corner (see <c>Sprites.Names</c>), or empty.</summary>
    public string Sprite { get; set; } = "";

    /// <summary>Bends an arrow sideways by this many units (0 = straight).</summary>
    public double Curve { get; set; }

    public static readonly IReadOnlySet<string> Kinds =
        new HashSet<string>(StringComparer.Ordinal) { "box", "zone", "chip", "text", "arrow" };

    public static readonly IReadOnlySet<string> Tones =
        new HashSet<string>(StringComparer.Ordinal) { "slate", "teal", "blue", "violet", "amber", "red", "green", "pink" };
}
