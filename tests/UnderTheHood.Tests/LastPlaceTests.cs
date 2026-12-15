using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class LastPlaceTests : BunitTestBase
{
    [Fact]
    public async Task Reopens_the_last_step_only_when_the_site_is_opened_without_a_hash()
    {
        await Store.SetAsync(LastPlace.Key, "#/boxing/5");

        Assert.Equal("#/boxing/5", await LastPlace.ToReopenAsync("https://example.test/dotnet-under-the-hood/", Store));
        Assert.Null(await LastPlace.ToReopenAsync("https://example.test/dotnet-under-the-hood/#/", Store));
        Assert.Null(await LastPlace.ToReopenAsync("https://example.test/dotnet-under-the-hood/#/glossary", Store));

        await Store.SetAsync(LastPlace.Key, "javascript:alert(1)");
        Assert.Null(await LastPlace.ToReopenAsync("https://example.test/", Store));
        await Store.SetAsync(LastPlace.Key, "#/glossary");
        Assert.Null(await LastPlace.ToReopenAsync("https://example.test/", Store));
    }

    [Fact]
    public void Lesson_page_remembers_the_step()
    {
        var cut = RenderComponent<UnderTheHood.Pages.LessonPage>(p => p.Add(x => x.LessonId, "boxing").Add(x => x.Step, 3));
        cut.WaitForAssertion(() => Assert.Equal("#/boxing/3", Store.Items[LastPlace.Key]));
    }
}
