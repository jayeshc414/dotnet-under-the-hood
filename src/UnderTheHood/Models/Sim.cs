namespace UnderTheHood.Models;

/// <summary>
/// A playable simulation for one lesson step: actors (objects, threads, requests, messages...) that move between
/// zones over a timeline of keyframes. Each keyframe changes only what it names; the engine folds the keyframes up to
/// the current one, so scrubbing back and forth always draws a complete state. Positions come from zones and slots,
/// so the same timeline lays itself out for the wide and the tall (phone) canvas.
/// </summary>
public sealed record SimSpec
{
    public string Title { get; set; } = "";

    /// <summary>"local" for numbers replayed from a local .NET run, "model" for numbers computed by a formula.</summary>
    public string Source { get; set; } = "local";

    /// <summary>One line on where the numbers come from, such as "Local run, .NET 10, 4 cores".</summary>
    public string Note { get; set; } = "";

    public List<SimZone> Zones { get; set; } = [];
    public List<SimActor> Actors { get; set; } = [];
    public List<SimLink> Links { get; set; } = [];
    public List<SimCounter> Counters { get; set; } = [];
    public List<SimKey> Keys { get; set; } = [];

    /// <summary>Optional code shown beside the stage; each keyframe can highlight its running lines.</summary>
    public string Code { get; set; } = "";

    /// <summary>The language of <see cref="Code"/>, one of <see cref="Services.CodeHighlighter.Languages"/>.</summary>
    public string Lang { get; set; } = "csharp";

    /// <summary>Optional question asked before the simulation plays, answered when it reaches <see cref="SimPredict.RevealAt"/>.</summary>
    public SimPredict? Predict { get; set; }

    /// <summary>Optional name of a model in <c>SimModels</c> that rebuilds the timeline when a slider moves.</summary>
    public string Model { get; set; } = "";
    public List<SimSlider> Sliders { get; set; } = [];

    public static readonly IReadOnlySet<string> Sources = new HashSet<string>(StringComparer.Ordinal) { "local", "model" };
}

/// <summary>A labelled area that actors sit in, such as "Gen 0", "Thread pool" or "Queue". Placed for both canvases.</summary>
public sealed record SimZone
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Sub { get; set; } = "";
    public string Tone { get; set; } = "slate";

    /// <summary>Optional icon beside the label, one of <see cref="Services.SimIcons.Names"/>.</summary>
    public string Icon { get; set; } = "";

    /// <summary>How slots flow inside the zone: "row" (left to right, wrapping) or "column" (top to bottom, wrapping).</summary>
    public string Layout { get; set; } = "row";

    /// <summary>The size of one slot.</summary>
    public double CellW { get; set; } = 72;
    public double CellH { get; set; } = 52;

    /// <summary>The size of one slot on the tall canvas; zero means the same as on the wide one.</summary>
    public double TCellW { get; set; }
    public double TCellH { get; set; }

    /// <summary>Space kept free between the header and the first slot, for something placed by hand.</summary>
    public double Lead { get; set; }

    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }

    /// <summary>The zone on the tall canvas (600 × 820). Zero sizes fall back to the wide geometry scaled to fit.</summary>
    public double TX { get; set; }
    public double TY { get; set; }
    public double TW { get; set; }
    public double TH { get; set; }

    /// <summary>
    /// "" for a plain labelled area, "window" for a browser window (the label is its address, and actors sit on the page
    /// at <see cref="SimState.Box"/>), or "console" for program output.
    /// </summary>
    public string Look { get; set; } = "";

    /// <summary>With the "window" look: how many page units fit across the window, on both canvases.</summary>
    public double PageW { get; set; } = 400;

    /// <summary>Makes the zone a timeline: actors sit at their <see cref="SimState.Span"/>, in the row given by their slot.</summary>
    public SimAxis? Axis { get; set; }

    public static readonly IReadOnlySet<string> Layouts = new HashSet<string>(StringComparer.Ordinal) { "row", "column" };
    public static readonly IReadOnlySet<string> Looks = new HashSet<string>(StringComparer.Ordinal) { "", "window", "console" };
}

/// <summary>The horizontal scale of a timeline zone, such as 0 to 120 ms, and its rows, such as "Main thread" and "Network".</summary>
public sealed record SimAxis
{
    public double From { get; set; }
    public double To { get; set; } = 100;

    /// <summary>The distance between two ticks of the ruler; zero draws no ruler.</summary>
    public double Step { get; set; }

    /// <summary>Written after the last tick, such as "ms".</summary>
    public string Unit { get; set; } = "";

    /// <summary>Row titles from the top down. Empty for rows without a title, such as the levels of a flame graph.</summary>
    public List<string> Rows { get; set; } = [];

    /// <summary>Lines of text kept free under the rows for actors of kind "mark", whose slot is their line.</summary>
    public int Marks { get; set; }
}

