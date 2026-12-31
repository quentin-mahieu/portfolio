using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Data;

/// <summary>
/// Pre-compiled queries for the hottest read paths. The SQL is generated once at startup instead of
/// on every call, which removes query compilation from the request path on the catalogue endpoints.
/// </summary>
public static class CompiledQueries
{
    public static readonly Func<AppDbContext, int, Task<Product?>> ActiveProductById =
        EF.CompileAsyncQuery((AppDbContext db, int id) =>
            db.Products.AsNoTracking().FirstOrDefault(p => p.Id == id && p.IsActive));
}
