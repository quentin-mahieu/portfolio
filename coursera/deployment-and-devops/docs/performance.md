# OrderFlow API - Caching and performance

This document explains where the API caches, how the caches are invalidated, and which query and
runtime optimisations were applied. Every item names the file where it is implemented.

## 1. Caching layers

### Layer 1 - Application cache (`ICacheService`)

`Caching/CacheService.cs` defines `ICacheService` with `GetAsync`, `SetAsync`, `RemoveAsync` and
`GetOrCreateAsync<T>`. `CacheServiceBase` implements the shared logic:

- values are serialised as JSON (`System.Text.Json`, camelCase, enums as strings);
- `GetOrCreateAsync` is a **single-flight** helper: a per-key `SemaphoreSlim` (stored in a
  `ConcurrentDictionary<string, SemaphoreSlim>`) ensures that a cache miss on a hot key triggers
  exactly one database query, while concurrent requests wait and then read the cached value;
  a second check after acquiring the gate avoids duplicate loads;
- entries always have an absolute TTL, so stale data cannot live forever.

Two implementations are selected at startup in `Program.cs`:

| `Cache:RedisEnabled` | Implementation | Backing store |
| --- | --- | --- |
| `false` (default) | `MemoryCacheService` | `IMemoryCache` in the process |
| `true` | `RedisCacheService` | `IDistributedCache` on Azure Cache for Redis (TLS 6380) |

Both are registered as singletons behind the same interface, so business code is unchanged when a
deployment switches to Redis. Redis is configured with `AbortOnConnectFail=false` and a 5 second
connect timeout so that a Redis outage degrades to database reads instead of failing requests.

### Layer 2 - Catalogue cache (`ICatalogCache` / `CatalogCache`)

`Caching/CatalogCache.cs` caches the product catalogue:

- **Product by id** - key `catalog:product:{id}` (`CacheKeys.Product`), TTL `Cache:ProductSeconds`
  (default 300 s). A missing product is not cached, so negative lookups cannot pin a "not found".
- **Catalogue pages** - key
  `catalog:page:v{version}:{category}:{search}:{page}:{pageSize}` (`CacheKeys.CatalogPage`).
  Inputs are normalised (trimmed, lower-cased, `all` / `-` placeholders) so equivalent queries share
  one entry.
- **Versioned invalidation** - the page keys include a version read from `catalog:version`
  (`CacheKeys.CatalogVersion`). When a product is created, updated, restocked or deleted,
  `CatalogCache.InvalidateAsync` increments the version and removes the per-product key. All page
  entries created under the old version become unreachable at once and expire by TTL; no `KEYS *`
  scan or full flush is needed on Redis.

### Layer 3 - HTTP output cache

Anonymous catalogue reads are also cached at the HTTP layer:

```
GET /api/products        [AllowAnonymous] [OutputCache(PolicyName = "Catalog")]
GET /api/products/{id}   [AllowAnonymous] [OutputCache(PolicyName = "Catalog")]
```

The policy (registered in `Program.cs`) expires after 60 seconds, varies by query string
`category`, `search`, `page`, `pageSize`, and is tagged `catalog`. Output caching avoids
re-serialising the JSON response for repeated identical reads. It is applied only to anonymous
catalogue endpoints; authenticated endpoints are never output-cached.

### Layer 4 - Aggregates (order statistics)

`GET /api/orders/stats` (Manager/Administrator) is an aggregate over orders. `OrderService.GetStatsAsync`
caches the result under `orders:stats:v1` for `Cache:OrderStatsSeconds` (default 30 s) because
dashboards tolerate a few seconds of staleness. The key is removed whenever an order is created or
changes status (`InvalidateStatsAsync`), so the cache is both short-lived and event-invalidated.

### Cache consistency summary

| Data | Key | TTL | Invalidated by |
| --- | --- | --- | --- |
| Product by id | `catalog:product:{id}` | 300 s | product update/delete/restock |
| Catalogue page | `catalog:page:v{n}:...` | 60 s (`Catalog:CatalogSeconds`) | version bump on any catalogue write |
| HTTP catalogue response | output cache policy `Catalog` | 60 s | TTL only (bounded staleness) |
| Order statistics | `orders:stats:v1` | 30 s | any order create or status change |
| Admin cache clear | - | - | `POST /api/maintenance/clear-cache` bumps the catalogue version and removes the stats key |

The cache is never the source of truth: every value can be rebuilt from SQL, and correctness does
not depend on a cache hit.

## 2. Query and data-access optimisations

