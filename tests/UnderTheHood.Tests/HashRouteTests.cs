using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class HashRouteTests
{
    [Theory]
    [InlineData("https://x.test/")]
    [InlineData("https://x.test/#")]
    [InlineData("https://x.test/#/")]
    [InlineData(null)]
    public void Empty_hash_is_home(string? uri) =>
        Assert.Equal(RouteKind.Home, HashRoute.Parse(uri).Kind);

    [Fact]
    public void Lesson_step_is_parsed()
    {
        var route = HashRoute.Parse("https://x.test/repo/#/clr-basics/3");
        Assert.Equal(new HashRoute(RouteKind.Lesson, "clr-basics", 3), route);
    }

    [Fact]
    public void Lesson_without_step_starts_at_one() =>
        Assert.Equal(new HashRoute(RouteKind.Lesson, "il-and-jit", 1), HashRoute.Parse("#/il-and-jit"));

    [Fact]
    public void Recap_is_parsed() =>
        Assert.Equal(new HashRoute(RouteKind.Lesson, "assemblies", 1, Recap: true), HashRoute.Parse("#/assemblies/recap"));

    [Theory]
    [InlineData("#/clr-basics/0")]
    [InlineData("#/clr-basics/-2")]
    [InlineData("#/clr-basics/abc")]
    [InlineData("#/clr-basics/3/extra")]
    [InlineData("#/module")]
    [InlineData("#/module/a/b")]
    [InlineData("#/about/x")]
    [InlineData("#/practice/tomorrow")]
    [InlineData("#/practice/today/x")]
    public void Bad_routes_are_not_found(string uri) =>
        Assert.Equal(RouteKind.NotFound, HashRoute.Parse(uri).Kind);

    [Theory]
    [InlineData("#/progress", RouteKind.Progress)]
    [InlineData("#/glossary", RouteKind.Glossary)]
    [InlineData("#/about", RouteKind.About)]
    [InlineData("#/search", RouteKind.Search)]
    [InlineData("#/ABOUT", RouteKind.About)]
    [InlineData("#/practice", RouteKind.Practice)]
    [InlineData("#/practice/today", RouteKind.Daily)]
    [InlineData("#/scenarios", RouteKind.Scenarios)]
    public void Fixed_pages(string uri, RouteKind kind) => Assert.Equal(kind, HashRoute.Parse(uri).Kind);

    [Fact]
    public void Module_route() =>
        Assert.Equal(new HashRoute(RouteKind.Module, "platform"), HashRoute.Parse("#/module/platform"));

    [Fact]
    public void Search_query_is_decoded()
    {
        var route = HashRoute.Parse("#/search?q=tiered%20compilation&x=1");
        Assert.Equal(RouteKind.Search, route.Kind);
        Assert.Equal("tiered compilation", route.Query);
    }

    [Fact]
    public void Plus_in_query_is_a_space() =>
        Assert.Equal("a b", HashRoute.Parse("#/glossary?q=a+b").Query);

    [Fact]
    public void Builders_round_trip()
    {
        Assert.Equal(new HashRoute(RouteKind.Lesson, "clr-basics", 4), HashRoute.Parse(HashRoute.ForLesson("clr-basics", 4)));
        Assert.True(HashRoute.Parse(HashRoute.ForRecap("clr-basics")).Recap);
        Assert.Equal("c# & f#", HashRoute.Parse(HashRoute.ForSearch("c# & f#")).Query);
        Assert.Equal(RouteKind.Module, HashRoute.Parse(HashRoute.ForModule("platform")).Kind);
        Assert.Equal("#/search", HashRoute.ForSearch("  "));
        Assert.Equal(RouteKind.Practice, HashRoute.Parse(HashRoute.ForPractice()).Kind);
        Assert.Equal(new HashRoute(RouteKind.Scenario, "double-claim"), HashRoute.Parse(HashRoute.ForScenario("double-claim")));
        Assert.Equal(RouteKind.NotFound, HashRoute.Parse("#/scenario").Kind);
    }

    [Theory]
    [InlineData("module")]
    [InlineData("Search")]
    [InlineData("progress")]
    [InlineData("practice")]
    public void Reserved_words(string word) => Assert.True(HashRoute.IsReserved(word));
}
