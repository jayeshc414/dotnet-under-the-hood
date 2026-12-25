using System.Net;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Contracts;

// The stock service. Each change is what another team really does on a normal day.
public record Product(int Id, string Name, int Stock, decimal Price, string Status, DateTime Updated, string Warehouse);
public record Renamed(int Id, string Name, int Available, decimal Price, string Status, DateTime Updated, string Warehouse);
public record Both(int Id, string Name, int Stock, int Available, decimal Price, string Status, DateTime Updated, string Warehouse);
public record NoWarehouse(int Id, string Name, int Stock, decimal Price, string Status, DateTime Updated);
public record WithColour(int Id, string Name, int Stock, decimal Price, string Status, DateTime Updated, string Warehouse, string Colour);
public record MaybeStock(int Id, string Name, int? Stock, decimal Price, string Status, DateTime Updated, string Warehouse);
public record Cents(int Id, string Name, int Stock, int Price, string Status, DateTime Updated, string Warehouse);
public record DayOnly(int Id, string Name, int Stock, decimal Price, string Status, DateOnly Updated, string Warehouse);

public static class Stock
{
    static readonly DateTime When = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    public static async Task<(WebApplication App, Uri At)> StartAsync(string change = "nothing", bool states = true, int lamps = 12)
    {
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0)); b.Services.AddOpenApi(); var app = b.Build(); app.MapOpenApi(); Map(app, change, states, lamps);
        await app.StartAsync(); return (app, new Uri(app.Urls.First()));
    }

    public static void Map(WebApplication app, string change, bool states, int lamps)
    {
        var known = new HashSet<int>(); if (!states) known.Add(1);                                                      // the rows in the “database”
        app.MapPost("/provider-states", (State s) => { if (s.Action != "teardown") { known.Clear(); if (states && s.Name == "product 7 exists") known.Add(7); } return Results.Ok(); }).ExcludeFromDescription();
        app.MapPost("/fill/{id:int}", (int id) => { known.Add(id); return Results.Ok(); }).ExcludeFromDescription();
        var path = change == "another address" ? "/items/{id:int}" : "/products/{id:int}"; bool There(int id) => known.Contains(id);
        switch (change)
        {
            case "stock is renamed": app.MapGet(path, Results<Ok<Renamed>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Renamed(id, "Lamp", lamps, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "both names": app.MapGet(path, Results<Ok<Both>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Both(id, "Lamp", lamps, lamps, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "warehouse is removed": app.MapGet(path, Results<Ok<NoWarehouse>, NotFound> (int id) => There(id) ? TypedResults.Ok(new NoWarehouse(id, "Lamp", lamps, 49.90m, "available", When)) : TypedResults.NotFound()); break;
            case "colour is new": app.MapGet(path, Results<Ok<WithColour>, NotFound> (int id) => There(id) ? TypedResults.Ok(new WithColour(id, "Lamp", lamps, 49.90m, "available", When, "B2", "red")) : TypedResults.NotFound()); break;
            case "stock may be null": app.MapGet(path, Results<Ok<MaybeStock>, NotFound> (int id) => There(id) ? TypedResults.Ok(new MaybeStock(id, "Lamp", null, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "the price in cents": app.MapGet(path, Results<Ok<Cents>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Cents(id, "Lamp", lamps, 4990, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "updated without the time": app.MapGet(path, Results<Ok<DayOnly>, NotFound> (int id) => There(id) ? TypedResults.Ok(new DayOnly(id, "Lamp", lamps, 49.90m, "available", DateOnly.FromDateTime(When), "B2")) : TypedResults.NotFound()); break;
            case "200 instead of 404": app.MapGet(path, Ok<Product?> (int id) => TypedResults.Ok<Product?>(There(id) ? new Product(id, "Lamp", lamps, 49.90m, "available", When, "B2") : null)); break;
            case "a tenant is required": app.MapGet(path, Results<Ok<Product>, NotFound, BadRequest> (int id, [Microsoft.AspNetCore.Mvc.FromHeader(Name = "X-Tenant")] string tenant) => There(id) ? TypedResults.Ok(new Product(id, "Lamp", lamps, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "stock counts the reserved ones": app.MapGet(path, Results<Ok<Product>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Product(id, "Lamp", lamps + 5, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
            case "a new status: preorder": app.MapGet(path, Results<Ok<Product>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Product(id, id == 8 ? "Sofa" : "Lamp", lamps, 49.90m, id == 8 ? "preorder" : "available", When, "B2")) : TypedResults.NotFound()); break;   // only the new products have it
            case "three seconds slower": app.MapGet(path, async Task<Results<Ok<Product>, NotFound>> (int id) => { await Task.Delay(3000); return There(id) ? TypedResults.Ok(new Product(id, "Lamp", lamps, 49.90m, "available", When, "B2")) : TypedResults.NotFound(); }); break;
            default: app.MapGet(path, Results<Ok<Product>, NotFound> (int id) => There(id) ? TypedResults.Ok(new Product(id, "Lamp", lamps, 49.90m, "available", When, "B2")) : TypedResults.NotFound()); break;
        }
    }

    public record State(string Name, string? Action) { [System.Text.Json.Serialization.JsonPropertyName("state")] public string Name { get; init; } = Name; }
}
