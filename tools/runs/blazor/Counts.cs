using Microsoft.JSInterop;

namespace BlazorRuns;

/// <summary>Counts how often a component renders.</summary>
public static class Counts
{
    private static readonly Dictionary<string, int> Runs = [];

    public static void Add(string name) => Runs[name] = Runs.GetValueOrDefault(name) + 1;

    /// <summary>The counts since the last call.</summary>
    [JSInvokable]
    public static Dictionary<string, int> TakeCounts() { var all = new Dictionary<string, int>(Runs); Runs.Clear(); return all; }
}

public sealed record Order(string Id, string Customer, decimal Total);
public sealed record Line(string Id, string Name);
