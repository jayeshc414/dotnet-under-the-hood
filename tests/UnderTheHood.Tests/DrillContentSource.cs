using System.Text;
using System.Text.Json.Nodes;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>
/// Serves the real content, but gives one lesson three test drills, so the drill card and the
/// practice page can be tested whatever the real drill content says.
/// </summary>
public sealed class DrillContentSource(IContentSource inner, string lessonId) : IContentSource
{
    public static readonly string[] Ids = ["first", "second", "third"];

    public async Task<Stream?> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var stream = await inner.OpenAsync(relativePath, cancellationToken);
        if (stream is null)
        {
            return null;
        }
        if (relativePath == ContentService.CoursePath)
        {
            var course = await ReadAsync(stream, cancellationToken);
            foreach (var module in course["modules"]!.AsArray())
            {
                foreach (var lesson in module!["lessons"]!.AsArray())
                {
                    lesson!["drills"] = (string?)lesson["id"] == lessonId ? Ids.Length : 0;
                }
            }
            return Write(course);
        }
        if (relativePath == ContentService.LessonPath(lessonId))
        {
            var lesson = await ReadAsync(stream, cancellationToken);
            var drills = new JsonArray();
            foreach (var id in Ids)
            {
                drills.Add(new JsonObject
                {
                    ["id"] = id,
                    ["question"] = $"Question {id}?",
                    ["answer"] = $"Answer {id}.",
                    ["followUps"] = new JsonArray(
                        new JsonObject { ["question"] = $"Follow-up {id}?", ["answer"] = $"Follow-up answer {id}." },
                        new JsonObject { ["question"] = $"Second follow-up {id}?", ["answer"] = "Yes." }),
                    ["proof"] = $"Proof {id}: 42 ms (local).",
                    ["trap"] = $"Trap {id}.",
                });
            }
            lesson["drills"] = drills;
            return Write(lesson);
        }
        return stream;
    }

    private static async Task<JsonNode> ReadAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream);
        return JsonNode.Parse(await reader.ReadToEndAsync(ct))!;
    }

    private static MemoryStream Write(JsonNode node) => new(Encoding.UTF8.GetBytes(node.ToJsonString()));
}
