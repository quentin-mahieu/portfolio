using ServerApp.Models;

namespace ServerApp.Data;

/// <summary>
/// Thread-safe in-memory store seeded with sample inventory data.
/// A production deployment would replace it with EF Core without changing the API surface.
/// </summary>
public sealed class InventoryStore
{
    private readonly object _gate = new();

    private readonly List<Category> _categories =
    [
        new() { Id = 101, Name = "Electronics" },
        new() { Id = 102, Name = "Accessories" },
        new() { Id = 103, Name = "Office" },
    ];

    private readonly List<Product> _products =
    [
        new() { Id = 1, Name = "Laptop", Price = 1200.50m, Stock = 25, CategoryId = 101 },
        new() { Id = 2, Name = "Headphones", Price = 50.00m, Stock = 100, CategoryId = 102 },
        new() { Id = 3, Name = "Mechanical Keyboard", Price = 89.90m, Stock = 40, CategoryId = 102 },
        new() { Id = 4, Name = "27-inch Monitor", Price = 249.00m, Stock = 15, CategoryId = 101 },
        new() { Id = 5, Name = "Desk Lamp", Price = 34.50m, Stock = 60, CategoryId = 103 },
    ];

    private int _nextProductId = 6;

    public IReadOnlyList<Category> GetCategories()
    {
        lock (_gate)
        {
            return _categories.ToList();
        }
    }

    public Category? FindCategory(int id)
    {
        lock (_gate)
        {
            return _categories.Find(c => c.Id == id);
        }
    }

    public IReadOnlyList<Product> GetProducts()
    {
        lock (_gate)
        {
            return _products.OrderBy(p => p.Id).ToList();
        }
    }

    public Product? GetProduct(int id)
    {
        lock (_gate)
        {
            return _products.Find(p => p.Id == id);
        }
    }

    public Product Add(ProductRequest request)
    {
        lock (_gate)
        {
            var product = new Product
            {
                Id = _nextProductId++,
                Name = request.Name!.Trim(),
                Price = decimal.Round(request.Price, 2, MidpointRounding.AwayFromZero),
                Stock = request.Stock,
                CategoryId = request.CategoryId,
            };
            _products.Add(product);
            return product;
        }
    }

    public bool Update(int id, ProductRequest request)
    {
        lock (_gate)
        {
            var product = _products.Find(p => p.Id == id);
            if (product is null)
            {
                return false;
            }

            product.Name = request.Name!.Trim();
            product.Price = decimal.Round(request.Price, 2, MidpointRounding.AwayFromZero);
            product.Stock = request.Stock;
            product.CategoryId = request.CategoryId;
            return true;
        }
    }

    public bool Delete(int id)
    {
        lock (_gate)
        {
            return _products.RemoveAll(p => p.Id == id) > 0;
        }
    }
}
