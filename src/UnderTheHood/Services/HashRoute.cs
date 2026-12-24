namespace UnderTheHood.Services;

public enum RouteKind
{
    Home,
    Module,
    Lesson,
    Progress,
    Glossary,
    Search,
    About,
    Practice,
    Daily,
    Scenarios,
    Scenario,
    NotFound,
}

/// <summary>
/// A parsed hash route. Routes look like <c>#/</c>, <c>#/module/platform</c>,
/// <c>#/clr-basics/3</c>, <c>#/clr-basics/recap</c>, <c>#/search?q=jit</c>.
/// Hash routing keeps the site a single static page, which suits GitHub Pages.
/// </summary>
public sealed record HashRoute(RouteKind Kind, string Id = "", int Step = 1, bool Recap = false, string Query = "")
{
    public const string RecapSegment = "recap";
    public const string TodaySegment = "today";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "module", "progress", "glossary", "search", "about", "practice", "scenarios", "scenario",
    };

    public static bool IsReserved(string segment) => Reserved.Contains(segment);

    public static HashRoute Parse(string? uri)
    {
        var fragment = ExtractFragment(uri);
        var query = "";
        var q = fragment.IndexOf('?');
        if (q >= 0)
        {
            query = fragment[(q + 1)..];
            fragment = fragment[..q];
        }

        var parts = fragment.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString)
            .ToArray();

        if (parts.Length == 0)
        {
            return new HashRoute(RouteKind.Home);
        }

        var head = parts[0].ToLowerInvariant();
        switch (head)
        {
            case "module":
                return parts.Length == 2 ? new HashRoute(RouteKind.Module, parts[1]) : NotFound;
            case "progress":
                return parts.Length == 1 ? new HashRoute(RouteKind.Progress) : NotFound;
            case "glossary":
                return parts.Length == 1 ? new HashRoute(RouteKind.Glossary, Query: QueryValue(query, "q")) : NotFound;
            case "search":
                return parts.Length == 1 ? new HashRoute(RouteKind.Search, Query: QueryValue(query, "q")) : NotFound;
            case "about":
                return parts.Length == 1 ? new HashRoute(RouteKind.About) : NotFound;
            case "practice":
                return parts.Length == 1 ? new HashRoute(RouteKind.Practice)
                    : parts.Length == 2 && parts[1].Equals(TodaySegment, StringComparison.OrdinalIgnoreCase) ? new HashRoute(RouteKind.Daily)
                    : NotFound;
            case "scenarios":
                return parts.Length == 1 ? new HashRoute(RouteKind.Scenarios) : NotFound;
            case "scenario":
                return parts.Length == 2 ? new HashRoute(RouteKind.Scenario, parts[1]) : NotFound;
        }

        if (parts.Length == 1)
        {
            return new HashRoute(RouteKind.Lesson, parts[0], 1);
        }

        if (parts.Length == 2)
        {
            if (string.Equals(parts[1], RecapSegment, StringComparison.OrdinalIgnoreCase))
            {
                return new HashRoute(RouteKind.Lesson, parts[0], Recap: true);
            }

            if (int.TryParse(parts[1], out var step) && step >= 1)
            {
                return new HashRoute(RouteKind.Lesson, parts[0], step);
            }
        }

        return NotFound;
    }

    public static readonly HashRoute NotFound = new(RouteKind.NotFound);

    public static string Home() => "#/";
    public static string ForPractice() => "#/practice";
    public static string ForDaily() => "#/practice/" + TodaySegment;
    public static string ForScenarios() => "#/scenarios";
    public static string ForScenario(string id) => $"#/scenario/{Uri.EscapeDataString(id)}";
    public static string ForModule(string id) => $"#/module/{Uri.EscapeDataString(id)}";
    public static string ForLesson(string id, int step = 1) => $"#/{Uri.EscapeDataString(id)}/{step}";
    public static string ForRecap(string id) => $"#/{Uri.EscapeDataString(id)}/{RecapSegment}";
    public static string ForSearch(string query) =>
        string.IsNullOrWhiteSpace(query) ? "#/search" : $"#/search?q={Uri.EscapeDataString(query)}";

    private static string ExtractFragment(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return "";
        }

        var hash = uri.IndexOf('#');
        if (hash < 0)
        {
            return "";
        }

        var fragment = uri[(hash + 1)..];
        return fragment.StartsWith('/') ? fragment[1..] : fragment;
    }

    private static string QueryValue(string query, string key)
    {
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var k = eq >= 0 ? pair[..eq] : pair;
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                var value = eq >= 0 ? pair[(eq + 1)..] : "";
                return Uri.UnescapeDataString(value.Replace('+', ' '));
            }
        }
        return "";
    }
}