/// <summary>Something that moves: an object on the heap, a thread, a request, a message, a lock, a service...</summary>
public sealed record SimActor
{
    public string Id { get; set; } = "";

    /// <summary>One of <see cref="Kinds"/>; decides the drawing.</summary>
    public string Kind { get; set; } = "object";
    public string Label { get; set; } = "";
    public string Sub { get; set; } = "";
    public string Tone { get; set; } = "blue";

    /// <summary>Optional icon inside the drawing, one of <see cref="Services.SimIcons.Names"/>.</summary>
    public string Icon { get; set; } = "";

    /// <summary>Optional size; zero means the kind's default, shrunk to fit the slot.</summary>
    public double W { get; set; }
    public double H { get; set; }

    /// <summary>The size on the tall canvas; zero means the same as on the wide one.</summary>
    public double TW { get; set; }
    public double TH { get; set; }

    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "object", "thread", "request", "message", "token", "lock", "service", "db", "cache", "user", "note", "label",
        // on a timeline: a stretch of time, and a moment
        "bar", "mark",
        // on a page in a browser window
        "text", "image", "button", "input", "block", "pointer",
        // in a console
        "line",
    };
}

/// <summary>A fixed arrow between two zones or actors; a keyframe can make it carry moving packets.</summary>
public sealed record SimLink
{
    public string Id { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Label { get; set; } = "";
    public string Tone { get; set; } = "slate";
    public bool Dashed { get; set; }
}

/// <summary>A readout above the stage that keyframes update, such as "Gen 0 collections: 3".</summary>
public sealed record SimCounter
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>"", "ok", "warn" or "risk".</summary>
    public string Tone { get; set; } = "";
}

/// <summary>One moment of the timeline.</summary>
public sealed record SimKey
{
    /// <summary>What is happening, in one sentence. Shown under the stage and read by screen readers.</summary>
    public string Caption { get; set; } = "";

    /// <summary>How long the keyframe holds at normal speed, in milliseconds.</summary>
    public int Ms { get; set; } = 1400;

    /// <summary>Changes to actors, by id. A field left out keeps its earlier value.</summary>
    public Dictionary<string, SimState> Set { get; set; } = new(StringComparer.Ordinal);

    /// <summary>New counter values, by counter id.</summary>
    public Dictionary<string, string> Counters { get; set; } = new(StringComparer.Ordinal);

    /// <summary>New counter tones, by counter id.</summary>
    public Dictionary<string, string> Tones { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Code lines (1-based) running at this moment; null keeps the previous highlight, empty clears it.</summary>
    public List<int>? Lines { get; set; }

    /// <summary>Links that carry moving packets during this keyframe only.</summary>
    public List<string> Flow { get; set; } = [];

    /// <summary>Zones drawn highlighted during this keyframe only.</summary>
    public List<string> Focus { get; set; } = [];
}

/// <summary>An actor's state from a keyframe on. Null fields keep their earlier value.</summary>
public sealed record SimState
{
    /// <summary>The zone the actor sits in.</summary>
    public string? In { get; set; }

    /// <summary>The slot inside the zone, counted from 0 in the zone's layout order.</summary>
    public int? Slot { get; set; }

    /// <summary>Free placement (centre point) on the wide canvas, used when the actor has no zone.</summary>
    public double? X { get; set; }
    public double? Y { get; set; }

    /// <summary>Free placement on the tall canvas.</summary>
    public double? TX { get; set; }
    public double? TY { get; set; }

    /// <summary>In a browser window: left, top, width and height in page units.</summary>
    public List<double>? Box { get; set; }

    /// <summary>On a timeline: the start and the duration, in the axis's unit. A mark needs only its moment.</summary>
    public List<double>? Span { get; set; }

    /// <summary>One of <see cref="States"/>.</summary>
    public string? State { get; set; }
    public string? Label { get; set; }
    public string? Sub { get; set; }
    public string? Tone { get; set; }

    public static readonly IReadOnlySet<string> States = new HashSet<string>(StringComparer.Ordinal)
    {
        "live", "hot", "marked", "dead", "waiting", "blocked", "done", "failed", "gone",
    };
}

/// <summary>Guess before you see: a question answered by the simulation itself.</summary>
public sealed record SimPredict
{
    public string Prompt { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public int Answer { get; set; }
    public string Explanation { get; set; } = "";

    /// <summary>The keyframe that reveals the answer; -1 means the last one.</summary>
    public int RevealAt { get; set; } = -1;
}

/// <summary>A knob that reruns the simulation's model.</summary>
public sealed record SimSlider
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public double Min { get; set; }
    public double Max { get; set; } = 10;
    public double Step { get; set; } = 1;
    public double Value { get; set; }
    public string Unit { get; set; } = "";
}
