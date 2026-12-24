using System.Text.Json;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Reads and writes the learner's progress. Everything stays in the browser.</summary>
public sealed class ProgressService(IKeyValueStore store, TimeProvider? clock = null)
{
    public const string StorageKey = "uth.progress.v1";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private ProgressData? _data;

    public event Action? Changed;

    /// <summary>The learner's distance from UTC, and their calendar day.</summary>
    public TimeSpan Offset => _clock.GetLocalNow().Offset;
    public DateOnly Today => ReviewSchedule.DayOf(_clock.GetUtcNow(), Offset);

    public async Task<ProgressData> GetAsync()
    {
        if (_data is not null)
        {
            return _data;
        }

        var json = await store.GetAsync(StorageKey);
        _data = Deserialize(json);
        return _data;
    }

    public async Task<LessonProgress> GetLessonAsync(string lessonId)
    {
        var data = await GetAsync();
        return data.Lessons.TryGetValue(lessonId, out var p) ? p : new LessonProgress();
    }

    /// <summary>Records that the learner is on <paramref name="step"/> (1-based).</summary>
    public Task RecordStepAsync(string lessonId, int step) =>
        UpdateAsync(lessonId, p => p with { LastStep = step, MaxStep = Math.Max(p.MaxStep, step) });

    public Task RecordQuizAsync(string lessonId, int score, int total) =>
        UpdateAsync(lessonId, p => p with
        {
            Completed = true,
            QuizTotal = total,
            BestQuizScore = Math.Max(p.BestQuizScore, score),
        });

    public Task MarkCompletedAsync(string lessonId) =>
        UpdateAsync(lessonId, p => p with { Completed = true });

    public static string DrillKey(string lessonId, string drillId) => $"{lessonId}/{drillId}";

    /// <summary>The learner's mark for a drill: <see cref="DrillMark.Knew"/>, <see cref="DrillMark.Again"/>, or null.</summary>
    public async Task<string?> GetDrillMarkAsync(string lessonId, string drillId)
    {
        var data = await GetAsync();
        return data.Drills.TryGetValue(DrillKey(lessonId, drillId), out var m) ? m.Mark : null;
    }

    /// <summary>Saves how it went and returns the mark, which says when the item is due again.</summary>
    public async Task<DrillMark> MarkDrillAsync(string lessonId, string drillId, string mark)
    {
        if (mark is not (DrillMark.Knew or DrillMark.Again))
        {
            throw new ArgumentOutOfRangeException(nameof(mark), mark, "Use DrillMark.Knew or DrillMark.Again.");
        }
        var data = await GetAsync();
        var key = DrillKey(lessonId, drillId);
        var next = ReviewSchedule.Next(data.Drills.GetValueOrDefault(key), mark, _clock.GetUtcNow(), Offset);
        data.Drills[key] = next;
        await SaveAsync();
        return next;
    }

    /// <summary>Changes today's practice plan.</summary>
    public async Task UpdateDailyAsync(Func<DailyPlan, DailyPlan> update)
    {
        var data = await GetAsync();
        data.Daily = update(data.Daily);
        await SaveAsync();
    }

    public async Task ClearDrillMarkAsync(string lessonId, string drillId)
    {
        var data = await GetAsync();
        if (data.Drills.Remove(DrillKey(lessonId, drillId)))
        {
            await SaveAsync();
        }
    }

    public async Task<ScenarioResult?> GetScenarioAsync(string scenarioId)
    {
        var data = await GetAsync();
        return data.Scenarios.TryGetValue(scenarioId, out var r) ? r : null;
    }

    /// <summary>Records a finished scenario, keeping the best first-try score.</summary>
    public async Task RecordScenarioAsync(string scenarioId, int firstTryBest, int stages)
    {
        var data = await GetAsync();
        var old = data.Scenarios.TryGetValue(scenarioId, out var r) ? r.FirstTryBest : 0;
        data.Scenarios[scenarioId] = new ScenarioResult
        {
            FirstTryBest = Math.Max(old, firstTryBest), Stages = stages, CompletedAt = _clock.GetUtcNow(),
        };
        await SaveAsync();
    }

    public async Task ResetAsync()
    {
        _data = new ProgressData();
        await store.RemoveAsync(StorageKey);
        Changed?.Invoke();
    }

    public async Task<string> ExportAsync() =>
        JsonSerializer.Serialize(await GetAsync(), ContentJsonContext.Default.ProgressData);

    /// <summary>Replaces progress with an exported copy. Returns false if the text is not valid progress.</summary>
    public async Task<bool> ImportAsync(string json)
    {
        ProgressData? data;
        try
        {
            // Unknown fields are allowed, so any JSON object would do. An export always has its lessons.
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("lessons", out _))
                {
                    return false;
                }
            }
            data = JsonSerializer.Deserialize(json, ContentJsonContext.Default.ProgressData);
        }
        catch (JsonException)
        {
            return false;
        }
        if (data is null)
        {
            return false;
        }

        _data = Normalize(data);
        await SaveAsync();
        return true;
    }

    private async Task UpdateAsync(string lessonId, Func<LessonProgress, LessonProgress> update)
    {
        var data = await GetAsync();
        var current = data.Lessons.TryGetValue(lessonId, out var p) ? p : new LessonProgress();
        data.Lessons[lessonId] = update(current) with { UpdatedAt = _clock.GetUtcNow() };
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        await store.SetAsync(StorageKey, JsonSerializer.Serialize(_data!, ContentJsonContext.Default.ProgressData));
        Changed?.Invoke();
    }

    private static ProgressData Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ProgressData();
        }

        try
        {
            var data = JsonSerializer.Deserialize(json, ContentJsonContext.Default.ProgressData);
            return data is null ? new ProgressData() : Normalize(data);
        }
        catch (JsonException)
        {
            // Corrupt or foreign data: start fresh rather than break the site.
            return new ProgressData();
        }
    }

    private static ProgressData Normalize(ProgressData data) =>
        data with
        {
            Lessons = Clean(data.Lessons),
            Drills = Clean(data.Drills),
            Scenarios = Clean(data.Scenarios),
            Daily = new DailyPlan
            {
                Day = data.Daily?.Day, Items = [.. (data.Daily?.Items ?? []).OfType<string>()], Finished = [.. (data.Daily?.Finished ?? []).Distinct().Order()],
            },
        };

    /// <summary>Case-insensitive keys, and no empty entries from a file that was edited by hand.</summary>
    private static Dictionary<string, T> Clean<T>(Dictionary<string, T>? entries) where T : class
    {
        var clean = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entries ?? [])
        {
            if (value is not null) { clean[key] = value; }
        }
        return clean;
    }
}
