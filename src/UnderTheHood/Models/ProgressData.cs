using System.Text.Json.Serialization;

namespace UnderTheHood.Models;

/// <summary>
/// Everything stored in localStorage for one learner. Fields this version doesn't know are skipped, so going back
/// to an older version of the site never throws a learner's progress away.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record ProgressData
{
    public int Version { get; set; } = 1;
    public Dictionary<string, LessonProgress> Lessons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Practice marks for interview drills, keyed by <c>lesson-id/drill-id</c>.</summary>
    public Dictionary<string, DrillMark> Drills { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Scenario results, keyed by scenario id.</summary>
    public Dictionary<string, ScenarioResult> Scenarios { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Today's practice session and the days that were finished.</summary>
    public DailyPlan Daily { get; set; } = new();
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record DrillMark
{
    /// <summary><see cref="Knew"/> or <see cref="Again"/>.</summary>
    public string Mark { get; set; } = "";
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Which of the schedule's gaps it is waiting out. Null in marks saved before there was a schedule.</summary>
    public int? Gap { get; set; }

    /// <summary>The gap that "Knew it" gives on the day of this review, so a mark can be changed that day without counting twice.</summary>
    public int? IfKnown { get; set; }

    public const string Knew = "knew";
    public const string Again = "again";
}

/// <summary>The practice items picked for one day.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record DailyPlan
{
    public DateOnly? Day { get; set; }

    /// <summary>Keys of the picked items, in the order they are asked.</summary>
    public List<string> Items { get; set; } = [];

    /// <summary>Days with a finished session, oldest first.</summary>
    public List<DateOnly> Finished { get; set; } = [];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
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
