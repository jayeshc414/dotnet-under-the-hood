namespace UnderTheHood.Models;

/// <summary>
/// A concept-specific animated scene that replaces the generic box diagram for a lesson.
/// Each step carries a complete <see cref="SceneFrame"/>, so going back or replaying a step just draws that state;
/// parts keep their identity between steps (by id), so changes animate instead of jumping.
/// </summary>
public sealed record SceneSpec
{
    /// <summary>"memory", "hashtable" or "join".</summary>
    public string Type { get; set; } = "";

    public static readonly IReadOnlySet<string> Types =
        new HashSet<string>(StringComparer.Ordinal) { "memory", "hashtable", "join", "structure" };
}

/// <summary>The state of a scene at one step. Only the fields for the lesson's scene type are used.</summary>
public sealed record SceneFrame
{
    /// <summary>A short line of code or SQL shown across the top of the scene.</summary>
    public string Code { get; set; } = "";

    // memory
    public List<MemFrame> Stack { get; set; } = [];
    public List<HeapObject> Heap { get; set; } = [];

    /// <summary>Optional bands that divide the heap (for example "gen 0", "gen 1", "gen 2"); objects name theirs in <see cref="HeapObject.Region"/>.</summary>
    public List<string> Regions { get; set; } = [];

    /// <summary>Optional captions replacing the default stack and heap panel subtitles (for example which thread is running).</summary>
    public string StackLabel { get; set; } = "";
    public string HeapLabel { get; set; } = "";

    // hashtable
    public HashProbe? Probe { get; set; }

    /// <summary>For each bucket, the index of the first entry in its chain, or -1 when empty.</summary>
    public List<int> Buckets { get; set; } = [];
    public List<HashEntry> Entries { get; set; } = [];

    /// <summary>Bucket indexes drawn highlighted.</summary>
    public List<int> HotBuckets { get; set; } = [];

    // join
    public JoinTable? Left { get; set; }
    public JoinTable? Right { get; set; }
    public JoinResult? Result { get; set; }

    /// <summary>Pairs of [left row, right row] that the join condition matched, drawn as links.</summary>
    public List<List<int>> Links { get; set; } = [];

    // structure
    public List<StructNode> Nodes { get; set; } = [];
    public List<StructEdge> Edges { get; set; } = [];

    /// <summary>Structure scene: an optional sequence chart (who sends what to whom, in order) beside the boxes.</summary>
    public SeqChart? Seq { get; set; }
}

/// <summary>
/// A part of a data structure scene: a box with a title and its contents, drawn as rows (a table, a page, a hash),
/// cells (an array, a queue, a list), chips (a set), a grid (a SQL table or result set) or just a box. Placed explicitly for both layouts.
/// </summary>
public sealed record StructNode
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>A short caption beside the title (a box shows it as its body).</summary>
    public string Sub { get; set; } = "";

    /// <summary>"rows", "cells", "chips", "grid" or "box".</summary>
    public string Kind { get; set; } = "rows";
    public List<StructItem> Items { get; set; } = [];

    /// <summary>A grid's column headings; each of its items has one cell per column.</summary>
    public List<string> Columns { get; set; } = [];

    /// <summary>Optional relative column widths for a grid (equal when empty).</summary>
    public List<double> Widths { get; set; } = [];

    /// <summary>Position in the wide layout (1000 × 620).</summary>
    public StructPos At { get; set; } = new();

    /// <summary>Position in the tall phone layout (600 × 820).</summary>
    public StructPos Tall { get; set; } = new();

    public string Tone { get; set; } = "";

    /// <summary>"" , "new", "hot", "dim" or "garbage".</summary>
    public string State { get; set; } = "";

    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "rows", "cells", "chips", "grid", "box" };
    public static readonly IReadOnlySet<string> States = new HashSet<string>(StringComparer.Ordinal) { "", "new", "hot", "dim", "garbage" };
}

public sealed record StructPos
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
}

public sealed record StructItem
{
    /// <summary>Identity for animation and edges; defaults to <see cref="Text"/>.</summary>
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Value { get; set; } = "";
    public string Tone { get; set; } = "";

    /// <summary>"", "new", "hot", "dim" or "gone".</summary>
    public string State { get; set; } = "";

    /// <summary>Optional 0–1 bar drawn behind a row (how full a page is, a share of memory).</summary>
    public double? Fill { get; set; }

    /// <summary>A grid row's values, one per column.</summary>
    public List<string> Cells { get; set; } = [];

    /// <summary>Columns of a grid row to highlight (a value just computed, the column being compared).</summary>
    public List<int> HotCells { get; set; } = [];

