using System.ComponentModel.DataAnnotations;

namespace OrderFlow.Api.Dtos;

public record ProductDto(
    int Id,
    string Sku,
    string Name,
    string Category,
    decimal UnitPrice,
    int UnitsInStock,
    int ReorderLevel,
    bool IsActive,
    DateTimeOffset UpdatedAtUtc);

public class ProductCreateRequest
{
    [Required]
    [StringLength(32, MinimumLength = 3)]
    [RegularExpression(@"^[A-Z0-9][A-Z0-9\-]{2,31}$", ErrorMessage = "SKU must contain only upper-case letters, digits and hyphens.")]
    public string Sku { get; set; } = string.Empty;

    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(80, MinimumLength = 2)]
    public string Category { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "1000000")]
    public decimal UnitPrice { get; set; }

    [Range(0, 1000000)]
    public int UnitsInStock { get; set; }

    [Range(0, 1000000)]
    public int ReorderLevel { get; set; }
}

public class ProductUpdateRequest
{
    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(80, MinimumLength = 2)]
    public string Category { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "1000000")]
    public decimal UnitPrice { get; set; }

    [Range(0, 1000000)]
    public int ReorderLevel { get; set; }

    public bool IsActive { get; set; } = true;
}

public class RestockRequest
{
    [Range(1, 1000000)]
    public int Quantity { get; set; }
}
