namespace ServerApp.Models;

/// <summary>Internal product entity. The category is referenced by id and expanded in the DTO.</summary>
public sealed class Product
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public int Stock { get; set; }

    public int CategoryId { get; set; }
}
