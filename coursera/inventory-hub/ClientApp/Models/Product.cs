using System.Text.Json.Serialization;

namespace ClientApp.Models;

/// <summary>
/// Product as exposed by GET /api/productlist.
/// The JSON property names are explicit so the contract stays readable even if a property is renamed.
/// </summary>
public sealed class Product
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("stock")]
    public int Stock { get; set; }

    [JsonPropertyName("category")]
    public Category? Category { get; set; }
}
