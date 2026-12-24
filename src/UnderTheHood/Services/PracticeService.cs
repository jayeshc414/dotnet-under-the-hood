using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Something to answer out loud: an interview drill, or a finished scenario told as a story.</summary>
/// <param name="Group">The lesson id, or <see cref="PracticeService.StoryGroup"/>.</param>
/// <param name="From">The lesson or scenario title, shown above the question.</param>
public sealed record PracticeItem(string Group, string From, string FromHref, Drill Drill)
{
    public string Key => ProgressService.DrillKey(Group, Drill.Id);
    public bool IsStory => Group == PracticeService.StoryGroup;
}

/// <summary>Today's session.</summary>
/// <param name="Marks">What was marked today, by item key.</param>
/// <param name="Streak">Days in a row with a finished session.</param>
/// <param name="HasMore">There are questions that aren't in today's session.</param>
public sealed record DailySession(
    DateOnly Day, IReadOnlyList<PracticeItem> Items, IReadOnlyDictionary<string, DrillMark> Marks, int Streak, IReadOnlyList<DateOnly> Finished, bool HasMore)
{
    public int Done => Items.Count(i => Marks.ContainsKey(i.Key));
    public bool IsFinished => Items.Count > 0 && Done == Items.Count;
}

/// <summary>Picks a handful of items for each day: what is due first, then something new.</summary>
public sealed class PracticeService(ContentService content, ProgressService progress)
{
    public const string StoryGroup = "scenario";
    public const int PerDay = 5;

    /// <summary>A story takes longer than a drill, so a session has at most this many.</summary>
    public const int StoriesPerDay = 2;

    private const int KeepFinishedDays = 400;

    /// <summary>Every drill, and a story for each scenario the learner has finished. New drills are mixed across topics.</summary>
    public async Task<IReadOnlyList<PracticeItem>> GetItemsAsync()
    {
        var course = await content.GetCourseAsync();
        var data = await progress.GetAsync();
        var lessons = await Task.WhenAll(course.AllLessons.Where(l => l.Available && l.Drills > 0).Select(l => content.GetLessonAsync(l.Id)));
        var drills = lessons.OfType<Lesson>()
            .SelectMany((lesson, l) => lesson.Drills.Select((drill, d) => (l, d, Item: new PracticeItem(lesson.Id, lesson.Title, HashRoute.ForRecap(lesson.Id), drill))))
            .OrderBy(x => x.d).ThenBy(x => x.l).Select(x => x.Item);

        var finished = (await content.GetScenarioListAsync()).Where(s => data.Scenarios.ContainsKey(s.Id));
        var scenarios = await Task.WhenAll(finished.Select(s => content.GetScenarioAsync(s.Id)));
        return [.. drills, .. scenarios.OfType<Scenario>().Select(Story)];
    }

    /// <summary>The scenario as an interview question: "tell me about an incident".</summary>
    public static PracticeItem Story(Scenario s) => new(StoryGroup, s.Title, HashRoute.ForScenario(s.Id), new Drill
    {
        Id = s.Id,
        Question = $"Tell the incident \"{s.Title}\" as a two-minute story: what you saw, how you found the cause, and what you changed.",
        Answer = s.Debrief,
        FollowUps = [.. s.FollowUps.Select(f => new FollowUp { Question = f.Question, Answer = f.Answer })],
    });

    /// <summary>The day an item is due, or null if it was never tried. A finished scenario is due the day after.</summary>
    public DateOnly? DueDay(PracticeItem item, ProgressData data)
    {
        if (data.Drills.TryGetValue(item.Key, out var mark))
        {
            return ReviewSchedule.Due(mark, progress.Offset);
        }
        return item.IsStory && data.Scenarios.TryGetValue(item.Drill.Id, out var result) && result.CompletedAt is { } at
            ? ReviewSchedule.DayOf(at, progress.Offset).AddDays(1)
            : null;
    }

