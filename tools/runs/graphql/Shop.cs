using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Graph;

public class Seller { public int Id { get; set; } public required string Name { get; set; } public required string About { get; set; } }
public class Product { public int Id { get; set; } public required string Name { get; set; } public decimal Price { get; set; } public required string Description { get; set; } public int SellerId { get; set; } }
public class Review { public int Id { get; set; } public int ProductId { get; set; } public int CustomerId { get; set; } public int Stars { get; set; } public required string Text { get; set; } }
public class Customer { public int Id { get; set; } public required string Name { get; set; } }
public class Order { public int Id { get; set; } public int CustomerId { get; set; } public decimal Total { get; set; } public required string Address { get; set; } }

public class Shop(DbContextOptions<Shop> o) : DbContext(o)
{
    static readonly string Server = Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true";
    public static readonly string Connection = $"{Server};Database=GraphShop";
    public static int Made; readonly int _number = Interlocked.Increment(ref Made);

    public DbSet<Seller> Sellers => Set<Seller>(); public DbSet<Product> Products => Set<Product>(); public DbSet<Review> Reviews => Set<Review>(); public DbSet<Customer> Customers => Set<Customer>(); public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder m) { m.Entity<Review>().HasIndex(r => r.ProductId); m.Entity<Order>().HasIndex(r => r.CustomerId); m.Entity<Product>().Property(p => p.Price).HasPrecision(10, 2); m.Entity<Order>().Property(p => p.Total).HasPrecision(10, 2); }

    /// <summary>12 sellers, 200 products, 10 reviews each, 100 customers with 3 orders each.</summary>
    public static async Task FillAsync()
    {
        await using var db = new Shop(new DbContextOptionsBuilder<Shop>().UseSqlServer(Connection).Options);
        if (await db.Database.CanConnectAsync() && await db.Orders.CountAsync() == 300) return;
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync(); var long1 = string.Concat(Enumerable.Repeat("A lamp for long evenings, made of steel and glass. ", 24)); var long2 = long1[..400];
        db.AddRange(Enumerable.Range(1, 12).Select(i => new Seller { Name = $"Seller {i}", About = long2 })); db.AddRange(Enumerable.Range(1, 100).Select(i => new Customer { Name = $"Customer {i}" })); await db.SaveChangesAsync();
        db.AddRange(Enumerable.Range(1, 200).Select(i => new Product { Name = $"Product {i}", Price = i + 0.5m, Description = long1, SellerId = i % 12 + 1 })); await db.SaveChangesAsync();
        db.AddRange(Enumerable.Range(0, 2000).Select(i => new Review { ProductId = i / 10 + 1, CustomerId = i * 7 % 100 + 1, Stars = i % 5 + 1, Text = long2[..120] })); db.AddRange(Enumerable.Range(0, 300).Select(i => new Order { CustomerId = i / 3 + 1, Total = i + 10, Address = $"{i} Main Street" })); await db.SaveChangesAsync();
    }
}

/// <summary>Counts what goes to the database.</summary>
public class Counter : DbCommandInterceptor
{
    public static int Commands;
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r, CancellationToken t = default) { Interlocked.Increment(ref Commands); return new(r); }
}
