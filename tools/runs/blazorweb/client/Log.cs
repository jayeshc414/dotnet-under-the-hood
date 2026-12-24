using System.Collections.Concurrent;

namespace BlazorWeb.Client;

/// <summary>What the components of the page /depth write down. The page itself stays out of it, because showing the log would render again.</summary>
public static class Log
{
    private static readonly ConcurrentQueue<string> Lines = new();
    public static void Add(string line) => Lines.Enqueue(line);
    public static string[] Take() { var all = Lines.ToArray(); Lines.Clear(); return all; }
}

/// <summary>Lives as long as the server and tells everybody who asks about new prices.</summary>
public class Prices
{
    public event Action? Changed;
    public int Listeners => Changed?.GetInvocationList().Length ?? 0;
    public void Change() => Changed?.Invoke();
}
