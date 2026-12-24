namespace UnderTheHood.Models;

/// <summary>A full lesson: animated steps over one diagram, then the wrap-up.</summary>
public sealed record Lesson
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Intro { get; set; } = "";

    /// <summary>An optional real-world puzzle shown on the first step, with its answer behind a disclosure.</summary>
    public CaseStudy? CaseStudy { get; set; }
    public Diagram Diagram { get; set; } = new();

    /// <summary>A concept-specific scene drawn instead of <see cref="Diagram"/>, or null.</summary>
    public SceneSpec? Scene { get; set; }
    public List<LessonStep> Steps { get; set; } = [];
    public WrapUp WrapUp { get; set; } = new();
    public List<Question> Quiz { get; set; } = [];

    /// <summary>Spoken-answer interview drills for practice mode. Empty for most lessons.</summary>
    public List<Drill> Drills { get; set; } = [];
}

/// <summary>
/// One interview question to practise out loud: the answer stays hidden until the learner asks for it,
/// then they mark whether they knew it.
/// </summary>
public sealed record Drill
{
    /// <summary>Unique within the lesson, kebab-case. Progress is stored under lesson id + drill id.</summary>
    public string Id { get; set; } = "";
    public string Question { get; set; } = "";

    /// <summary>A short answer you could say in about 30 seconds.</summary>
    public string Answer { get; set; } = "";

    /// <summary>What the interviewer asks next.</summary>
    public List<FollowUp> FollowUps { get; set; } = [];

    /// <summary>Evidence from a run, with numbers, or empty.</summary>
    public string Proof { get; set; } = "";

    /// <summary>The answer that sounds less senior than you are.</summary>
    public string Trap { get; set; } = "";
}

public sealed record FollowUp
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

public sealed record LessonStep
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>"setup", "insight" or "recap". Empty: setup for the first step, recap for the last, insight otherwise.</summary>
    public string Kind { get; set; } = "";

    /// <summary>One sentence worth remembering from this step, shown as a "Key idea" callout.</summary>
    public string KeyIdea { get; set; } = "";

    /// <summary>Elements that become visible from this step on.</summary>
    public List<string> Show { get; set; } = [];

    /// <summary>Elements that are hidden from this step on.</summary>
    public List<string> Hide { get; set; } = [];

    /// <summary>Elements drawn with emphasis during this step only.</summary>
    public List<string> Focus { get; set; } = [];

    /// <summary>Arrows that carry an animated packet during this step only.</summary>
    public List<string> Flow { get; set; } = [];

    /// <summary>Position or appearance changes that stick from this step on.</summary>
    public List<ElementChange> Change { get; set; } = [];

    public Question? Question { get; set; }

    /// <summary>Two or three readouts shown on the stage from this step on (until a later step sets new ones).</summary>
    public List<StageMetric> Metrics { get; set; } = [];

    /// <summary>The scene's state at this step, when the lesson has a <see cref="Lesson.Scene"/>.</summary>
    public SceneFrame? Scene { get; set; }

    /// <summary>A playable simulation shown on the stage for this step, in place of the diagram or scene.</summary>
    public SimSpec? Sim { get; set; }
}

/// <summary>A small card on the diagram stage, such as "Heap allocations: 1".</summary>
public sealed record StageMetric
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>"risk", "ok", "warn", or empty for a neutral card.</summary>
    public string Tone { get; set; } = "";

    /// <summary>An <c>Icon</c> name, or empty.</summary>
    public string Icon { get; set; } = "";

    public static readonly IReadOnlySet<string> Tones =
        new HashSet<string>(StringComparer.Ordinal) { "", "risk", "ok", "warn" };

    public static readonly IReadOnlySet<string> StepKinds =
        new HashSet<string>(StringComparer.Ordinal) { "", "setup", "insight", "recap" };
}

/// <summary>Changes one element: move it, relabel it or change its colour.</summary>
public sealed record ElementChange
{
    public string Id { get; set; } = "";
    public double? X { get; set; }
    public double? Y { get; set; }
    public string? Label { get; set; }
    public string? Sub { get; set; }
    public string? Tone { get; set; }
}

public sealed record CaseStudy
{
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

public sealed record Question
{
    public string Prompt { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public int Answer { get; set; }
    public string Explanation { get; set; } = "";
}

public sealed record WrapUp
{
    /// <summary>How to answer this topic in an interview, in a few sentences.</summary>
    public string InterviewAnswer { get; set; } = "";
    public string Code { get; set; } = "";
    public string CodeCaption { get; set; } = "";

    /// <summary>The language of <see cref="Code"/>, one of <see cref="Services.CodeHighlighter.Languages"/>.</summary>
    public string CodeLang { get; set; } = "csharp";
    public List<string> Traps { get; set; } = [];

    /// <summary>
    /// True when <see cref="Code"/> is a complete C# program that compiles against the base class library alone.
    /// Set to false for other languages and for samples that need NuGet packages or ASP.NET Core; the tests then skip compiling them.
    /// </summary>
    public bool CodeStandalone { get; set; } = true;
}
