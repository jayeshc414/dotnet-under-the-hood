using Microsoft.Extensions.DependencyInjection;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

/// <summary>A bUnit context wired with the real content and in-memory storage.</summary>
public abstract class BunitTestBase : BunitContext
{
    protected MemoryKeyValueStore Store { get; } = new();

    /// <summary>A Monday morning in India; it moves only when a test says so.</summary>
    protected ManualClock Clock { get; } = new(new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.FromHours(5.5)));

    protected BunitTestBase()
    {
        // The default is 1 second, which a cold or busy machine can exceed. A wait still ends as soon as it succeeds.
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IContentSource>(new FileContentSource(TestContent.WwwRoot));
        Services.AddSingleton<ContentService>();
        Services.AddSingleton<SearchService>();
        Services.AddSingleton<IKeyValueStore>(Store);
        Services.AddSingleton<TimeProvider>(Clock);
        Services.AddSingleton<ProgressService>();
        Services.AddSingleton<PracticeService>();
        Services.AddSingleton<ThemeService>();
        Services.AddSingleton<INavigator, NavigationManagerNavigator>();
    }

    /// <summary>Serves the content with every lesson of one module marked as planned. Call before rendering.</summary>
    protected void UsePlannedModule(string moduleId) =>
        Services.AddSingleton<IContentSource>(new PlannedContentSource(new FileContentSource(TestContent.WwwRoot), moduleId));

    /// <summary>Serves the content with three test drills added to one lesson. Call before rendering.</summary>
    protected void UseDrills(string lessonId) =>
        Services.AddSingleton<IContentSource>(new DrillContentSource(new FileContentSource(TestContent.WwwRoot), lessonId));

    protected ProgressService Progress => Services.GetRequiredService<ProgressService>();
}
