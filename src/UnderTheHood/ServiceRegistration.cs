using UnderTheHood.Services;

namespace UnderTheHood;

public static class ServiceRegistration
{
    public static IServiceCollection AddUnderTheHood(this IServiceCollection services, Uri baseAddress)
    {
        services.AddScoped(_ => new HttpClient { BaseAddress = baseAddress });
        services.AddScoped<IContentSource, HttpContentSource>();
        services.AddScoped<ContentService>();
        services.AddScoped<SearchService>();
        services.AddScoped<IKeyValueStore, LocalStorageStore>();
        services.AddSingleton<BrowserClock>();
        services.AddSingleton<TimeProvider>(sp => sp.GetRequiredService<BrowserClock>());
        services.AddScoped<ProgressService>();
        services.AddScoped<PracticeService>();
        services.AddScoped<ThemeService>();
        services.AddScoped<INavigator, BrowserNavigator>();
        return services;
    }
}
