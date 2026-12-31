# OrderFlow API - Architecture

## 1. Purpose and scope

OrderFlow is a back-end order management API for a small B2B distributor. It exposes products, customers,
users and the order lifecycle over HTTP/JSON. There is no front-end in this repository: the API is consumed
by a single-page client (not included) and by operations scripts.

Core responsibilities:

- maintain the product catalogue and stock levels with optimistic concurrency;
- manage customers and user accounts (Administrator, Manager, Customer);
- run the order lifecycle with server-side pricing, stock reservation and an audit trail;
- authenticate users with short-lived JWT access tokens and rotating refresh tokens;
- serve catalogue reads quickly through a multi-layer cache;
- expose health, metrics and operational endpoints for monitoring and maintenance.

## 2. Technology stack

| Layer | Choice |
| --- | --- |
| Runtime | .NET 8 (ASP.NET Core Web API, C# 12), `net8.0` |
| Data access | Entity Framework Core 8.0.11, SQL Server provider (Azure SQL in Azure, SQL Server 2022 locally) |
| Database schema | EF Core model with Fluent API configuration, check constraints and indexes; `EnsureCreated` when no migrations exist, `Migrate` otherwise |
| Validation | DataAnnotations on DTOs + FluentValidation 11.9 validators + a custom `ValidationFilterAttribute` |
| Security | JWT Bearer authentication (HMAC-SHA256), role-based authorization policies, PBKDF2 password hashing (`PasswordHasher<User>`) |
| Caching | `IMemoryCache` in-process by default, `IDistributedCache` on Redis when `Cache:RedisEnabled=true`; ASP.NET Core output caching for the catalogue |
| Observability | Serilog (structured console logs), OpenTelemetry-compatible `System.Diagnostics.Metrics` (`Meter("OrderFlow.Api")`), Application Insights, `/health/live` and `/health/ready` |
| API docs | Swashbuckle / OpenAPI with a Bearer security definition (Swagger UI in Development) |
| Tests | xUnit 2.9 + Microsoft.EntityFrameworkCore.Sqlite in-memory database |

## 3. Project layout

```
src/OrderFlow.Api/
  Program.cs                 dependency injection, authentication, policies, pipeline
  Controllers/               Auth, Products, Orders, Customers, Users, Maintenance
  Services/                  business logic: AuthService, OrderService, ProductService,
                             CustomerService, UserService, PricingService, MaintenanceService,
                             StockAlertService (background) + CacheHealthCheck
  Caching/                   ICacheService / CacheServiceBase / MemoryCacheService / RedisCacheService,
                             ICatalogCache / CatalogCache, CacheKeys
  Data/                      AppDbContext (mapping, indexes, constraints), CompiledQueries, DbSeeder
  Models/                    User, RefreshToken, Customer, Product, Order, OrderItem, AuditLog, Enums
  Dtos/                      request/response records and classes
  Security/                  CurrentUser + ClaimsPrincipalExtensions, ITokenService / TokenService
  Validation/                FluentValidation validators, ValidationFilterAttribute
  Middleware/                GlobalExceptionHandlingMiddleware, SecurityHeadersMiddleware
  Options/                   JwtOptions, OrderOptions, CacheOptions, SecurityOptions,
                             MaintenanceOptions, MonitoringOptions
  Telemetry/                 OrderFlowMetrics (counters, histogram, observable gauge)
tests/OrderFlow.Tests/       PricingServiceTests, ValidatorTests, OrderServiceTests (SQLite in memory)
infra/                       main.bicep, dev.parameters.json, prod.parameters.json
scripts/                     deploy.sh, rollback.sh, smoke-test.sh, health-check.sh, setup-local.sh,
                             bootstrap-database.sql, maintenance/*
.github/workflows/           ci.yml, cd.yml, infra-deploy.yml, codeql.yml, nightly-maintenance.yml
docs/                        architecture.md, security.md, performance.md, deployment.md,
                             monitoring.md, copilot/COPILOT_PLAYBOOK.md
```

## 4. Request pipeline

Order of middleware in `Program.cs` (order matters):

1. `UseForwardedHeaders` - trusts `X-Forwarded-For/Proto` from the App Service front end so client IPs and HTTPS are correct for rate limiting and redirects.
2. `SecurityHeadersMiddleware` - adds `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`, a strict `Content-Security-Policy`, and `Cache-Control: no-store` on `/api/auth/*`.
3. `GlobalExceptionHandlingMiddleware` - converts `DomainException` types to RFC 7807 `application/problem+json` responses with a `code` and `traceId`; unexpected exceptions become 500 without leaking internals in Production.
4. `UseSerilogRequestLogging` - one structured log line per request.
5. Development only: Swagger UI. Otherwise: `UseHsts` + `UseHttpsRedirection`.
6. `UseResponseCompression` - Brotli / Gzip for JSON.
7. `UseCors("ApiClients")` - only when `Security:AllowedOrigins` is configured.
8. `UseOutputCache` - HTTP output cache for anonymous catalogue GETs (policy `Catalog`).
9. `UseRateLimiter` - fixed-window policy `auth` (10 requests/minute per client IP) on login, refresh and logout.
10. `UseAuthentication` -> `UseAuthorization` - JWT validation then policy evaluation.
11. `MapControllers` - attribute-routed controllers.
12. `MapHealthChecks("/health/live")` (self check) and `MapHealthChecks("/health/ready")` (database + cache checks).

JSON serialization uses camelCase and string enum values; invalid model state is returned as a
`ValidationProblemDetails` with the request trace id.

## 5. Data model and relationships

```
Customer 1 ──── * Order 1 ──── * OrderItem * ──── 1 Product
   │ 1
   │
   * User 1 ──── * RefreshToken

AuditLog (append-only, no FK: keeps history even if an account is removed)
```

| Entity | Key fields | Notes |
| --- | --- | --- |
| `User` | `Username` (unique), `PasswordHash`, `Role`, `CustomerId?`, `IsActive`, `AccessFailedCount`, `LockoutEndUtc` | `Role` is stored as a string (`Customer`, `Manager`, `Administrator`) |
| `RefreshToken` | `TokenHash` (unique SHA-256), `FamilyId`, `ExpiresAtUtc`, `RevokedAtUtc`, `ReplacedByTokenHash` | One row per rotation step; enables reuse detection per token family |
| `Customer` | `Name`, `ContactName`, `Phone`, `AddressLine`, `City`, `Country`, `IsActive` | Owns orders and customer accounts |
| `Product` | `Sku` (unique), `Name`, `Category`, `UnitPrice`, `UnitsInStock`, `ReorderLevel`, `IsActive`, `RowVersion` | `RowVersion` is the SQL Server `rowversion` concurrency token; check constraints `UnitsInStock >= 0` and `UnitPrice > 0` |
| `Order` | `OrderNumber` (unique), `CustomerId`, `Status`, `Subtotal`, `TaxAmount`, `ShippingAmount`, `TotalAmount`, timestamps per transition, `RowVersion` | `Status` stored as string; totals persisted so historical orders never change when prices change |
| `OrderItem` | `OrderId`, `ProductId`, `ProductNameSnapshot`, `UnitPriceSnapshot`, `Quantity`, `LineTotal` | Name and price are snapshotted at order time |
| `AuditLog` | `EntityType`, `EntityId`, `Action`, `PerformedBy`, `Details`, `PerformedAtUtc` | Written for order status changes and catalogue, customer and user edits |

Indexes defined in `AppDbContext.OnModelCreating`:

- `IX_Products_Category_IsActive_Name` - covers the catalogue listing filters and ordering.
- `IX_Products_LowStock` - filtered index (`UnitsInStock <= ReorderLevel`) for the low-stock background job.
- `IX_Orders_CustomerId_Status_CreatedAtUtc` - customer order history and status filters.
- `IX_Orders_Status_CreatedAtUtc` - staff queues and the monthly statistics aggregate.
- `IX_RefreshTokens_UserId`, `IX_RefreshTokens_TokenHash`, `IX_RefreshTokens_FamilyId`.
- `IX_AuditLogs_EntityType_EntityId`, `IX_AuditLogs_PerformedAtUtc` - entity history and retention purge.

Delete behaviour: `Order -> OrderItem` cascades; `Order -> Customer`, `OrderItem -> Product` and
`RefreshToken -> User` restrict, so a customer or product referenced by an order cannot be deleted,
only deactivated (`IsActive = false`).

## 6. State management

| Kind of state | Where it lives | How it survives |
| --- | --- | --- |
| Business data (users, customers, products, orders, audit) | SQL Server / Azure SQL | Durable relational storage; written through a single `DbContext` per request |
| Cart in progress (an order with status `Draft`) | SQL Server (`Orders` + `OrderItems`) | A draft is an order row owned by a customer; it can be reopened in a later HTTP session until it is submitted |
| Authentication session | Client holds the JWT + refresh token; server stores only refresh-token hashes | Access token is stateless (15 min); the refresh token rotates at each use (7 days), and the family is revoked on reuse or logout. Sessions therefore survive API restarts and scale-out without sticky sessions (`clientAffinityEnabled: false`) |
| User identity for the current request | `HttpContext.User` claims mapped to `CurrentUser` (`Security/CurrentUser.cs`) | Scoped per request; no server-side session object |
| Catalogue reads and order statistics | Cache (`ICacheService`) + HTTP output cache | Rebuilt on demand from the database; a version key (`catalog:version`) invalidates the catalogue atomically without flushing Redis |
| Optimistic concurrency | `RowVersion` on `Product` and `Order` | A conflicting concurrent update throws `DbUpdateConcurrencyException`, surfaced as HTTP 409 |
| Transactional consistency | `CreateExecutionStrategy()` + `BeginTransactionAsync` in `ApproveAsync`/`CancelAsync` | Stock movements and order status change commit together or not at all |

Because the application is stateless between requests (no in-memory session state is required for
correctness), it can run on multiple App Service instances behind the load balancer without sticky
sessions.

## 7. Key design decisions

- **Thin controllers, rich services.** Controllers validate routing/authorization and delegate to
  services (`OrderService`, `ProductService`, ...) which own business rules, cache invalidation and
  audit logging. This made the rules testable without HTTP.
- **ProblemDetails everywhere.** Errors are machine-readable (`code` such as `insufficient_stock`,
  `username_taken`, `validation_failed`) with the same envelope from middleware, authentication
  challenges, rate limiter rejections and model validation.
- **Cache is an optimization, never the source of truth.** Every cached catalogue value is rebuilt
  from SQL on a miss; statistics are cached for at most 30 seconds.
- **Deployment through a staging slot.** The CD pipeline never deploys directly to production: it
  deploys to the `staging` slot, smoke-tests it, and swaps only on success, with automatic swap-back
  on failure.
