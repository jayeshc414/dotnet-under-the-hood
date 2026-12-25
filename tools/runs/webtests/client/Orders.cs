using System.Net.Http.Json;

namespace Shop.Client;

public record OrderResult(int Number, decimal Total);

public interface IOrders { Task<OrderResult> PlaceAsync(decimal amount); }

public sealed class HttpOrders(HttpClient http) : IOrders
{
    public async Task<OrderResult> PlaceAsync(decimal amount)
    {
        using var response = await http.PostAsJsonAsync("api/orders", new { amount });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderResult>())!;
    }
}

/// <summary>The faults that the experiment switches on, one at a time.</summary>
public static class Fault
{
    public static string Now { get; set; } = "";
    public static bool Is(string name) => Now == name;
}
