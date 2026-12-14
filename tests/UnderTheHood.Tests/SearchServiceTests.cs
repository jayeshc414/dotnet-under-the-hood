using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class SearchServiceTests
{
    private readonly SearchService _search = new(TestContent.CreateService());

    [Fact]
    public async Task Finds_a_step_and_links_to_it()
    {
        var hits = await _search.SearchAsync("on-stack replacement");
        Assert.Contains(hits, h => h.LessonId == "il-and-jit" && h.Step == 7 && h.Href == "#/il-and-jit/7");
    }

    [Fact]
    public async Task All_terms_must_match()
    {
        Assert.NotEmpty(await _search.SearchAsync("hostfxr runtimeconfig"));
        Assert.Empty(await _search.SearchAsync("hostfxr zebra"));
    }

    [Fact]
    public async Task Is_case_insensitive()
    {
        var lower = await _search.SearchAsync("appdomain");
        var upper = await _search.SearchAsync("APPDOMAIN");
        Assert.NotEmpty(lower);
        Assert.Equal(lower.Select(h => h.Href), upper.Select(h => h.Href));
    }

    [Fact]
    public async Task Blank_query_returns_nothing() => Assert.Empty(await _search.SearchAsync("   "));

    [Fact]
    public async Task Wrap_up_hits_link_to_the_recap()
    {
        var hits = await _search.SearchAsync("cannot cast");
        Assert.Contains(hits, h => h.Step is null && h.Href == "#/assemblies/recap");
    }

    [Fact]
    public void Snippet_centres_on_the_term()
    {
        var text = new string('a', 200) + " needle " + new string('b', 200);
        var snippet = SearchService.Snippet(text, "needle", radius: 20);
        Assert.Contains("needle", snippet);
        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
    }

    [Fact]
    public void Terms_are_split_and_deduplicated() =>
        Assert.Equal(["jit", "tier"], SearchService.Terms(" jit, JIT  tier "));
}
