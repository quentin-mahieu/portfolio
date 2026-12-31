using ServerApp.Models;
using ServerApp.Services;

namespace ServerApp.Endpoints;

/// <summary>
/// Minimal API endpoints for InventoryHub. All routes live under /api and return JSON
/// (application/json) or RFC 7807 problem details (application/problem+json) on errors.
/// </summary>
public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/productlist", GetProductList).WithName("GetProductList");
        api.MapGet("/products/{id:int}", GetProductById).WithName("GetProductById");
        api.MapPost("/products", CreateProduct).WithName("CreateProduct");
        api.MapPut("/products/{id:int}", UpdateProduct).WithName("UpdateProduct");
        api.MapDelete("/products/{id:int}", DeleteProduct).WithName("DeleteProduct");
        api.MapGet("/categories", GetCategories).WithName("GetCategories");

        return app;
    }

    /// <summary>
    /// GET /api/productlist[?categoryId=101][&amp;inStockOnly=true]
    /// Copilot: the original handler only returned every product; the query filters were added
    /// so large inventories can be filtered on the server instead of in the browser.
    /// </summary>
    private static IResult GetProductList(ProductService service, HttpResponse response, int? categoryId = null, bool inStockOnly = false)
    {
        var products = service.GetProducts(categoryId, inStockOnly);

        // Short HTTP cache plus an ETag derived from the inventory version.
        response.Headers.CacheControl = "public, max-age=30";
        response.Headers.ETag = $"\"v{service.Version}\"";

        return Results.Ok(products);
    }

    private static IResult GetProductById(int id, ProductService service)
    {
        var product = service.GetProduct(id);
        return product is null ? NotFound(id) : Results.Ok(product);
    }

    private static IResult GetCategories(ProductService service) =>
        Results.Ok(service.GetCategories().Select(c => new CategoryResponse(c.Id, c.Name)));

    private static IResult CreateProduct(ProductRequest request, ProductService service)
    {
        var errors = Validate(request, service);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var created = service.Create(request);
        return Results.Created($"/api/products/{created.Id}", created);
    }

    private static IResult UpdateProduct(int id, ProductRequest request, ProductService service)
    {
        var errors = Validate(request, service);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var updated = service.Update(id, request);
        return updated is null ? NotFound(id) : Results.Ok(updated);
    }

    private static IResult DeleteProduct(int id, ProductService service) =>
        service.Delete(id) ? Results.NoContent() : NotFound(id);

    private static IResult NotFound(int id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Product not found",
        detail: $"No product exists with id {id}.");

    // Minimal APIs do not run DataAnnotations automatically, so validation is explicit and
    // returns the same field-keyed dictionary shape as Results.ValidationProblem.
    private static Dictionary<string, string[]> Validate(ProductRequest request, ProductService service)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors["name"] = ["Name is required."];
        }
        else if (request.Name.Trim().Length > 100)
        {
            errors["name"] = ["Name must be 100 characters or fewer."];
        }

        if (request.Price < 0)
        {
            errors["price"] = ["Price cannot be negative."];
        }

        if (request.Stock < 0)
        {
            errors["stock"] = ["Stock cannot be negative."];
        }

        if (service.GetCategories().All(c => c.Id != request.CategoryId))
        {
            errors["categoryId"] = ["The category does not exist."];
        }

        return errors;
    }
}