- **No tracking for reads.** All read paths (`ProductService`, `OrderService.GetOrdersAsync`,
  `GetOrderAsync`, `CustomerService`, `UserService.ListAsync`) use `AsNoTracking()` and project
  directly to DTOs, so EF Core does not build change-tracking graphs for data that is only returned.
- **Projection instead of full entities.** List endpoints select only the columns returned to the
  client; `GetOrdersAsync` also fetches the item count with a correlated subquery rather than
  loading items.
- **Pagination everywhere.** Catalogue and order lists take `page` / `pageSize`; `pageSize` is
  clamped to 1..100 (`Math.Clamp`), preventing unbounded result sets. `PagedResult<T>` returns
  `Items`, `Page`, `PageSize`, `TotalCount`.
- **Compiled query for the hot path.** `Data/CompiledQueries.cs` contains a pre-compiled EF Core
  query (`CompiledQueries.ActiveProductById`) used when loading an active product by id, avoiding
  repeated query translation on a frequently executed path.
- **Set-based stock updates.** Order approval and cancellation do not read-modify-write stock in
  memory. `OrderService` uses `ExecuteUpdateAsync` with a conditional predicate
  (`UnitsInStock >= quantity`, decrement on approve, increment on cancel) inside a transaction:
  - the decrement is atomic at the database level, so two concurrent approvals cannot oversell;
  - when the affected row count is 0 the operation throws `ConflictException("insufficient_stock")`
    and the transaction rolls back;
  - only one UPDATE statement is sent per order line instead of a SELECT + tracked UPDATE.
- **Set-based maintenance deletes.** `MaintenanceService` uses `ExecuteDeleteAsync` to purge expired
  refresh tokens and old audit rows in a single SQL DELETE per job instead of loading entities.
- **Right indexes.** The composite and filtered indexes listed in `docs/architecture.md` match the
  query shapes: catalogue filters `(Category, IsActive, Name)`, order history
  `(CustomerId, Status, CreatedAtUtc)`, staff queue `(Status, CreatedAtUtc)`, token lookup by hash
  and family, audit lookup by entity and date. The low-stock background query uses a filtered index
  on `UnitsInStock <= ReorderLevel`.
- **Keyset-friendly ordering.** Lists order by indexed columns (`Name`, `CreatedAtUtc DESC`, then
  `Id` as a tie-breaker) so SQL Server can use the index order.
- **No N+1 queries.** Order details load items and their product data with `Include`/projection;
  statistics are computed in one aggregate query (and cached).

## 3. Concurrency and resilience

- **Optimistic concurrency.** `Product.RowVersion` and `Order.RowVersion` are SQL Server
  `rowversion` tokens. `OrderService.SaveChangesWithConcurrencyAsync` catches
  `DbUpdateConcurrencyException` and returns HTTP 409 (`concurrency_conflict`), so a lost update is
  impossible and the client can retry with fresh data.
- **Retrying execution strategy.** `AddDbContext(...UseSqlServer(..., sql => sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null)))`
  retries transient SQL errors up to 5 times. Because EF Core forbids user-initiated transactions
  under a retrying strategy unless they run inside the strategy, `ApproveAsync` and `CancelAsync`
  wrap their transaction in `_db.Database.CreateExecutionStrategy().ExecuteAsync(...)` and clear the
  change tracker before each attempt.
- **Command timeout** is set to 30 seconds.
- **Stateless API.** No session state is kept in memory for correctness, so App Service can scale
  out and the deployment slots can swap without draining sessions (`clientAffinityEnabled: false`).
- **Response compression.** `AddResponseCompression` with Brotli and Gzip (fastest level) for JSON
  and `application/problem+json`, which reduces payload size for list endpoints. HTTPS compression is
  left disabled (`EnableForHttps = false`) to avoid BREACH-style risks.

## 4. Measured vs expected effects

This repository was written without a running .NET SDK in the authoring environment (see
`REFLECTION.md`), so no benchmark numbers are claimed here. The test suite
(`tests/OrderFlow.Tests`, 27 tests) verifies behaviour: pricing rules, validators, the full order
lifecycle including stock reservation, over-sell rejection (`insufficient_stock`), cancellation
releasing stock, ownership rules, draft update after submission rejection, and optimistic
concurrency mapping. Cache hit ratios and latency improvements should be measured after the first
deployment with Application Insights (`requests/duration`) and the `orderflow.*` metrics exposed by
`OrderFlowMetrics`.

## 5. Possible next steps

- Add `IMemoryCache` size limits (`SizeLimit`) when moving to large catalogues.
- Warm the catalogue cache on startup for the first page.
- Add a Redis-backed distributed rate limiter for globally consistent auth throttling.
- Add k6 or NBomber load tests in CI once the API runs against a containerised SQL Server.
