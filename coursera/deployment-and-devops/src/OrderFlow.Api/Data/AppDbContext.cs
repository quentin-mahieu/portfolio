using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Username).IsRequired().HasMaxLength(64);
            entity.HasIndex(u => u.Username).IsUnique();
            entity.Property(u => u.PasswordHash).IsRequired().HasMaxLength(512);
            entity.Property(u => u.Role).HasConversion<string>().HasMaxLength(32);
            entity.HasOne(u => u.Customer)
                  .WithMany()
                  .HasForeignKey(u => u.CustomerId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(u => u.CustomerId);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("RefreshTokens");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => t.FamilyId);
            entity.HasIndex(t => t.ExpiresAtUtc);
            entity.HasOne(t => t.User)
                  .WithMany(u => u.RefreshTokens)
                  .HasForeignKey(t => t.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("Customers");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Name).IsRequired().HasMaxLength(200);
            entity.Property(c => c.ContactName).HasMaxLength(120);
            entity.Property(c => c.Phone).HasMaxLength(40);
            entity.Property(c => c.AddressLine).HasMaxLength(240);
            entity.Property(c => c.City).HasMaxLength(120);
            entity.Property(c => c.Country).HasMaxLength(120);
            entity.HasIndex(c => c.Name);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("Products");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Sku).IsRequired().HasMaxLength(32);
            entity.HasIndex(p => p.Sku).IsUnique();
            entity.Property(p => p.Name).IsRequired().HasMaxLength(200);
            entity.Property(p => p.Category).IsRequired().HasMaxLength(80);
            entity.Property(p => p.UnitPrice).HasPrecision(18, 2);
            entity.Property(p => p.RowVersion).IsRowVersion();
            entity.ToTable(t => t.HasCheckConstraint("CK_Products_UnitsInStock", "[UnitsInStock] >= 0"));
            entity.ToTable(t => t.HasCheckConstraint("CK_Products_UnitPrice", "[UnitPrice] >= 0"));
            // Covers the catalogue listing and the low-stock query.
            entity.HasIndex(p => new { p.Category, p.IsActive, p.Name })
                  .HasDatabaseName("IX_Products_Category_IsActive_Name");
            entity.HasIndex(p => new { p.IsActive, p.UnitsInStock, p.ReorderLevel })
                  .HasDatabaseName("IX_Products_LowStock");
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.ToTable("Orders");
            entity.HasKey(o => o.Id);
            entity.Property(o => o.OrderNumber).IsRequired().HasMaxLength(32);
            entity.HasIndex(o => o.OrderNumber).IsUnique();
            entity.Property(o => o.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(o => o.ShippingAddress).HasMaxLength(300);
            entity.Property(o => o.Notes).HasMaxLength(1000);
            entity.Property(o => o.Subtotal).HasPrecision(18, 2);
            entity.Property(o => o.TaxAmount).HasPrecision(18, 2);
            entity.Property(o => o.ShippingAmount).HasPrecision(18, 2);
            entity.Property(o => o.TotalAmount).HasPrecision(18, 2);
            entity.Property(o => o.RowVersion).IsRowVersion();
            entity.HasOne(o => o.Customer)
                  .WithMany(c => c.Orders)
                  .HasForeignKey(o => o.CustomerId)
                  .OnDelete(DeleteBehavior.Restrict);
            // Serves the customer order history and the role-filtered order list.
            entity.HasIndex(o => new { o.CustomerId, o.Status, o.CreatedAtUtc })
                  .HasDatabaseName("IX_Orders_CustomerId_Status_CreatedAtUtc");
            entity.HasIndex(o => new { o.Status, o.CreatedAtUtc })
                  .HasDatabaseName("IX_Orders_Status_CreatedAtUtc");
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.ToTable("OrderItems");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.ProductNameSnapshot).IsRequired().HasMaxLength(200);
            entity.Property(i => i.UnitPriceSnapshot).HasPrecision(18, 2);
            entity.Property(i => i.LineTotal).HasPrecision(18, 2);
            entity.HasOne(i => i.Order)
                  .WithMany(o => o.Items)
                  .HasForeignKey(i => i.OrderId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(i => i.Product)
                  .WithMany()
                  .HasForeignKey(i => i.ProductId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(i => i.OrderId);
            entity.HasIndex(i => i.ProductId);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLogs");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.EntityType).IsRequired().HasMaxLength(64);
            entity.Property(a => a.EntityId).IsRequired().HasMaxLength(64);
            entity.Property(a => a.Action).IsRequired().HasMaxLength(64);
            entity.Property(a => a.PerformedBy).IsRequired().HasMaxLength(64);
            entity.Property(a => a.Details).HasMaxLength(1000);
            entity.HasIndex(a => a.PerformedAtUtc);
            entity.HasIndex(a => new { a.EntityType, a.EntityId });
        });
    }
}
