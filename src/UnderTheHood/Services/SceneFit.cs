using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>The part of its canvas a scene is drawn on: how high the picture is in each layout, and how far down the panels of a memory scene reach.</summary>
public sealed record SceneSize(double Wide, double Tall, double WidePanel, double TallPanel)
{
    public static readonly SceneSize Full = new(StructLayout.WideH, StructLayout.TallH, MemoryLayout.WideBottom, MemoryLayout.TallBottom);
}

/// <summary>
/// Ends a scene's picture where its drawing ends. The canvas is sized for the fullest step there can be, and without this
/// most steps would leave a third of it empty. The wide picture keeps one height for the whole lesson, so the page
/// doesn't jump from step to step; the tall one (phones, where the explanation follows below) hugs each step.
/// The panels of a memory scene follow the same rule.
/// </summary>
public sealed class SceneFit
{
    /// <summary>The least height worth drawing: below this the stage looks like a strip.</summary>
    public const double MinWide = 260, MinTall = 300, MinTallPanel = 400;

    private const double Margin = 14;

    private readonly string _type;
    private readonly double _wide, _widePanel;

    /// <param name="type">The scene type (memory, hashtable, join or structure).</param>
    /// <param name="steps">The lesson's steps that show the scene.</param>
    public SceneFit(string type, IReadOnlyList<SceneFrame> steps)
    {
        _type = type;
        _widePanel = type != "memory" || steps.Count == 0 ? MemoryLayout.WideBottom : steps.Max(f => MemoryLayout.Needed(f, false));
        _wide = steps.Count == 0 ? StructLayout.WideH : Math.Max(MinWide, steps.Max(f => Bottom(f, false)));
    }

    public SceneSize At(SceneFrame frame) => new(_wide, Math.Max(MinTall, Bottom(frame, true)), _widePanel, TallPanel(frame));

    private double TallPanel(SceneFrame f) => _type == "memory" ? Math.Max(MinTallPanel, MemoryLayout.Needed(f, true)) : MemoryLayout.TallBottom;

    private double Bottom(SceneFrame f, bool tall) => CodeStrip.Extra(f.Code, tall) + (_type switch
    {
        "memory" => (tall ? TallPanel(f) : _widePanel) + 12,
        "structure" when f.Nodes.Count > 0 || f.Seq is not null => StructLayout.Bottom(f, tall) + Margin,
        "join" => JoinLayout.For(tall).Bottom(f) + Margin,
        "hashtable" => HashLayout.For(tall).Bottom(f) + Margin,
        _ => tall ? StructLayout.TallH : StructLayout.WideH,
    });
}

/// <summary>Where the stack and heap panels of a memory scene are, and how tall frames and objects get.</summary>
public sealed record MemoryLayout(double StackX, double StackW, double HeapX, double HeapW, double Bottom, int HeapCols, double SlotH, bool Tall)
{
    /// <summary>How far down the panels reach on a full canvas.</summary>
    public const double WideBottom = 604, TallBottom = 808;

    public double Top => 84;
    public double HeadH => 40;
    public double Gap => 12;

    public static MemoryLayout For(bool tall, double bottom) => tall
        ? new MemoryLayout(12, 282, 306, 282, bottom, 1, 36, true)
        : new MemoryLayout(24, 380, 448, 528, bottom, 2, 34, false);

    /// <summary>Where the heap's objects start, below the panel's title.</summary>
    public double HeapTop => Top + (Tall ? 64 : 48);

    /// <summary>Where the heap's bands start, when it has bands.</summary>
    public double BandTop => Top + (Tall ? 60 : 44);

    public int BandCols => Tall ? 2 : 3;

    /// <summary>The gaps between columns of objects, wide enough for pointers.</summary>
    public double ColGap => 26;

    public double BandGap => Tall ? 14 : 20;

    public double FrameH(MemFrame f) => HeadH + Math.Max(1, f.Slots.Count) * SlotH + 6;

