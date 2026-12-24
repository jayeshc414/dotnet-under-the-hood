using UnderTheHood.Models;

namespace UnderTheHood.Services;

public sealed record SearchHit(
    string LessonId,
    string LessonTitle,
    string ModuleTitle,
    int? Step,
    string Where,
    string Snippet,
    int Score,
    bool IsScenario = false)
{
    public string Href => IsScenario ? HashRoute.ForScenario(LessonId)
        : Step is { } s ? HashRoute.ForLesson(LessonId, s) : HashRoute.ForRecap(LessonId);
}

/// <summary>Plain in-memory search over lesson titles, steps, wrap-ups, quizzes and the scenario list.</summary>
public sealed class SearchService(ContentService content)
{
    private List<Entry>? _index;

    private sealed record Entry(string LessonId, string LessonTitle, string ModuleTitle, int? Step, string Where, string Text, int Weight, bool IsScenario = false);

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, int max = 40)
    {
        var terms = Terms(query);
        if (terms.Length == 0)
        {
            return [];
        }

        var index = await GetIndexAsync();
        var best = new Dictionary<(string, int?), SearchHit>();

        foreach (var entry in index)
        {
            var score = 0;
            var all = true;
            foreach (var term in terms)
            {
                var at = entry.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    all = false;
                    break;
                }
                score += entry.Weight + (IsWordStart(entry.Text, at) ? 2 : 0);
            }
            if (!all)
            {
                continue;
            }

            var key = (entry.LessonId, entry.Step);
            if (!best.TryGetValue(key, out var existing) || existing.Score < score)
            {
                best[key] = new SearchHit(entry.LessonId, entry.LessonTitle, entry.ModuleTitle, entry.Step,
                    entry.Where, Snippet(entry.Text, terms[0]), score, entry.IsScenario);
            }
        }

        return best.Values
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.LessonTitle, StringComparer.Ordinal)
            .ThenBy(h => h.Step ?? int.MaxValue)
            .Take(max)
            .ToList();
    }

    public static string[] Terms(string? query) =>
        (query ?? "").Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 1 || char.IsLetterOrDigit(t[0]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static string Snippet(string text, string term, int radius = 70)
    {
        var at = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (at < 0 || text.Length <= radius * 2)
        {
            return text.Length <= radius * 2 ? text : text[..(radius * 2)].TrimEnd() + "…";
        }

        var start = Math.Max(0, at - radius);
        var end = Math.Min(text.Length, at + term.Length + radius);
        return (start > 0 ? "…" : "") + text[start..end].Trim() + (end < text.Length ? "…" : "");
    }

    private static bool IsWordStart(string text, int at) => at == 0 || !char.IsLetterOrDigit(text[at - 1]);

    private async Task<List<Entry>> GetIndexAsync()
    {
        if (_index is not null)
        {
            return _index;
        }

        var course = await content.GetCourseAsync();
        var lessons = await content.GetAllAvailableLessonsAsync();
        var index = new List<Entry>();

        foreach (var lesson in lessons)
        {
            var module = course.FindLesson(lesson.Id)?.Module.Title ?? "";
            void Add(int? step, string where, string text, int weight) =>
                index.Add(new Entry(lesson.Id, lesson.Title, module, step, where, InlineText.Plain(text), weight));

            Add(1, "Lesson", lesson.Title + " — " + lesson.Intro, 6);
            for (var i = 0; i < lesson.Steps.Count; i++)
            {
                var s = lesson.Steps[i];
                Add(i + 1, $"Step {i + 1}: {s.Title}", s.Title + " — " + s.Text, 3);
                if (s.Question is { } q)
                {
                    Add(i + 1, $"Step {i + 1} question", q.Prompt + " " + q.Explanation, 2);
                }
            }
            Add(null, "Interview answer", lesson.WrapUp.InterviewAnswer, 2);
            foreach (var trap in lesson.WrapUp.Traps)
            {
                Add(null, "Common trap", trap, 2);
            }
            foreach (var q in lesson.Quiz)
            {
                Add(null, "Quiz", q.Prompt + " " + q.Explanation, 1);
            }
        }

        foreach (var s in await content.GetScenarioListAsync())
        {
            index.Add(new Entry(s.Id, s.Title, "Scenario", null, s.Area, InlineText.Plain(s.Title + " — " + s.Summary), 6, IsScenario: true));
        }

        _index = index;
        return index;
    }
}
