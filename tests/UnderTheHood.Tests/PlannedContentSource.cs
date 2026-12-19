using System.Text;
using System.Text.Json.Nodes;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>
/// Serves the real content, but marks every lesson of one module as planned (not yet written),
/// so tests of the "coming soon" states keep working once every real lesson is written.
/// </summary>
public sealed class PlannedContentSource(IContentSource inner, string plannedModuleId) : IContentSource
{
    public async Task<Stream?> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var stream = await inner.OpenAsync(relativePath, cancellationToken);
        if (stream is null || relativePath != ContentService.CoursePath)
        {
            return stream;
        }
        using var reader = new StreamReader(stream);
        var course = JsonNode.Parse(await reader.ReadToEndAsync(cancellationToken))!;
        foreach (var module in course["modules"]!.AsArray())
        {
            if ((string?)module!["id"] != plannedModuleId)
            {
                continue;
            }
            foreach (var lesson in module["lessons"]!.AsArray())
            {
                lesson!["available"] = false;
            }
        }
        return new MemoryStream(Encoding.UTF8.GetBytes(course.ToJsonString()));
    }
}
