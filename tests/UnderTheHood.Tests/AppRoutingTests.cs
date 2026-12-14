using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace UnderTheHood.Tests;

public class AppRoutingTests : BunitTestBase
{
    [Theory]
    [InlineData("#/", "Course outline")]
    [InlineData("#/module/platform", "The .NET platform")]
    [InlineData("#/clr-basics/3", "Step 3 of 9")]
    [InlineData("#/clr-basics/recap", "How to answer this in an interview")]
    [InlineData("#/glossary", "Glossary")]
    [InlineData("#/progress", "Your progress")]
    [InlineData("#/search?q=jit", "Search the lessons")]
    [InlineData("#/about", "About Under the Hood .NET")]
    [InlineData("#/no/such/page", "Nothing here")]
    public void Hash_routes_render_the_right_page(string hash, string expected)
    {
        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo(hash);
        var cut = RenderComponent<App>();
        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Markup), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Navigating_updates_the_page()
    {
        var nav = Services.GetRequiredService<FakeNavigationManager>();
        var cut = RenderComponent<App>();
        cut.WaitForAssertion(() => Assert.Contains("Course outline", cut.Markup));

        nav.NavigateTo("#/il-and-jit/2");
        cut.WaitForAssertion(() => Assert.Contains("Step 2 of 9", cut.Markup));

        nav.NavigateTo("#/il-and-jit/5");
        cut.WaitForAssertion(() => Assert.Contains("Step 5 of 9", cut.Markup));
    }
}
