using System.ComponentModel.DataAnnotations;

namespace OrderFlow.Api.Dtos;

public record CustomerDto(
    int Id,
    string Name,
    string ContactName,
    string? Phone,
    string? AddressLine,
    string? City,
    string? Country,
    bool IsActive,
    int OrderCount);

public class CustomerCreateRequest
{
    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(120, MinimumLength = 2)]
    public string ContactName { get; set; } = string.Empty;

    [StringLength(40)]
    [RegularExpression(@"^[0-9+()\- ]{6,40}$", ErrorMessage = "Phone may contain digits, spaces and + ( ) - only.")]
    public string? Phone { get; set; }

    [StringLength(240)]
    public string? AddressLine { get; set; }

    [StringLength(120)]
    public string? City { get; set; }

    [StringLength(120)]
    public string? Country { get; set; }
}

public class CustomerUpdateRequest
{
    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(120, MinimumLength = 2)]
    public string ContactName { get; set; } = string.Empty;

    [StringLength(240)]
    public string? AddressLine { get; set; }

    [StringLength(120)]
    public string? City { get; set; }

    [StringLength(120)]
    public string? Country { get; set; }

    public bool IsActive { get; set; } = true;
}
