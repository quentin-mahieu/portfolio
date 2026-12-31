namespace ServerApp.Models;

/// <summary>A product category as stored by the back-end.</summary>
public sealed class Category
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}
