using Microsoft.JSInterop;

namespace UnderTheHood.Services;

/// <summary>A string key/value store: localStorage in the browser, a dictionary in tests.</summary>
public interface IKeyValueStore
{
    ValueTask<string?> GetAsync(string key);
    ValueTask SetAsync(string key, string value);
    ValueTask RemoveAsync(string key);
}

public sealed class LocalStorageStore(IJSRuntime js) : IKeyValueStore
{
    public async ValueTask<string?> GetAsync(string key)
    {
        try
        {
            return await js.InvokeAsync<string?>("uth.storage.get", key);
        }
        catch (JSException)
        {
            // Storage can be blocked (private mode, disabled cookies). Treat it as empty.
            return null;
        }
    }

    public async ValueTask SetAsync(string key, string value)
    {
        try
        {
            await js.InvokeVoidAsync("uth.storage.set", key, value);
        }
        catch (JSException)
        {
        }
    }

    public async ValueTask RemoveAsync(string key)
    {
        try
        {
            await js.InvokeVoidAsync("uth.storage.remove", key);
        }
        catch (JSException)
        {
        }
    }
}

public sealed class MemoryKeyValueStore : IKeyValueStore
{
    public Dictionary<string, string> Items { get; } = new();

    public ValueTask<string?> GetAsync(string key) =>
        ValueTask.FromResult(Items.TryGetValue(key, out var v) ? v : null);

    public ValueTask SetAsync(string key, string value)
    {
        Items[key] = value;
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveAsync(string key)
    {
        Items.Remove(key);
        return ValueTask.CompletedTask;
    }
}