    public string Key => Id.Length > 0 ? Id : Text.Length > 0 ? Text : string.Join("|", Cells);

    public static readonly IReadOnlySet<string> States = new HashSet<string>(StringComparer.Ordinal) { "", "new", "hot", "dim", "gone" };
}

/// <summary>An arrow between nodes or items, written "node" or "node/item".</summary>
public sealed record StructEdge
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Label { get; set; } = "";
    public string Tone { get; set; } = "";
    public bool Dashed { get; set; }
}

public sealed record MemFrame
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Slot> Slots { get; set; } = [];

    /// <summary>"" (normal), "new" (just pushed), "popped" (leaving) or "hot" (the running frame).</summary>
    public string State { get; set; } = "";
}

/// <summary>A local, parameter or field: a value stored in place, or a reference to a heap object.</summary>
public sealed record Slot
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>The id of the heap object this slot points at, or empty for a value stored in place.</summary>
    public string Ref { get; set; } = "";

    /// <summary>With <see cref="Ref"/>: the name of the target object's field the pointer lands on (a span pointing into the middle of a string).</summary>
    public string RefField { get; set; } = "";

    /// <summary>Optional tone for the slot (see <see cref="DiagramElement.Tones"/>).</summary>
    public string Tone { get; set; } = "";
}

public sealed record HeapObject
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public List<Slot> Fields { get; set; } = [];

    /// <summary>The heap band the object sits in, one of <see cref="SceneFrame.Regions"/>; empty when the heap has no bands.</summary>
    public string Region { get; set; } = "";

    /// <summary>"" (live), "new" (just allocated), "garbage" (unreachable) or "hot" (the step's subject).</summary>
    public string State { get; set; } = "";
}

/// <summary>A key being hashed: key, hash code, bucket count and the bucket it lands in.</summary>
public sealed record HashProbe
{
    public string Key { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Mod { get; set; }
    public int Bucket { get; set; }

    /// <summary>What happens next, such as "empty: store at [0]" or "hash matches, Equals: true".</summary>
    public string Note { get; set; } = "";
}

public sealed record HashEntry
{
    public string Key { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>The next entry in the same bucket's chain, or -1.</summary>
    public int Next { get; set; } = -1;

    /// <summary>"" (used), "new", "hot" (being compared), "free" (on the free list) or "empty".</summary>
    public string State { get; set; } = "";
}

public sealed record JoinTable
{
    public string Name { get; set; } = "";
    public List<string> Columns { get; set; } = [];
    public List<List<string>> Rows { get; set; } = [];

    /// <summary>Per row: "" (neutral), "match", "miss" (no partner) or "dim".</summary>
    public List<string> States { get; set; } = [];
}

public sealed record JoinResult
{
    public string Title { get; set; } = "";
    public List<string> Columns { get; set; } = [];
    public List<JoinResultRow> Rows { get; set; } = [];

    /// <summary>Shown under the grid, such as "7 rows".</summary>
    public string Footer { get; set; } = "";
}

public sealed record JoinResultRow
{
    public string Id { get; set; } = "";
    public List<string> Cells { get; set; } = [];

    /// <summary>"" (a match), "outer" (padded with NULLs), "removed" (filtered out) or "dup" (repeated by a join).</summary>
    public string State { get; set; } = "";
}

/// <summary>
/// A sequence chart: participants across the top with lifelines down, and messages between them, one row each,
/// in the order they happen. Messages keep their identity by id, so a step that adds messages draws only those.
/// </summary>
public sealed record SeqChart
{
    public List<SeqActor> Actors { get; set; } = [];
    public List<SeqMessage> Messages { get; set; } = [];

    /// <summary>Position in the wide layout; the height follows from the number of messages.</summary>
    public StructPos At { get; set; } = new();

    /// <summary>Position in the tall phone layout.</summary>
    public StructPos Tall { get; set; } = new();
}

public sealed record SeqActor
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Sub { get; set; } = "";
    public string Tone { get; set; } = "";
}

public sealed record SeqMessage
{
    public string Id { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Label { get; set; } = "";

    /// <summary>A second, smaller line under the arrow (a header, a status, a timing).</summary>
    public string Note { get; set; } = "";
    public string Tone { get; set; } = "";

    /// <summary>"", "new", "hot", "dim" or "fail".</summary>
    public string State { get; set; } = "";

    /// <summary>A reply or a message that isn't a request, drawn dashed.</summary>
    public bool Dashed { get; set; }

    public static readonly IReadOnlySet<string> States = new HashSet<string>(StringComparer.Ordinal) { "", "new", "hot", "dim", "fail" };
}
