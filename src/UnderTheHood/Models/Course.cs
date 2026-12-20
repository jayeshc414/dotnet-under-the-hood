namespace UnderTheHood.Models;

/// <summary>The course outline: every module and the lessons planned for it.</summary>
public sealed record Course
{
    public string Title { get; set; } = "Under the Hood .NET";
    public List<ModuleInfo> Modules { get; set; } = [];

    public IEnumerable<LessonInfo> AllLessons => Modules.SelectMany(m => m.Lessons);

    public ModuleInfo? FindModule(string id) =>
        Modules.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public (ModuleInfo Module, LessonInfo Lesson)? FindLesson(string id)
    {
        foreach (var module in Modules)
        {
            var lesson = module.Lessons.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));
            if (lesson is not null)
            {
                return (module, lesson);
            }
        }
        return null;
    }

    /// <summary>The next available lesson after <paramref name="lessonId"/>, across module boundaries.</summary>
    public LessonInfo? NextAvailableLesson(string lessonId)
    {
        var available = AllLessons.Where(l => l.Available).ToList();
        var index = available.FindIndex(l => string.Equals(l.Id, lessonId, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < available.Count ? available[index + 1] : null;
    }
}

public sealed record ModuleInfo
{
    public string Id { get; set; } = "";
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Level { get; set; } = "Beginner";
    public List<LessonInfo> Lessons { get; set; } = [];

    public int AvailableCount => Lessons.Count(l => l.Available);
}

public sealed record LessonInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public int Minutes { get; set; } = 10;
    /// <summary>True when the lesson file exists; false for lessons planned for a later milestone.</summary>
    public bool Available { get; set; }
    /// <summary>Key subtopics the lesson covers, shown in the module's lesson list.</summary>
    public List<string> Topics { get; set; } = [];
    /// <summary>How many interview drills the lesson file holds, so the practice page loads only those lessons.</summary>
    public int Drills { get; set; }
}
