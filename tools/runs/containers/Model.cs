using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Containers;

public class Customer { public int Id { get; set; } [MaxLength(200)] public required string Email { get; set; } }
public class Order { public int Id { get; set; } public int CustomerId { get; set; } public Customer? Customer { get; set; } public decimal Total { get; set; } public DateTimeOffset At { get; set; } }
public class Product { public int Id { get; set; } [MaxLength(20)] public required string Name { get; set; } [MaxLength(20)] public required string Sku { get; set; } public decimal Price { get; set; } }
public class Seat { public int Id { get; set; } [MaxLength(40)] public string? Name { get; set; } [Timestamp] public byte[]? Version { get; set; } }

/// <summary>A small shop, and as many other tables as a real one has.</summary>
public class ShopDb(DbContextOptions<ShopDb> o, int more = 0) : DbContext(o)
{
    public static readonly string Server = Environment.GetEnvironmentVariable("UTH_SQL") ?? "Server=localhost,14330;User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true";
    public static string At(string database) => $"{Server};Database={database}";
    public static ShopDb Sql(string database, int more = 0) => new(new DbContextOptionsBuilder<ShopDb>().UseSqlServer(At(database)).ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, BySize>().Options, more);
    public int More => more;

    public DbSet<Customer> Customers => Set<Customer>(); public DbSet<Order> Orders => Set<Order>(); public DbSet<Product> Products => Set<Product>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Product>().HasIndex(p => p.Sku).IsUnique(); m.Entity<Product>().Property(p => p.Price).HasPrecision(10, 2); m.Entity<Order>().Property(p => p.Total).HasPrecision(10, 2);
        m.Entity<Order>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        for (var i = 0; i < more; i++)
        {
            var n = i;
            m.SharedTypeEntity<Dictionary<string, object>>($"Table{n:00}", b =>
            {
                b.IndexerProperty<int>("Id"); b.IndexerProperty<string>("Name").HasMaxLength(100); b.HasKey("Id"); b.HasIndex("Name");
                if (n > 0) { b.IndexerProperty<int?>("ParentId"); b.HasOne($"Table{n - 1:00}").WithMany().HasForeignKey("ParentId").OnDelete(DeleteBehavior.NoAction); }
            });
        }
    }

    public sealed class BySize : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory { public object Create(DbContext c, bool designTime) => (c.GetType(), ((ShopDb)c).More, designTime); }

    public static async Task DoAsync(string database, string sql) { await using var c = new SqlConnection(At(database)); await c.OpenAsync(); await using var k = new SqlCommand(sql, c) { CommandTimeout = 120 }; await k.ExecuteNonQueryAsync(); }
}

/// <summary>A row with a version that the database raises by itself.</summary>
public class SeatDb(DbContextOptions<SeatDb> o) : DbContext(o) { public DbSet<Seat> Seats => Set<Seat>(); }
