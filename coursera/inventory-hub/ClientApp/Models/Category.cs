using System.Text.Json.Serialization;

namespace ClientApp.Models;

/// <summary>
/// Category nested inside a product payload, for example { "id": 101, "name": "Electronics" }.
/// </summary>
public sealed class Category
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}
