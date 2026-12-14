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
[JsonSerializable(typeof(List<GlossaryTerm>))]
[JsonSerializable(typeof(ProgressData))]
public sealed partial class ContentJsonContext : JsonSerializerContext;
