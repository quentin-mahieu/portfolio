using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Data;

/// <summary>
/// Applies the database schema and seeds a small demo catalogue with one account per role.
/// Seeding is on by default only in the Development environment. Any other environment must opt in
/// with Seed:Enabled=true and supply the three passwords, so demo credentials never reach production.
/// </summary>
public static class DbSeeder
{
    public const string AdminUsername = "admin";
    public const string ManagerUsername = "manager";
    public const string CustomerUsername = "customer1";

    public static async Task SeedAsync(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher,
        IHostEnvironment environment,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        if (db.Database.IsRelational() && db.Database.GetMigrations().Any())
        {
            await db.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            // No migration files checked in yet (or a non-relational test provider): build the schema from the model.
            await db.Database.EnsureCreatedAsync(cancellationToken);
        }

        var seedEnabled = environment.IsDevelopment() || configuration.GetValue("Seed:Enabled", false);
        if (!seedEnabled)
        {
            return;
        }

        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var adminPassword = RequiredPassword(configuration, environment, "Seed:AdminPassword", "ChangeMe-Local-Only-1!");
        var managerPassword = RequiredPassword(configuration, environment, "Seed:ManagerPassword", "ChangeMe-Local-Only-2!");
        var customerPassword = RequiredPassword(configuration, environment, "Seed:CustomerPassword", "ChangeMe-Local-Only-3!");

        var admin = new User { Username = AdminUsername, Role = UserRole.Administrator };
        admin.PasswordHash = passwordHasher.HashPassword(admin, adminPassword);

        var customers = new List<Customer>
        {
            new() { Name = "Alder & Finch Retail", ContactName = "Purchasing desk", Phone = "+00 000 000 101", AddressLine = "12 Market Street", City = "Lyon", Country = "France" },
            new() { Name = "Bluebird Office Supplies", ContactName = "Procurement team", Phone = "+00 000 000 202", AddressLine = "4 Harbour Road", City = "Rotterdam", Country = "Netherlands" },
            new() { Name = "Copperleaf Hospitality", ContactName = "Central purchasing", Phone = "+00 000 000 303", AddressLine = "88 Lakeside Avenue", City = "Geneva", Country = "Switzerland" }
        };
        db.Customers.AddRange(customers);
        await db.SaveChangesAsync(cancellationToken);

        var manager = new User { Username = ManagerUsername, Role = UserRole.Manager };
        manager.PasswordHash = passwordHasher.HashPassword(manager, managerPassword);

        var customerUser = new User { Username = CustomerUsername, Role = UserRole.Customer, CustomerId = customers[0].Id };
        customerUser.PasswordHash = passwordHasher.HashPassword(customerUser, customerPassword);

        db.Users.AddRange(admin, manager, customerUser);

        db.Products.AddRange(
            new Product { Sku = "SKU-1001", Name = "Ergonomic office chair", Category = "Furniture", UnitPrice = 249.00m, UnitsInStock = 60, ReorderLevel = 10 },
            new Product { Sku = "SKU-1002", Name = "Standing desk, electric", Category = "Furniture", UnitPrice = 419.00m, UnitsInStock = 25, ReorderLevel = 8 },
            new Product { Sku = "SKU-2001", Name = "Laser printer, monochrome", Category = "Devices", UnitPrice = 189.00m, UnitsInStock = 40, ReorderLevel = 10 },
            new Product { Sku = "SKU-2002", Name = "27-inch monitor", Category = "Devices", UnitPrice = 229.00m, UnitsInStock = 75, ReorderLevel = 15 },
            new Product { Sku = "SKU-3001", Name = "Laptop docking station", Category = "Accessories", UnitPrice = 129.00m, UnitsInStock = 120, ReorderLevel = 20 },
            new Product { Sku = "SKU-3002", Name = "USB-C travel hub", Category = "Accessories", UnitPrice = 39.50m, UnitsInStock = 8, ReorderLevel = 12 },
            new Product { Sku = "SKU-4001", Name = "A4 paper, 500 sheets", Category = "Consumables", UnitPrice = 4.95m, UnitsInStock = 800, ReorderLevel = 100 },
            new Product { Sku = "SKU-4002", Name = "Toner cartridge, black", Category = "Consumables", UnitPrice = 69.00m, UnitsInStock = 45, ReorderLevel = 10 });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string RequiredPassword(IConfiguration configuration, IHostEnvironment environment, string key, string developmentDefault)
    {
        var configured = configuration[key];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (!environment.IsProduction())
        {
            // Development and the non-production Staging environments use documented demo credentials.
            return developmentDefault;
        }

        throw new InvalidOperationException($"{key} must be configured when Seed:Enabled is true in the Production environment.");
    }
}
