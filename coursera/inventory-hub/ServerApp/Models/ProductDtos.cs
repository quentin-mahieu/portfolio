namespace ServerApp.Models;

/// <summary>Category object nested inside every product returned by the API.</summary>
public sealed record CategoryResponse(int Id, string Name);

/// <summary>
/// Normalized JSON contract of a product: id, name, price, stock and a nested category object.
/// Serialized in camelCase: {"id":1,"name":"Laptop","price":1200.50,"stock":25,"category":{"id":101,"name":"Electronics"}}
/// </summary>
public sealed record ProductResponse(int Id, string Name, decimal Price, int Stock, CategoryResponse Category);

/// <summary>Body accepted by POST /api/products and PUT /api/products/{id}.</summary>
public sealed class ProductRequest
{
    public string? Name { get; set; }

    public decimal Price { get; set; }

    public int Stock { get; set; }

    public int CategoryId { get; set; }
}

public static class ProductMappings
{
    public static ProductResponse ToResponse(this Product product, Category category) =>
        new(product.Id, product.Name, product.Price, product.Stock, new CategoryResponse(category.Id, category.Name));
}
