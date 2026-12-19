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
            $"Heap: {Join(f.Heap.Select(o => o.Type + (o.Region.Length > 0 ? $" in {o.Region}" : "") + (o.State == "garbage" ? " (unreachable)" : "") + Slots(o.Fields)))}.",
        "hashtable" =>
            (f.Probe is { } p ? $"Key \"{p.Key}\" has hash {p.Hash}; {p.Hash} % {p.Mod} = bucket {p.Bucket}. {p.Note}. " : "") +
            $"{f.Buckets.Count} buckets; entries: {Join(f.Entries.Select((e, i) => e.State is "empty" ? null : e.State == "free" ? $"[{i}] free" : $"[{i}] \"{e.Key}\" = {e.Value}, next {e.Next}").OfType<string>())}.",
        "join" =>
            (f.Result is { } r ? $"{r.Title}: {r.Rows.Count} rows: {Join(r.Rows.Select(x => string.Join(" | ", x.Cells) + (x.State == "removed" ? " (removed by WHERE)" : "")))}. {r.Footer}" : "Two input tables."),
        "structure" => Join(f.Nodes.Where(n => n.State != "dim").Select(n =>
            n.Title + (n.Sub.Length > 0 ? $" ({n.Sub})" : "") + (n.Columns.Count > 0 ? $" [{string.Join(", ", n.Columns)}]" : "") + (n.Items.Count == 0 ? "" : ": " + string.Join(", ", n.Items.Where(i => i.State != "gone").Select(i => i.Cells.Count > 0 ? string.Join(" | ", i.Cells) : i.Value.Length > 0 ? $"{i.Text} {i.Value}" : i.Text))))) + "." +
            (f.Edges.Count == 0 ? "" : " Arrows: " + string.Join("; ", f.Edges.Select(e => $"{e.From} to {e.To}{(e.Label.Length > 0 ? $" ({e.Label})" : "")}")) + ".") +
            (f.Seq is { } q ? " Sequence: " + Join(q.Messages.Where(m => m.State != "dim").Select(m => Message(q, m))) + "." : ""),
        _ => "",
    };

    private static string Message(SeqChart c, SeqMessage m)
    {
        string Name(string id) => c.Actors.FirstOrDefault(a => a.Id == id)?.Title ?? id;
        return $"{Name(m.From)} → {Name(m.To)}: {m.Label}{(m.Note.Length > 0 ? $" ({m.Note})" : "")}{(m.State == "fail" ? " (fails)" : "")}";
    }

    private static string Slots(List<Slot> slots) =>
        slots.Count == 0 ? "" : " (" + string.Join(", ", slots.Select(s => s.Ref.Length > 0 ? $"{s.Name} → reference{(s.Value.Length > 0 ? " (" + s.Value + ")" : "")}" : $"{s.Name} = {s.Value}")) + ")";

    private static string Join(IEnumerable<string> parts)
    {
        var list = parts.ToList();
        return list.Count == 0 ? "empty" : string.Join("; ", list);
    }

    /// <summary>
    /// What a memory step did, from the difference between two frames: frames pushed and returning, locals and fields
    /// that appeared or changed, objects allocated, promoted to another band, or left unreachable.
    /// </summary>
    public static IEnumerable<string> MemoryChanges(SceneFrame before, SceneFrame after)
    {
        var types = after.Heap.ToDictionary(o => o.Id, o => o.Type);
        string Show(Slot s) => s.Ref.Length > 0
            ? $"{s.Name} → {(types.TryGetValue(s.Ref, out var t) ? t : "object")}{(s.Value.Length > 0 ? $" ({s.Value})" : "")}"
            : $"{s.Name} = {s.Value}";
        static bool Same(Slot a, Slot b) => a.Value == b.Value && a.Ref == b.Ref && a.RefField == b.RefField;

        var oldFrames = before.Stack.ToDictionary(f => f.Id);
        foreach (var f in after.Stack)
        {
            if (!oldFrames.TryGetValue(f.Id, out var old) || old.State == "popped")
            {
                if (f.State != "popped") yield return $"{f.Name} called";
            }
            else if (f.State == "popped") yield return $"{f.Name} returns";
            var oldSlots = old is null || old.State == "popped" ? [] : old.Slots.ToDictionary(s => s.Name);
            if (f.State == "popped") continue;
            foreach (var s in f.Slots)
            {
                if (!oldSlots.TryGetValue(s.Name, out var o)) yield return Show(s);
                else if (!Same(o, s)) yield return $"{Show(s)} (updated)";
            }
        }

        var oldObjects = before.Heap.ToDictionary(o => o.Id);
        foreach (var o in after.Heap)
        {
            if (!oldObjects.TryGetValue(o.Id, out var old))
            {
                if (o.State != "garbage") yield return $"{o.Type} allocated{(o.Region.Length > 0 ? $" in {o.Region}" : "")}";
                continue;
            }
            if (o.State == "garbage" && old.State != "garbage") yield return $"{o.Type} unreachable";
            if (o.Region != old.Region && o.Region.Length > 0) yield return $"{o.Type} promoted to {o.Region}";
            var oldFields = old.Fields.ToDictionary(s => s.Name);
            foreach (var s in o.Fields)
            {
                if (!oldFields.TryGetValue(s.Name, out var f) || !Same(f, s)) yield return $"{o.Type}.{Show(s)} (updated)";
            }
        }
        // Garbage that disappears was reclaimed; live objects that disappear belong to an earlier example and go unmentioned.
        foreach (var o in before.Heap.Where(o => !types.ContainsKey(o.Id) && o.State == "garbage"))
        {
            yield return $"{o.Type} reclaimed";
        }
    }

    /// <summary>What a structure step did: boxes that appeared or went, and items added, changed or removed.</summary>
    public static IEnumerable<string> StructureChanges(SceneFrame before, SceneFrame after)
    {
        if (after.Seq is { } seq)
        {
            var seen = before.Seq?.Messages.ToDictionary(m => m.Id) ?? [];
            foreach (var m in seq.Messages)
            {
                if (m.State == "dim") continue;
                if (!seen.TryGetValue(m.Id, out var was) || (m.State == "fail" && was.State != "fail") || was.Label != m.Label || was.Note != m.Note)
                    yield return Message(seq, m);
            }
        }
        var old = before.Nodes.ToDictionary(n => n.Id);
        static string Item(StructItem i) => i.Cells.Count > 0 ? string.Join(" | ", i.Cells) : i.Value.Length > 0 ? $"{i.Text}: {i.Value}" : i.Text;
        foreach (var n in after.Nodes)
        {
            if (!old.TryGetValue(n.Id, out var o))
            {
                if (n.State != "dim")
                {
                    var live = n.Items.Count(i => i.State != "gone");
                    yield return n.Sub.Length > 0 && n.Kind == "box" ? $"{n.Title}: {n.Sub}"
                        : n.Kind == "grid" ? $"{n.Title}: {live} row{(live == 1 ? "" : "s")}" : n.Title;
                }
                continue;
            }
            if (o.Sub != n.Sub && n.Sub.Length > 0) yield return $"{n.Title}: {n.Sub}";
            var items = o.Items.ToDictionary(i => i.Key);
            foreach (var i in n.Items)
            {
                if (!items.TryGetValue(i.Key, out var oi)) { if (i.State != "gone") yield return $"{n.Title}: {Item(i)}"; }
                else if (i.State == "gone" && oi.State != "gone") yield return $"{n.Title}: {(i.Cells.Count > 0 ? string.Join(" | ", i.Cells) : i.Text)} removed";
                else if (i.State == "gone") continue;
                else if (oi.Value != i.Value || oi.Text != i.Text || !oi.Cells.SequenceEqual(i.Cells)) yield return $"{n.Title}: {Item(i)} (updated)";
            }
        }
    }
}
