namespace UnderTheHood.Models;

/// <summary>Everything stored in localStorage for one learner.</summary>
public sealed record ProgressData
{
    public int Version { get; set; } = 1;
    public Dictionary<string, LessonProgress> Lessons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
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
