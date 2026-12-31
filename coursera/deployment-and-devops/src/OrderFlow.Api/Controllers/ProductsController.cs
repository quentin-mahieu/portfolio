using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Security;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Controllers;

[ApiController]
[Route("api/products")]
[Produces("application/json")]
public sealed class ProductsController : ControllerBase
{
    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    /// <summary>Paged product catalogue. Anonymous, cached in memory/Redis and at the HTTP output-cache layer.</summary>
    [HttpGet]
    [AllowAnonymous]
    [OutputCache(PolicyName = "Catalog")]
    [ProducesResponseType(typeof(PagedResult<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductDto>>> GetProducts(
        [FromQuery] string? category,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await _productService.GetProductsAsync(category, search, page, pageSize, cancellationToken).ConfigureAwait(false);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = "Catalog")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetProduct(int id, CancellationToken cancellationToken)
    {
        var product = await _productService.GetProductAsync(id, cancellationToken).ConfigureAwait(false);
        return Ok(product);
    }

    [HttpPost]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductDto>> Create([FromBody] ProductCreateRequest request, CancellationToken cancellationToken)
    {
        var created = await _productService.CreateAsync(request, Caller(), cancellationToken).ConfigureAwait(false);
        return CreatedAtAction(nameof(GetProduct), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductDto>> Update(int id, [FromBody] ProductUpdateRequest request, CancellationToken cancellationToken)
    {
        var updated = await _productService.UpdateAsync(id, request, Caller(), cancellationToken).ConfigureAwait(false);
        return Ok(updated);
    }

    [HttpPost("{id:int}/restock")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> Restock(int id, [FromBody] RestockRequest request, CancellationToken cancellationToken)
    {
        var product = await _productService.RestockAsync(id, request.Quantity, Caller(), cancellationToken).ConfigureAwait(false);
        return Ok(product);
    }

    /// <summary>Soft delete: the product is deactivated and disappears from the catalogue.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken)
    {
        await _productService.DeactivateAsync(id, Caller(), cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    private CurrentUserInfo Caller()
    {
        var user = User.ToCurrentUser();
        return new CurrentUserInfo(user.UserId, user.Username);
    }
}
