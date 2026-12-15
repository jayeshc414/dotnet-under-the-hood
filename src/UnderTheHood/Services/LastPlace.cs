namespace UnderTheHood.Services;

/// <summary>The last lesson step the learner had open, kept in <c>localStorage("uth.last")</c>.</summary>
public static class LastPlace
{
    public const string Key = "uth.last";

    /// <summary>
    /// When the site is opened with no hash at all, returns the remembered lesson route to reopen, or null.
    /// An explicit "#/" (the Home link) always shows the home page.
    /// </summary>
    public static async ValueTask<string?> ToReopenAsync(string uri, IKeyValueStore store)
    {
        if (uri.Contains('#')) return null;
        var last = await store.GetAsync(Key);
        if (string.IsNullOrEmpty(last) || !last.StartsWith("#/", StringComparison.Ordinal)) return null;
        return HashRoute.Parse("https://x/" + last).Kind == RouteKind.Lesson ? last : null;
    }
}
