using System.Text.Json.Serialization;

namespace UnderTheHood.Models;

/// <summary>One line of the scenario list in <c>content/scenarios.json</c>.</summary>
public sealed class ScenarioInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    /// <summary>Which part of the stack it exercises, e.g. "Real-time", "Data", "Performance".</summary>
    public string Area { get; set; } = "";
    /// <summary>mid or senior.</summary>
    public string Level { get; set; } = "mid";
    public int Minutes { get; set; } = 10;
    /// <summary>A name from <c>SimIcons</c>, drawn on the card and the page.</summary>
    public string Icon { get; set; } = "alert";
    /// <summary>The lessons it exercises: the same list as in the scenario's own file, so lesson pages can link here.</summary>
    public List<string> Lessons { get; set; } = [];
}

/// <summary>
/// A production incident to work through: evidence on screen, a decision at each stage, consequences for
/// every choice, then a debrief with the local run that the evidence came from.
/// </summary>
public sealed class Scenario
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The situation as the on-call engineer first hears it.</summary>
    public string Setup { get; set; } = "";
    public List<ScenarioStage> Stages { get; set; } = [];
    public string Debrief { get; set; } = "";
    /// <summary>Questions an interviewer asks after you tell this story, with short model answers.</summary>
    public List<ScenarioFollowUp> FollowUps { get; set; } = [];
    public ScenarioProof? Proof { get; set; }
    /// <summary>Lessons that teach what the scenario tests.</summary>
    public List<string> Lessons { get; set; } = [];
}

public sealed class ScenarioStage
{
    public string Title { get; set; } = "";
    public string Prompt { get; set; } = "";
    public List<Evidence> Evidence { get; set; } = [];
    public List<ScenarioChoice> Choices { get; set; } = [];
}

public sealed class ScenarioChoice
{
    public string Text { get; set; } = "";
    /// <summary>best, ok or bad. Each stage has exactly one best.</summary>
    public string Verdict { get; set; } = "bad";
    /// <summary>What happens if you do this, and why.</summary>
    public string Consequence { get; set; } = "";

    public static readonly HashSet<string> Verdicts = ["best", "ok", "bad"];
}

public sealed class ScenarioFollowUp
{
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

/// <summary>The local program the scenario's numbers come from, and what it printed.</summary>
public sealed class ScenarioProof
{
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
    public string Code { get; set; } = "";

    /// <summary>The language of <see cref="Code"/>, one of <see cref="Services.CodeHighlighter.Languages"/>.</summary>
    public string Lang { get; set; } = "csharp";
    public string Output { get; set; } = "";
    /// <summary>Where the full program is in the repository, when <see cref="Code"/> shows only the part that matters.</summary>
    public string Source { get; set; } = "";
}

/// <summary>One panel of evidence: a chart, log lines, a trace, a table, code or a short note.</summary>
public sealed class Evidence
{
    /// <summary>chart, log, trace, table, code or note.</summary>
    public string Kind { get; set; } = "note";
    public string Title { get; set; } = "";
    public string Caption { get; set; } = "";

    // chart: one y-axis, at most two series, x labels shared
    public List<string> X { get; set; } = [];
    public List<ChartSeries> Series { get; set; } = [];
    public string Unit { get; set; } = "";
    public List<ChartMark> Marks { get; set; } = [];

    // log
    public List<LogLine> Lines { get; set; } = [];

    // trace: spans in milliseconds from the start of the request
    public List<TraceSpan> Spans { get; set; } = [];

    // table
    public List<string> Columns { get; set; } = [];
    public List<List<string>> Rows { get; set; } = [];

    // code
    public string Code { get; set; } = "";
    /// <summary>One of <see cref="Services.CodeHighlighter.Languages"/>, or diff: its lines start with "+", "-" or a space.</summary>
    public string Lang { get; set; } = "csharp";

    // note
    public string Text { get; set; } = "";

    public static readonly HashSet<string> Kinds = ["chart", "log", "trace", "table", "code", "note"];
    public static readonly HashSet<string> Langs = [.. Services.CodeHighlighter.Languages, "diff"];
}

public sealed class ChartSeries
{
    public string Label { get; set; } = "";
    public List<double> Points { get; set; } = [];
}

/// <summary>A vertical marker on a chart, such as a deploy, at an index into X.</summary>
public sealed class ChartMark
{
    public int At { get; set; }
    public string Label { get; set; } = "";
}

public sealed class LogLine
{
    public string Time { get; set; } = "";
    /// <summary>info, warn or error.</summary>
    public string Level { get; set; } = "info";
    public string Text { get; set; } = "";

    public static readonly HashSet<string> Levels = ["info", "warn", "error"];
}

public sealed class TraceSpan
{
    public string Name { get; set; } = "";
    public double Start { get; set; }
    public double Ms { get; set; }
    public int Depth { get; set; }
    /// <summary>"" or slow: a slow span is drawn in the warning colour.</summary>
    public string Tone { get; set; } = "";
}

/// <summary>What the learner did in one scenario, kept in the browser.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record ScenarioResult
{
    /// <summary>Stages where the first pick was the best one.</summary>
    public int FirstTryBest { get; set; }
    public int Stages { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}
