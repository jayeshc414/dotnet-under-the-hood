using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>The label of a marked moment in a chart, standing right of its line or before it.</summary>
public sealed record MarkLabel(double Line, int Row, bool Before, string Text)
{
    public const double Gap = 5;
    public double X => Before ? Line - Gap : Line + Gap;
}

/// <summary>Checks scenario files and lays out their charts and traces.</summary>
public static class ScenarioRules
{
    /// <summary>Everything wrong with a scenario, in words a content author can act on.</summary>
    public static List<string> Validate(Scenario s, ISet<string> lessonIds)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(s.Title)) errors.Add("no title");
        if (string.IsNullOrWhiteSpace(s.Setup)) errors.Add("no setup");
        if (string.IsNullOrWhiteSpace(s.Debrief)) errors.Add("no debrief");
        if (s.Stages.Count is < 2 or > 6) errors.Add($"{s.Stages.Count} stages; use 2 to 6");
        if (s.FollowUps.Count < 2) errors.Add("needs at least 2 follow-up questions");
        if (s.Proof is null || string.IsNullOrWhiteSpace(s.Proof.Code) || string.IsNullOrWhiteSpace(s.Proof.Output))
            errors.Add("needs a proof with the code and its output");
        foreach (var id in s.Lessons.Where(id => !lessonIds.Contains(id))) errors.Add($"links to unknown lesson '{id}'");

        for (var i = 0; i < s.Stages.Count; i++)
        {
            var st = s.Stages[i];
            var at = $"stage {i + 1}";
            if (string.IsNullOrWhiteSpace(st.Title) || string.IsNullOrWhiteSpace(st.Prompt)) errors.Add($"{at} needs a title and a prompt");
            if (st.Evidence.Count == 0) errors.Add($"{at} shows no evidence");
            if (st.Choices.Count is < 2 or > 5) errors.Add($"{at} has {st.Choices.Count} choices; use 2 to 5");
            if (st.Choices.Count(c => c.Verdict == "best") != 1) errors.Add($"{at} needs exactly one best choice");
            foreach (var c in st.Choices)
            {
                if (!ScenarioChoice.Verdicts.Contains(c.Verdict)) errors.Add($"{at}: unknown verdict '{c.Verdict}'");
                if (string.IsNullOrWhiteSpace(c.Text) || string.IsNullOrWhiteSpace(c.Consequence)) errors.Add($"{at}: every choice needs text and a consequence");
            }
            for (var e = 0; e < st.Evidence.Count; e++)
            {
                errors.AddRange(ValidateEvidence(st.Evidence[e]).Select(m => $"{at} evidence {e + 1}: {m}"));
            }
        }
        return errors;
    }

    public static IEnumerable<string> ValidateEvidence(Evidence ev)
    {
        if (!Evidence.Kinds.Contains(ev.Kind)) { yield return $"unknown kind '{ev.Kind}'"; yield break; }
        if (string.IsNullOrWhiteSpace(ev.Title)) yield return "no title";
        foreach (var plain in ev.Columns.Concat(ev.Lines.Select(l => l.Text)).Append(ev.Title).Where(t => t.Contains('`') || t.Contains("**"))) yield return $"titles, column heads and log lines are plain text: '{plain}'";
        switch (ev.Kind)
        {
            case "chart":
                if (ev.X.Count < 2) yield return "a chart needs at least 2 x values";
                if (ev.Series.Count is < 1 or > 2) yield return "a chart has 1 or 2 series";
                foreach (var se in ev.Series)
                {
                    if (se.Points.Count != ev.X.Count) yield return $"series '{se.Label}' has {se.Points.Count} points for {ev.X.Count} x values";
                    if (se.Points.Any(p => p < 0 || double.IsNaN(p))) yield return $"series '{se.Label}' has a negative value";
                }
                foreach (var m in ev.Marks.Where(m => m.At < 0 || m.At >= ev.X.Count)) yield return $"mark '{m.Label}' is off the chart";
                break;
            case "log":
                if (ev.Lines.Count == 0) yield return "a log needs lines";
                foreach (var l in ev.Lines.Where(l => !LogLine.Levels.Contains(l.Level))) yield return $"unknown log level '{l.Level}'";
                break;
            case "trace":
                if (ev.Spans.Count == 0) yield return "a trace needs spans";
                foreach (var sp in ev.Spans.Where(sp => sp.Ms <= 0 || sp.Start < 0)) yield return $"span '{sp.Name}' needs a positive length";
                foreach (var sp in ev.Spans.Where(sp => sp.Tone is not ("" or "slow"))) yield return $"span '{sp.Name}' has unknown tone '{sp.Tone}'";
                break;
            case "table":
                if (ev.Columns.Count == 0 || ev.Rows.Count == 0) yield return "a table needs columns and rows";
                foreach (var r in ev.Rows.Where(r => r.Count != ev.Columns.Count)) yield return $"row '{string.Join(",", r)}' has {r.Count} cells for {ev.Columns.Count} columns";
                break;
            case "code":
                if (string.IsNullOrWhiteSpace(ev.Code)) yield return "a code panel needs code";
                if (!Evidence.Langs.Contains(ev.Lang)) yield return $"unknown code language '{ev.Lang}'";
                if (ev.Lang == "diff" && ev.Code.Split('\n').Any(l => l.Length > 0 && l[0] is not ('+' or '-' or ' '))) yield return "every diff line starts with '+', '-' or a space";
                break;
            case "note":
                if (string.IsNullOrWhiteSpace(ev.Text)) yield return "a note needs text";
                break;
        }
    }

    /// <summary>A round top for a y-axis, at or above the largest value: 1, 1.2, 1.6, 2, 2.4, 3, 4, 5, 6 or 8 times a power of ten (each splits into 4 round ticks).</summary>
    public static double NiceMax(double max)
    {
        if (max <= 0) return 1;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (var f in new[] { 1, 1.2, 1.6, 2, 2.4, 3, 4, 5, 6, 8, 10 })
        {
            if (f * pow >= max) return f * pow;
        }
        return 10 * pow;
    }

    /// <summary>
    /// Places the labels of a chart's marked moments above the plot: to the right of the line, or to its left near the
    /// edge. Row 0 is closest to the plot. A line ends at its own label, so labels go to higher rows where they would
    /// touch each other or a line would run through them. All values are in the chart's own units.
    /// </summary>
    public static IReadOnlyList<MarkLabel> PlaceMarks(IReadOnlyList<(double X, string Text)> marks, double left, double right)
    {
        const double gap = MarkLabel.Gap, perLetter = 6.3;
        var spans = marks.Select(m =>
        {
            var width = m.Text.Length * perLetter;
            var before = m.X + gap + width > right && m.X - gap - width >= left;
            var from = before ? m.X - gap - width : m.X + gap;
            return (m.X, Before: before, From: from, To: from + width);
        }).ToList();
        var rows = Rows();
        return [.. marks.Select((m, i) => new MarkLabel(m.X, rows[i], spans[i].Before, m.Text))];

        // There are only a few marks, so try every arrangement, the lowest ones first.
        int[] Rows()
        {
            for (var height = 1; height <= marks.Count; height++)
            {
                for (var n = 0; n < Math.Pow(height, marks.Count); n++)
                {
                    var tried = marks.Select((_, i) => n / (int)Math.Pow(height, i) % height).ToArray();
                    if (IsClear(tried)) { return tried; }
                }
            }
            return [.. marks.Select((_, i) => marks.Count - 1 - i)];
        }

        bool IsClear(int[] row)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                for (var j = 0; j < spans.Count; j++)
                {
                    if (i == j) { continue; }
                    var touch = row[i] == row[j] && spans[i].From < spans[j].To + gap && spans[j].From < spans[i].To + gap;
                    var crossed = row[j] >= row[i] && spans[j].X > spans[i].From && spans[j].X < spans[i].To;
                    if (touch || crossed) { return false; }
                }
            }
            return true;
        }
    }

    /// <summary>Formats an axis or tooltip number: no decimals at 100 and above, at most two below, thousands grouped.</summary>
    public static string Format(double v) =>
        Math.Abs(v) >= 100 ? v.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture)
                           : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
