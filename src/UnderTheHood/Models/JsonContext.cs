using System.Text.Json.Serialization;

namespace UnderTheHood.Models;

/// <summary>Source-generated JSON metadata, so content loads without reflection and survives trimming.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(Course))]
[JsonSerializable(typeof(Lesson))]
[JsonSerializable(typeof(Scenario))]
[JsonSerializable(typeof(List<ScenarioInfo>))]
[JsonSerializable(typeof(List<GlossaryTerm>))]
[JsonSerializable(typeof(ProgressData))]
[JsonSerializable(typeof(StagePlay))]
public sealed partial class ContentJsonContext : JsonSerializerContext;

/// <summary>What <c>stage.js</c> plays for one step change, sent as JSON text so it needs no reflection.</summary>
public sealed record StagePlay(
    IReadOnlyList<string> Exits,
    IReadOnlyList<string> Moves,
    IReadOnlyList<string> Enters,
    IReadOnlyList<StagePlayMetric> Metrics);

public sealed record StagePlayMetric(int Index, string Value);
