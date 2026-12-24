using System.Text.Json;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>Where lesson JSON comes from: HTTP in the browser, the file system in tests.</summary>
public interface IContentSource
{
    Task<Stream?> OpenAsync(string relativePath, CancellationToken cancellationToken = default);
}

public sealed class HttpContentSource(HttpClient http) : IContentSource
{
    public async Task<Stream?> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync(relativePath, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }
        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }
}

public sealed class FileContentSource(string root) : IContentSource
{
    public Task<Stream?> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Stream? stream = File.Exists(path) ? File.OpenRead(path) : null;
        return Task.FromResult(stream);
    }
}

/// <summary>Loads and caches the course outline, lessons and glossary.</summary>
public sealed class ContentService(IContentSource source)
{
    public const string CoursePath = "content/course.json";
    public const string GlossaryPath = "content/glossary.json";
    public static string LessonPath(string id) => $"content/lessons/{id}.json";
    public const string ScenarioListPath = "content/scenarios.json";
    public static string ScenarioPath(string id) => $"content/scenarios/{id}.json";

    private Task<List<ScenarioInfo>>? _scenarioList;
    private readonly Dictionary<string, Task<Scenario?>> _scenarios = new(StringComparer.OrdinalIgnoreCase);

    public Task<List<ScenarioInfo>> GetScenarioListAsync() =>
        _scenarioList ??= ReadOrEmptyAsync(ScenarioListPath, ContentJsonContext.Default.ListScenarioInfo);

    public Task<Scenario?> GetScenarioAsync(string id)
    {
        if (!_scenarios.TryGetValue(id, out var task))
        {
            task = LoadScenarioAsync(id);
            _scenarios[id] = task;
        }
        return task;
    }

    private async Task<Scenario?> LoadScenarioAsync(string id)
    {
        var info = (await GetScenarioListAsync()).FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        return info is null ? null : await ReadAsync(ScenarioPath(info.Id), ContentJsonContext.Default.Scenario);
    }

    private async Task<List<ScenarioInfo>> ReadOrEmptyAsync(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<ScenarioInfo>> info) =>
        await ReadAsync(path, info) ?? [];

    private Task<Course>? _course;
    private Task<List<GlossaryTerm>>? _glossary;
    private readonly Dictionary<string, Task<Lesson?>> _lessons = new(StringComparer.OrdinalIgnoreCase);

    public Task<Course> GetCourseAsync() => _course ??= LoadCourseAsync();

    public Task<List<GlossaryTerm>> GetGlossaryAsync() => _glossary ??= LoadGlossaryAsync();

    public Task<Lesson?> GetLessonAsync(string id)
    {
        if (!_lessons.TryGetValue(id, out var task))
        {
            task = LoadLessonAsync(id);
            _lessons[id] = task;
        }
        return task;
    }

    public async Task<IReadOnlyList<Lesson>> GetAllAvailableLessonsAsync()
    {
        var course = await GetCourseAsync();
        var lessons = await Task.WhenAll(course.AllLessons.Where(l => l.Available).Select(l => GetLessonAsync(l.Id)));
        return lessons.OfType<Lesson>().ToList();
    }

    private async Task<Course> LoadCourseAsync() =>
        await ReadAsync(CoursePath, ContentJsonContext.Default.Course)
        ?? throw new InvalidOperationException("The course outline could not be loaded.");

    private async Task<List<GlossaryTerm>> LoadGlossaryAsync() =>
        await ReadAsync(GlossaryPath, ContentJsonContext.Default.ListGlossaryTerm) ?? [];

    private async Task<Lesson?> LoadLessonAsync(string id)
    {
        var course = await GetCourseAsync();
        var found = course.FindLesson(id);
        if (found is null || !found.Value.Lesson.Available)
        {
            return null;
        }
        // Use the canonical id from the outline so casing in the URL does not matter.
        return await ReadAsync(LessonPath(found.Value.Lesson.Id), ContentJsonContext.Default.Lesson);
    }

    private async Task<T?> ReadAsync<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        await using var stream = await source.OpenAsync(path);
        if (stream is null)
        {
            return default;
        }
        return await JsonSerializer.DeserializeAsync(stream, typeInfo);
    }
}
