using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>Finds the real site content on disk so tests run against the JSON that ships.</summary>
public static class TestContent
{
    private static readonly Lazy<string> Root = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "UnderTheHood.sln")))
        {
            dir = dir.Parent;
        }
        if (dir is null)
        {
            throw new InvalidOperationException("Could not find the repository root (UnderTheHood.sln).");
        }
        return Path.Combine(dir.FullName, "src", "UnderTheHood", "wwwroot");
    });

    public static string WwwRoot => Root.Value;

    /// <summary>The folder that holds src, tests and tools.</summary>
    public static string RepoRoot => Path.GetFullPath(Path.Combine(WwwRoot, "..", "..", ".."));

    public static string LessonsDir => Path.Combine(WwwRoot, "content", "lessons");

    public static ContentService CreateService() => new(new FileContentSource(WwwRoot));
}
