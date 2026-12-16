using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Derived text for the step panel: the step's kind, its short title, and what changed on the stage.</summary>
public static class StepPanel
{
    public static string KindOf(Lesson lesson, int step)
    {
        var explicitKind = lesson.Steps[step - 1].Kind;
        if (!string.IsNullOrEmpty(explicitKind)) return explicitKind;
        if (step == 1) return "setup";
        return step == lesson.Steps.Count ? "recap" : "insight";
    }

    /// <summary>A step title cut to about <paramref name="max"/> characters at a word boundary, for "Next: …".</summary>
    public static string ShortTitle(string title, int max = 28)
    {
        var plain = InlineText.Plain(title).Trim();
        if (plain.Length <= max) return plain;
        var cut = plain.LastIndexOf(' ', max);
        return (cut > 10 ? plain[..cut] : plain[..max]).TrimEnd(',', ':', ';', '.') + "…";
    }

    /// <summary>
    /// What the step added or changed on the stage, from the diff between the previous step's scene and this one:
    /// new parts (named by their labels), then parts that were relabelled or recoloured. At most five lines.
    /// </summary>
    public static IReadOnlyList<string> WhatChanged(Lesson lesson, int step)
    {
        if (lesson.Scene is { } scene)
        {
            var prev = step > 1 ? SceneEngine.FrameAt(lesson, step - 1) : new SceneFrame();
            var now = SceneEngine.FrameAt(lesson, step);
            return scene.Type switch
            {
                "memory" => SceneEngine.MemoryChanges(prev, now).Distinct().Take(5).ToList(),
                "structure" => SceneEngine.StructureChanges(prev, now).Distinct().Take(5).ToList(),
                _ => [],
            };
        }
        var before = DiagramEngine.FrameAt(lesson, step - 1);
        var after = DiagramEngine.FrameAt(lesson, step);
        var diff = StagePlayer.Diff(SceneState.Build(lesson, before, step - 1), SceneState.Build(lesson, after, step));
        var lines = new List<string>();
        foreach (var id in diff.Enters)
        {
            var el = after[id]!;
            if (el.Element.Kind == "arrow" && string.IsNullOrWhiteSpace(el.Label)) continue;
            var label = Clean(el.Label);
            if (label.Length > 0) lines.Add(el.Element.Kind == "arrow" ? $"Link: {label}" : label);
        }
        foreach (var el in after.Elements.Where(e => e.Visible && e.Element.Kind != "arrow"))
        {
            var old = before[el.Element.Id];
            if (old is { Visible: true } && (old.Label != el.Label || old.Sub != el.Sub || old.Tone != el.Tone))
            {
                lines.Add($"{Clean(el.Label)} (updated)");
            }
        }
        return lines.Distinct().Take(5).ToList();
    }

    private static string Clean(string s) => s.Replace('\n', ' ').Trim();
}
