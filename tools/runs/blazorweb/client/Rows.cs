using System.Net.Http.Json;

namespace BlazorWeb.Client;

public record OrderRow(int Number, string Customer, string City, DateOnly Date, decimal Total, string Status);
public record RowPage(OrderRow[] Items, int Total);

/// <summary>The long list of the back office: from memory on the server, over HTTP in the browser.</summary>
public interface IRows { Task<OrderRow[]> AllAsync(int count); Task<RowPage> PageAsync(int count, string search, int skip, int take); }

public class RowsOverHttp(HttpClient http) : IRows
{
    public async Task<OrderRow[]> AllAsync(int count) => await http.GetFromJsonAsync<OrderRow[]>($"api/rows?count={count}") ?? [];
    public async Task<RowPage> PageAsync(int count, string search, int skip, int take) => (await http.GetFromJsonAsync<RowPage>($"api/rows/page?count={count}&search={Uri.EscapeDataString(search)}&skip={skip}&take={take}"))!;
}
