using HotChocolate;
using HotChocolate.CostAnalysis.Types;
using HotChocolate.Types;
using GreenDonut;
using Microsoft.EntityFrameworkCore;

[assembly: Module("Types")]

namespace Graph;

/// <summary>Who is asking. In a real app this is the signed-in user.</summary>
public record Me(int CustomerId);

[QueryType]
public static partial class Query
{
    [ListSize(AssumedSize = 50, SlicingArguments = ["first"])]
    public static async Task<List<Product>> GetProductsAsync(int first, Shop db, CancellationToken stop) => await db.Products.AsNoTracking().OrderBy(p => p.Id).Take(Math.Min(first, 50)).ToListAsync(stop);

    /// <summary>The same, but nobody has told the cost analysis how long the list can get.</summary>
    public static async Task<List<Product>> GetProductsUnsizedAsync(int first, Shop db, CancellationToken stop) => await GetProductsAsync(first, db, stop);

    public static async Task<int> SlowAsync(CancellationToken stop) { await Task.Delay(100, stop); return 1; }

    /// <summary>The front door: only my own order.</summary>
    public static async Task<Order?> GetOrderAsync(int id, Me me, Shop db, CancellationToken stop) => await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == me.CustomerId, stop);
}

[MutationType]
public static partial class Mutation
{
    public static async Task<int> SlowAsync(CancellationToken stop) { await Task.Delay(100, stop); return 1; }
}

[ObjectType<Product>]
public static partial class ProductNode
{
    [GraphQLDeprecated("Use price.")] public static decimal GetCost([Parent] Product p) => p.Price;

    // one question per product
    public static async Task<Seller> GetSellerOneByOneAsync([Parent] Product p, Shop db, CancellationToken stop) => await db.Sellers.AsNoTracking().FirstAsync(s => s.Id == p.SellerId, stop);
    public static async Task<List<Review>> GetReviewsOneByOneAsync([Parent] Product p, Shop db, CancellationToken stop) => await db.Reviews.AsNoTracking().Where(r => r.ProductId == p.Id).ToListAsync(stop);

    // one question for all of them
    public static async Task<Seller?> GetSellerAsync([Parent] Product p, ISellerByIdDataLoader sellers, CancellationToken stop) => await sellers.LoadAsync(p.SellerId, stop);
    [ListSize(AssumedSize = 10)]
    public static async Task<Review[]> GetReviewsAsync([Parent] Product p, IReviewsByProductIdDataLoader reviews, CancellationToken stop) => await reviews.LoadAsync(p.Id, stop) ?? [];
    public static async Task<Review[]> GetReviewsUnsizedAsync([Parent] Product p, IReviewsByProductIdDataLoader reviews, CancellationToken stop) => await reviews.LoadAsync(p.Id, stop) ?? [];

    // from another service, which can be down: once as "always there" (Int!), once as "may be missing" (Int)
    public static int GetStock([Parent] Product p) => Jobs.StockIsDown ? throw new TimeoutException("the stock service doesn't answer") : 12;
    public static int? GetStockIfKnown([Parent] Product p) => Jobs.StockIsDown ? throw new TimeoutException("the stock service doesn't answer") : 12;
}

[ObjectType<Review>]
public static partial class ReviewNode
{
    public static async Task<Product?> GetProductAsync([Parent] Review r, IProductByIdDataLoader products, CancellationToken stop) => await products.LoadAsync(r.ProductId, stop);
    public static async Task<Customer?> GetCustomerAsync([Parent] Review r, ICustomerByIdDataLoader customers, CancellationToken stop) => await customers.LoadAsync(r.CustomerId, stop);
}

[ObjectType<Customer>]
public static partial class CustomerNode
{
    // the back door: whoever gets hold of a customer gets the orders as well
    public static async Task<Order[]> GetOrdersAsync([Parent] Customer c, Me me, IOrdersByCustomerIdDataLoader orders, CancellationToken stop) =>
        Jobs.RuleOnTheCustomer && c.Id != me.CustomerId ? [] : await orders.LoadAsync(c.Id, stop) ?? [];
}

public static class Loaders
{
    [DataLoader]
    public static async Task<Dictionary<int, Seller>> GetSellerByIdAsync(IReadOnlyList<int> ids, Shop db, CancellationToken stop) =>
        await db.Sellers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);

    [DataLoader]
    public static async Task<Dictionary<int, Product>> GetProductByIdAsync(IReadOnlyList<int> ids, Shop db, CancellationToken stop) =>
        await db.Products.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);

    [DataLoader]
    public static async Task<Dictionary<int, Customer>> GetCustomerByIdAsync(IReadOnlyList<int> ids, Shop db, CancellationToken stop) =>
        await db.Customers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);

    [DataLoader]
    public static async Task<Dictionary<int, Review[]>> GetReviewsByProductIdAsync(IReadOnlyList<int> ids, Shop db, CancellationToken stop) =>
        (await db.Reviews.AsNoTracking().Where(r => ids.Contains(r.ProductId)).ToListAsync(stop)).GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => g.ToArray());

    [DataLoader]
    public static async Task<Dictionary<int, Order[]>> GetOrdersByCustomerIdAsync(IReadOnlyList<int> ids, Shop db, CancellationToken stop) =>
        (await db.Orders.AsNoTracking().Where(r => ids.Contains(r.CustomerId)).ToListAsync(stop)).GroupBy(r => r.CustomerId).ToDictionary(g => g.Key, g => g.ToArray());
}
