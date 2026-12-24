// "Forms: from the field to the API": validation, problem details, double submits.
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FullStack;

public record NewOrder([Required, EmailAddress] string Email, [Range(1, 20)] int Quantity, [Required] Address Address);
public record Address([Required, StringLength(40)] string Street, [RegularExpression("^[0-9]{5}$", ErrorMessage = "Five digits, please.")] string PostCode);

[ApiController, Route("api/controller/orders")]
public class OrdersController : ControllerBase
{
    [HttpPost]
    public IActionResult Create(NewOrder order) => Created($"/api/orders/{order.Quantity}", null);
}

public static class Forms
{
    private static readonly ConcurrentQueue<string> Orders = [];
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Done = [];

    public static void AddServices(IServiceCollection services)
    {
        services.AddValidation();
        services.AddControllers();
    }

    public static void Map(WebApplication app)
    {
        app.MapControllers();
        app.MapPost("/api/orders", (NewOrder order) => TypedResults.Created($"/api/orders/{order.Quantity}"));

        // The same record, but nobody checks it.
        app.MapPost("/api/unchecked", (NewOrder order) => new { total = order.Quantity * 84 }).DisableValidation();

        // Takes 400 ms, like a payment. Without a key every request is a new order.
        app.MapPost("/api/pay", async Task<Results<Created<string>, ProblemHttpResult>> ([FromHeader(Name = "Idempotency-Key")] string? key) =>
        {
            async Task<string> Pay() { await Task.Delay(400); var id = $"order {Orders.Count + 1}"; Orders.Enqueue(id); return id; }
            var id = key is null ? await Pay() : await Done.GetOrAdd(key, _ => new(Pay)).Value;
            return TypedResults.Created($"/api/orders/{id}", id);
        });
        app.MapPut("/api/quantity/{value:int}", async (int value) => { await Task.Delay(300); return value; });
        app.MapGet("/api/pay/orders", () => Orders.Count);
        app.MapDelete("/api/pay/orders", () => { Orders.Clear(); Done.Clear(); });
    }
}
