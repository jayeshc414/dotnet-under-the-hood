using System.Net.Http.Json;

namespace BlazorWeb.Client;

public record Order(int Id, string Customer, decimal Total);

/// <summary>The same question asked in two ways: on the server from the database, in the browser over HTTP.</summary>
public interface IOrders { Task<Order[]> GetAsync(); }

public class OrdersOverHttp(HttpClient http) : IOrders
{
    public async Task<Order[]> GetAsync() => await http.GetFromJsonAsync<Order[]>("api/orders") ?? [];
}

/// <summary>Registered on the server only, like a DbContext.</summary>
public interface IDatabase { string Name { get; } }
