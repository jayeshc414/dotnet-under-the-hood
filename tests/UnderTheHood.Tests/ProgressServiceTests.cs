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
    public async Task Import_rejects_bad_input(string json)
    {
        var progress = new ProgressService(new MemoryKeyValueStore());
        await progress.RecordStepAsync("keep", 2);
        Assert.False(await progress.ImportAsync(json));
        Assert.Equal(2, (await progress.GetLessonAsync("keep")).MaxStep);
    }
}
