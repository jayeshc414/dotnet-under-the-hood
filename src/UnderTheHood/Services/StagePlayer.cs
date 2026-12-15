namespace UnderTheHood.Services;

/// <summary>What changed between two scenes, in the order the stage animates it: exits, moves, enters.</summary>
public sealed record StageDiff(
    IReadOnlyList<string> Exits,
    IReadOnlyList<string> Moves,
    IReadOnlyList<string> Enters,
    IReadOnlyList<int> ChangedMetrics)
{
    public static readonly StageDiff None = new([], [], [], []);

    public bool IsEmpty => Exits.Count == 0 && Moves.Count == 0 && Enters.Count == 0 && ChangedMetrics.Count == 0;
}

/// <summary>Diffs scenes for the motion system in <c>wwwroot/js/stage.js</c>.</summary>
public static class StagePlayer
{
    /// <summary>
    /// Compares the scene before and after a step change. Enters are in z-order (areas, nodes, tags), then links,
    /// so links draw once both ends are in place. A link counts as shown only while both of its ends are shown.
    /// </summary>
    public static StageDiff Diff(SceneState? before, SceneState after)
    {
        var was = before is null ? new Dictionary<string, ElementState>() : Shown(before);
        var now = Shown(after);

        var exits = was.Keys.Where(id => !now.ContainsKey(id)).ToList();
        var moves = now.Where(kv => was.TryGetValue(kv.Key, out var old) && (old.X != kv.Value.X || old.Y != kv.Value.Y))
                       .Select(kv => kv.Key).ToList();
        var enters = Ordered(after).Where(e => now.ContainsKey(e.Element.Id) && !was.ContainsKey(e.Element.Id))
                                   .Select(e => e.Element.Id).ToList();

        var metrics = new List<int>();
        for (var i = 0; i < after.Metrics.Count; i++)
        {
            var old = before is not null && i < before.Metrics.Count ? before.Metrics[i] : null;
            if (old is null || old.Label != after.Metrics[i].Label || old.Value != after.Metrics[i].Value)
            {
                metrics.Add(i);
            }
        }
        // The very first scene of a lesson builds in, but its metric cards simply appear.
        if (before is null)
        {
            metrics.Clear();
        }
        return new StageDiff(exits, moves, enters, metrics);
    }

    private static IEnumerable<ElementState> Ordered(SceneState s) => s.Areas.Concat(s.Nodes).Concat(s.Tags).Concat(s.Links);

    private static Dictionary<string, ElementState> Shown(SceneState s)
    {
        var visible = Ordered(s).Where(e => e.Visible && e.Element.Kind != "arrow").Select(e => e.Element.Id).ToHashSet();
        return Ordered(s)
            .Where(e => e.Visible && (e.Element.Kind != "arrow" || (visible.Contains(e.Element.From) && visible.Contains(e.Element.To))))
            .ToDictionary(e => e.Element.Id);
    }
}