    /// <summary>Today's session. The first call of a day picks the items; they stay the same until midnight.</summary>
    public async Task<DailySession> GetTodayAsync()
    {
        var items = await GetItemsAsync();
        var data = await progress.GetAsync();
        var today = progress.Today;
        if (data.Daily.Day != today || !Known(items, data.Daily).Any())
        {
            var picked = Pick(items, data, today, [], PerDay);
            await progress.UpdateDailyAsync(d => d with { Day = today, Items = picked });
        }
        return await FinishAsync(items, today);
    }

    /// <summary>Another handful for a learner who isn't tired yet.</summary>
    public async Task<DailySession> AddMoreAsync()
    {
        var items = await GetItemsAsync();
        var data = await progress.GetAsync();
        var more = Pick(items, data, progress.Today, data.Daily.Items, PerDay);
        await progress.UpdateDailyAsync(d => d with { Items = [.. d.Items, .. more] });
        return await FinishAsync(items, progress.Today);
    }

    /// <summary>How far today's session is, without loading any content: for the home page.</summary>
    public async Task<(int Done, int Total, int Streak, IReadOnlyList<DateOnly> Finished)> PeekAsync()
    {
        var data = await progress.GetAsync();
        var today = progress.Today;
        var plan = data.Daily.Day == today ? data.Daily.Items : [];
        var marks = MarkedToday(data, today);
        return (plan.Count(marks.ContainsKey), plan.Count > 0 ? plan.Count : PerDay, Streak(data.Daily.Finished, today), data.Daily.Finished);
    }

    /// <summary>Days in a row with a finished session. Today counts once it's finished, and doesn't break the streak before that.</summary>
    public static int Streak(IReadOnlyCollection<DateOnly> finished, DateOnly today)
    {
        var day = finished.Contains(today) ? today : today.AddDays(-1);
        var count = 0;
        while (finished.Contains(day)) { count++; day = day.AddDays(-1); }
        return count;
    }

    private async Task<DailySession> FinishAsync(IReadOnlyList<PracticeItem> items, DateOnly today)
    {
        var data = await progress.GetAsync();
        var picked = Known(items, data.Daily).ToList();
        var session = new DailySession(today, picked, MarkedToday(data, today), 0, [], HasMore: picked.Count < items.Count);
        if (session.IsFinished && !data.Daily.Finished.Contains(today))
        {
            await progress.UpdateDailyAsync(d => d with { Finished = [.. d.Finished.TakeLast(KeepFinishedDays - 1), today] });
            data = await progress.GetAsync();
        }
        return session with { Streak = Streak(data.Daily.Finished, today), Finished = data.Daily.Finished };
    }

    /// <summary>The planned items that still exist: content can change between two visits.</summary>
    private static IEnumerable<PracticeItem> Known(IReadOnlyList<PracticeItem> items, DailyPlan plan)
    {
        var byKey = items.ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);
        return plan.Items.Select(k => byKey.GetValueOrDefault(k)).OfType<PracticeItem>();
    }

    private Dictionary<string, DrillMark> MarkedToday(ProgressData data, DateOnly today) =>
        data.Drills.Where(m => m.Value.UpdatedAt is { } at && ReviewSchedule.DayOf(at, progress.Offset) == today)
            .ToDictionary(m => m.Key, m => m.Value, StringComparer.OrdinalIgnoreCase);

    // Due items first, the longest overdue at the top; then new ones; then whatever comes due next, so there's always something to do.
    private List<string> Pick(IReadOnlyList<PracticeItem> items, ProgressData data, DateOnly today, IReadOnlyCollection<string> taken, int count)
    {
        var ranked = items.Where(i => !taken.Contains(i.Key, StringComparer.OrdinalIgnoreCase))
            .Select((item, order) => (item, order, due: DueDay(item, data)))
            .OrderBy(x => x.due is null ? 1 : x.due <= today ? 0 : 2).ThenBy(x => x.due).ThenBy(x => x.order);
        var picked = new List<string>();
        var stories = 0;
        foreach (var (item, _, _) in ranked)
        {
            if (picked.Count == count) { break; }
            if (item.IsStory && ++stories > StoriesPerDay) { continue; }
            picked.Add(item.Key);
        }
        return picked;
    }
}
