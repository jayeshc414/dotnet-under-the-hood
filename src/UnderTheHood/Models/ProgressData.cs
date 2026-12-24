namespace UnderTheHood.Models;

/// <summary>Everything stored in localStorage for one learner.</summary>
public sealed record ProgressData
{
    public int Version { get; set; } = 1;
    public Dictionary<string, LessonProgress> Lessons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Practice marks for interview drills, keyed by <c>lesson-id/drill-id</c>.</summary>
    public Dictionary<string, DrillMark> Drills { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scenario results, keyed by scenario id.</summary>
    public Dictionary<string, ScenarioResult> Scenarios { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record DrillMark
{
    /// <summary><see cref="Knew"/> or <see cref="Again"/>.</summary>
    public string Mark { get; set; } = "";
    public DateTimeOffset? UpdatedAt { get; set; }

    public const string Knew = "knew";
    public const string Again = "again";
}

public sealed record LessonProgress
{
    /// <summary>Furthest step reached, 1-based.</summary>
    public int MaxStep { get; set; }
    public int LastStep { get; set; }
    public bool Completed { get; set; }
    public int BestQuizScore { get; set; }
    public int QuizTotal { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
