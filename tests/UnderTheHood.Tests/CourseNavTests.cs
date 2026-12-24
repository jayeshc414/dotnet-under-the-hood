using UnderTheHood.Components;
using UnderTheHood.Layout;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class CourseNavTests : BunitTestBase
{
    [Fact]
    public async Task Only_the_current_module_starts_expanded_and_the_current_lesson_is_marked()
    {
        var course = await TestContent.CreateService().GetCourseAsync();
        var cut = Render<CourseNav>(p => p.Add(x => x.Course, course).Add(x => x.CurrentLessonId, "boxing"));

        var buttons = cut.FindAll(".cn-module-btn");
        Assert.Equal(ContentValidationTests.Modules, buttons.Count);
        Assert.Single(buttons, b => b.GetAttribute("aria-expanded") == "true");
        Assert.Equal("true", buttons[1].GetAttribute("aria-expanded")); // module 2 holds "boxing"
        var current = cut.Find(".cn-lesson.current");
        Assert.Equal("page", current.GetAttribute("aria-current"));
        Assert.Contains("Boxing", current.TextContent);

        buttons[0].Click();
        Assert.Equal("true", cut.FindAll(".cn-module-btn")[0].GetAttribute("aria-expanded"));
    }

    [Fact]
    public async Task Progress_card_counts_finished_lessons_and_expands_per_module()
    {
        await Progress.RecordQuizAsync("clr-basics", 3, 4);
        var course = await TestContent.CreateService().GetCourseAsync();
        var live = course.AllLessons.Count(l => l.Available);
        var cut = Render<CourseNav>(p => p.Add(x => x.Course, course).Add(x => x.CurrentLessonId, "clr-basics"));

        cut.WaitForAssertion(() => Assert.Contains($"1 / {live}", cut.Find(".cn-progress-value").TextContent));
        cut.Find(".cn-progress-btn").Click();
        Assert.Contains("1/5", cut.Find(".cn-progress-list li").TextContent);
    }

    [Fact]
    public void Drawer_opens_and_closes_with_escape()
    {
        var cut = Render<MainLayout>(p => p.Add(x => x.Route, new HashRoute(RouteKind.Lesson, "boxing")));
        var drawer = cut.Find("#course-drawer");
        Assert.True(drawer.HasAttribute("inert"));

        cut.InvokeAsync(() => cut.Find(".menu-btn").Click());
        cut.WaitForAssertion(() => Assert.Contains("open", cut.Find("#course-drawer").ClassName));
        Assert.False(cut.Find("#course-drawer").HasAttribute("inert"));
        Assert.Equal("true", cut.Find(".menu-btn").GetAttribute("aria-expanded"));
        Assert.NotNull(cut.Find(".drawer-scrim"));

        cut.InvokeAsync(() => cut.Find("#course-drawer").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" }));
        cut.WaitForAssertion(() => Assert.DoesNotContain("open", cut.Find("#course-drawer").ClassName));
        Assert.Empty(cut.FindAll(".drawer-scrim"));
        JSInterop.VerifyInvoke("uth.focus");
    }
}
