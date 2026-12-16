using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Picks the scene state for a step, and describes it in words for screen readers.</summary>
public static class SceneEngine
{
    /// <summary>The scene at a step (1-based); step 0 is an empty stage, used to rewind before a replay.</summary>
    public static SceneFrame FrameAt(Lesson lesson, int step)
    {
        if (lesson.Scene is null || step <= 0 || lesson.Steps.Count == 0) return new SceneFrame();
        return lesson.Steps[Math.Min(step, lesson.Steps.Count) - 1].Scene ?? new SceneFrame();
    }

    public static string Describe(string type, SceneFrame f) => type switch
    {
        "memory" =>
            $"Stack, bottom to top: {Join(f.Stack.Select(s => s.Name + (s.State == "popped" ? " (returning)" : "") + Slots(s.Slots)))}. " +
            $"Heap: {Join(f.Heap.Select(o => o.Type + (o.State == "garbage" ? " (unreachable)" : "") + Slots(o.Fields)))}.",
        "hashtable" =>
            (f.Probe is { } p ? $"Key \"{p.Key}\" has hash {p.Hash}; {p.Hash} % {p.Mod} = bucket {p.Bucket}. {p.Note}. " : "") +
            $"{f.Buckets.Count} buckets; entries: {Join(f.Entries.Select((e, i) => e.State is "empty" ? null : e.State == "free" ? $"[{i}] free" : $"[{i}] \"{e.Key}\" = {e.Value}, next {e.Next}").OfType<string>())}.",
        "join" =>
            (f.Result is { } r ? $"{r.Title}: {r.Rows.Count} rows: {Join(r.Rows.Select(x => string.Join(" | ", x.Cells) + (x.State == "removed" ? " (removed by WHERE)" : "")))}. {r.Footer}" : "Two input tables."),
        _ => "",
    };

    private static string Slots(List<Slot> slots) =>
        slots.Count == 0 ? "" : " (" + string.Join(", ", slots.Select(s => s.Ref.Length > 0 ? $"{s.Name} → reference" : $"{s.Name} = {s.Value}")) + ")";

    private static string Join(IEnumerable<string> parts)
    {
        var list = parts.ToList();
        return list.Count == 0 ? "empty" : string.Join("; ", list);
    }
}
