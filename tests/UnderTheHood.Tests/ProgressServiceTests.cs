using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class ProgressServiceTests
{
    [Fact]
    public async Task Starts_empty()
    {
        var progress = new ProgressService(new MemoryKeyValueStore());
        Assert.Empty((await progress.GetAsync()).Lessons);
        Assert.Equal(0, (await progress.GetLessonAsync("x")).MaxStep);
    }

    [Fact]
    public async Task Records_steps_and_keeps_the_maximum()
    {
        var store = new MemoryKeyValueStore();
        var progress = new ProgressService(store);
        await progress.RecordStepAsync("clr-basics", 4);
        await progress.RecordStepAsync("clr-basics", 2);

        var lesson = await progress.GetLessonAsync("CLR-BASICS");
        Assert.Equal(4, lesson.MaxStep);
        Assert.Equal(2, lesson.LastStep);
        Assert.NotNull(lesson.UpdatedAt);
        Assert.True(store.Items.ContainsKey(ProgressService.StorageKey));
    }

    [Fact]
    public async Task Persists_across_instances()
    {
        var store = new MemoryKeyValueStore();
        await new ProgressService(store).RecordQuizAsync("il-and-jit", 3, 4);

        var reloaded = await new ProgressService(store).GetLessonAsync("il-and-jit");
        Assert.True(reloaded.Completed);
        Assert.Equal(3, reloaded.BestQuizScore);
        Assert.Equal(4, reloaded.QuizTotal);
    }

    [Fact]
    public async Task Best_quiz_score_is_kept()
    {
        var progress = new ProgressService(new MemoryKeyValueStore());
        await progress.RecordQuizAsync("a", 4, 4);
        await progress.RecordQuizAsync("a", 1, 4);
        Assert.Equal(4, (await progress.GetLessonAsync("a")).BestQuizScore);
    }

    [Fact]
    public async Task Corrupt_storage_is_ignored()
    {
        var store = new MemoryKeyValueStore();
        store.Items[ProgressService.StorageKey] = "{not json";
        Assert.Empty((await new ProgressService(store).GetAsync()).Lessons);
    }

    [Fact]
    public async Task Reset_clears_everything_and_raises_changed()
    {
        var store = new MemoryKeyValueStore();
        var progress = new ProgressService(store);
        await progress.RecordStepAsync("a", 1);
        var raised = 0;
        progress.Changed += () => raised++;

        await progress.ResetAsync();

        Assert.Empty((await progress.GetAsync()).Lessons);
        Assert.False(store.Items.ContainsKey(ProgressService.StorageKey));
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task Export_then_import_round_trips()
    {
        var source = new ProgressService(new MemoryKeyValueStore());
        await source.RecordStepAsync("assemblies", 5);
        var json = await source.ExportAsync();

        var target = new ProgressService(new MemoryKeyValueStore());
        Assert.True(await target.ImportAsync(json));
        Assert.Equal(5, (await target.GetLessonAsync("Assemblies")).MaxStep);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("{\"unexpected\": 1}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task Import_rejects_bad_input(string json)
    {
        var progress = new ProgressService(new MemoryKeyValueStore());
        await progress.RecordStepAsync("keep", 2);
        Assert.False(await progress.ImportAsync(json));
        Assert.Equal(2, (await progress.GetLessonAsync("keep")).MaxStep);
    }

    [Fact]
    public async Task Fields_from_a_newer_version_do_not_lose_the_progress()
    {
        var store = new MemoryKeyValueStore();
        store.Items[ProgressService.StorageKey] = """
            {"version":1,"later":{"x":1},"lessons":{"clr-basics":{"maxStep":4,"completed":true,"later":2}},"drills":{"a/b":{"mark":"knew","later":3},"a/c":null},
             "daily":{"day":"2026-03-02","items":["a/b",null],"finished":["2026-03-02","2026-03-01","2026-03-02"]}}
            """;
        var data = await new ProgressService(store).GetAsync();
        Assert.True(data.Lessons["clr-basics"].Completed);
        Assert.Equal("a/b", Assert.Single(data.Drills).Key);
        Assert.Equal(["a/b"], data.Daily.Items);
        Assert.Equal([new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2)], data.Daily.Finished);
    }

    [Fact]
    public async Task Export_keeps_the_schedule_and_the_streak()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero));
        var source = new ProgressService(new MemoryKeyValueStore(), clock);
        var mark = await source.MarkDrillAsync("drills-runtime", "span", DrillMark.Knew);
        await source.UpdateDailyAsync(d => d with { Day = source.Today, Items = ["drills-runtime/span"], Finished = [source.Today] });

        var target = new ProgressService(new MemoryKeyValueStore(), clock);
        Assert.True(await target.ImportAsync(await source.ExportAsync()));
        var data = await target.GetAsync();
        Assert.Equal(mark, data.Drills["drills-runtime/span"]);
        Assert.Equal(new DateOnly(2026, 3, 2), data.Daily.Day);
        Assert.Equal([new DateOnly(2026, 3, 2)], data.Daily.Finished);
    }

    [Fact]
    public async Task Drill_marks_persist_and_can_change()
    {
        var store = new MemoryKeyValueStore();
        var progress = new ProgressService(store);
        Assert.Null(await progress.GetDrillMarkAsync("drills-runtime", "gc-modes"));

        await progress.MarkDrillAsync("drills-runtime", "gc-modes", DrillMark.Again);
        await progress.MarkDrillAsync("drills-runtime", "span", DrillMark.Knew);
        await progress.MarkDrillAsync("drills-runtime", "span", DrillMark.Again);

        var reloaded = new ProgressService(store);
        Assert.Equal(DrillMark.Again, await reloaded.GetDrillMarkAsync("DRILLS-RUNTIME", "gc-modes"));
        Assert.Equal(DrillMark.Again, await reloaded.GetDrillMarkAsync("drills-runtime", "span"));
        Assert.NotNull((await reloaded.GetAsync()).Drills["drills-runtime/span"].UpdatedAt);

        await reloaded.ClearDrillMarkAsync("drills-runtime", "span");
        Assert.Null(await new ProgressService(store).GetDrillMarkAsync("drills-runtime", "span"));
    }

    [Fact]
    public async Task Drill_marks_reject_unknown_values()
    {
        var progress = new ProgressService(new MemoryKeyValueStore());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => progress.MarkDrillAsync("a", "b", "maybe"));
    }

    [Fact]
    public async Task Old_progress_without_drills_still_loads()
    {
        var store = new MemoryKeyValueStore();
        await store.SetAsync(ProgressService.StorageKey, """{"version":1,"lessons":{"clr-basics":{"maxStep":3}}}""");
        var progress = new ProgressService(store);
        Assert.Equal(3, (await progress.GetLessonAsync("clr-basics")).MaxStep);
        Assert.Empty((await progress.GetAsync()).Drills);
        await progress.MarkDrillAsync("clr-basics", "x", DrillMark.Knew);
        Assert.Equal(DrillMark.Knew, await progress.GetDrillMarkAsync("clr-basics", "x"));
    }
}
