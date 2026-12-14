using Microsoft.JSInterop;

namespace UnderTheHood.Services;

/// <summary>Light/dark theme. The choice is stored in localStorage; the first visit follows the OS.</summary>
public sealed class ThemeService(IJSRuntime js, IKeyValueStore store)
{
    public const string StorageKey = "uth.theme";

    public string Current { get; private set; } = "light";

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        var saved = await store.GetAsync(StorageKey);
        if (saved is "light" or "dark")
        {
            Current = saved;
        }
        else
        {
            try
            {
                Current = await js.InvokeAsync<bool>("uth.prefersDark") ? "dark" : "light";
            }
            catch (JSException)
            {
                Current = "light";
            }
        }
        await ApplyAsync();
    }

    public async Task ToggleAsync()
    {
        Current = Current == "dark" ? "light" : "dark";
        await store.SetAsync(StorageKey, Current);
        await ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        try
        {
            await js.InvokeVoidAsync("uth.setTheme", Current);
        }
        catch (JSException)
        {
        }
        Changed?.Invoke();
    }
}