    /// <summary>An object with no fields is just its header.</summary>
    public double ObjectH(HeapObject o) => o.Fields.Count == 0 ? HeadH : HeadH + o.Fields.Count * SlotH + 6;

    /// <summary>How far down the panels must reach to hold a step's frames and objects.</summary>
    public static double Needed(SceneFrame f, bool tall)
    {
        var l = For(tall, 0);
        var stack = l.HeapTop + f.Stack.Sum(s => l.FrameH(s) + l.Gap) + 16;
        double heap;
        if (f.Regions.Count == 0)
        {
            var column = Enumerable.Repeat(l.HeapTop, l.HeapCols).ToArray();
            for (var i = 0; i < f.Heap.Count; i++) { column[i % l.HeapCols] += l.ObjectH(f.Heap[i]) + l.Gap + 14; }
            heap = column.Max();
        }
        else
        {
            // Bands share one height, so the fullest band decides.
            var band = f.Regions.Max(r => 28 + f.Heap.Where(o => o.Region == r).Chunk(l.BandCols).Sum(row => row.Max(l.ObjectH) + 18) - 10);
            heap = l.BandTop + f.Regions.Count * Math.Max(72, band) + (f.Regions.Count - 1) * 8 + 10;
        }
        return Math.Max(stack, heap);
    }
}

/// <summary>Where the two inputs and the result of a join scene are, and how high their rows are.</summary>
public sealed record JoinLayout(double LeftX, double LeftW, double RightX, double RightW, double TableTop,
                                double ResultX, double ResultW, double ResultTop, double ResultBottom, double MaxRow)
{
    /// <summary>The least row height with letters of their own size: a longer result makes the picture higher.</summary>
    public const double MinRow = 27;

    public static JoinLayout For(bool tall) => tall
        ? new JoinLayout(12, 214, 286, 302, 104, 12, 576, 470, 808, 38)
        : new JoinLayout(24, 300, 520, 456, 100, 24, 952, 400, 612, 30);

    private static int InputRows(SceneFrame f) => Math.Max(f.Left?.Rows.Count ?? 0, f.Right?.Rows.Count ?? 0);

    /// <summary>Input rows share one height so links run straight across; it shrinks for long tables.</summary>
    public double RowH(SceneFrame f) => Math.Min(MaxRow, (ResultTop - 40 - TableTop) / Math.Max(6, InputRows(f) + 1));

    public double ResultRowH(SceneFrame f) => Math.Clamp((ResultBottom - 30 - ResultTop) / Math.Max(6, (f.Result?.Rows.Count ?? 0) + 1), MinRow, MaxRow);

    public double Bottom(SceneFrame f) => f.Result is { } result
        ? ResultTop + (result.Rows.Count + 1) * ResultRowH(f) + (result.Footer.Length > 0 ? 30 : 0)
        : TableTop + (InputRows(f) + 1) * RowH(f);
}

/// <summary>Where the parts of a hash table scene are: the steps from key to bucket, the buckets and the entries.</summary>
public sealed record HashLayout(double PipeX, double PipeY, double PipeW, double PipeH, double PipeStep, bool PipeAcross,
                                double NoteX, double NoteY, double BucketX, double BucketW, double EntryX, double EntryW,
                                double ColTop, double ColBottom)
{
    public static HashLayout For(bool tall) => tall
        ? new HashLayout(14, 76, 132, 62, 146, true, 300, 170, 14, 112, 176, 360, 236, 808)
        : new HashLayout(24, 92, 210, 62, 92, false, 24, 470, 288, 130, 486, 430, 104, 604);

    private static int Rows(SceneFrame f) => Math.Max(f.Buckets.Count, f.Entries.Count);

    /// <summary>Rows get lower when the arrays grow (7 → 17 rows).</summary>
    public double RowH(SceneFrame f) => Math.Min(64, (ColBottom - ColTop) / Math.Max(7, Rows(f)));

    public double Bottom(SceneFrame f) => ColTop + Math.Max(7, Rows(f)) * RowH(f);
}
