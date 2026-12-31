# OrderFlow - Secure Order Management API (ASP.NET Core 8, EF Core 8, Azure DevOps assets)

OrderFlow is a back-end order management API for a small B2B distributor, built with **ASP.NET Core 8**
and **Entity Framework Core 8** on **SQL Server / Azure SQL**. It covers the full order lifecycle
with server-side pricing, stock reservation and an audit trail, a three-role access model, a
multi-layer caching strategy, and a complete delivery setup: GitHub Actions CI/CD, Bicep
infrastructure as code, smoke tests, health checks, scheduled maintenance and monitoring.

Repository folder: <https://github.com/quentin-mahieu/portfolio/tree/main/coursera/deployment-and-devops>

> Capstone deliverable for the "Deployment and DevOps" course (backend capstone peer review).
> Every file in this folder is self-contained and contains only fake placeholder values for secrets.

---

## 1. Project description and key features

### 1.1 Role of the API

The API is the single source of truth for:

- the product catalogue and stock levels (`/api/products`);
- customers and user accounts (`/api/customers`, `/api/users`);
- orders and their lifecycle (`/api/orders`);
- authentication and sessions (`/api/auth`).

A client (for example a single-page app or an ERP connector) authenticates, reads the catalogue and
manages orders through JSON endpoints. All business rules live on the server: price, tax, shipping,
who may see which order, and what transitions are legal.

### 1.2 Key features (detailed)

**Feature 1 - Order lifecycle with server-side pricing and stock reservation.**
An order starts as a `Draft` that a customer can edit until submission. The state machine is
`Draft -> Submitted -> Approved -> Shipped -> Delivered`, plus cancellation from `Draft`, `Submitted`
or `Approved`. Totals are computed by `PricingService` (subtotal, 7.7 % tax, free shipping above
500, otherwise a flat 25 shipping fee), stored on the order together with the timestamp of each
transition. Approving an order reserves stock through a conditional atomic decrement
(`ExecuteUpdateAsync`); cancelling an approved order releases it. Product name and unit price are
snapshotted into `OrderItem`, so later catalogue edits never rewrite history. Every status change
writes an append-only `AuditLog` row in the same transaction.

**Feature 2 - Authentication, role-based access control and ownership rules.**
Users authenticate with a username and password (PBKDF2 hash) and receive a short-lived JWT access
token (15 min) and a rotating refresh token (7 days). The refresh token is stored only as a SHA-256
hash; reusing an already-rotated token revokes the whole token family. Accounts lock after 5 failed
logins for 15 minutes. Three roles (`Customer`, `Manager`, `Administrator`) map to authorization
policies, and customer-owned resources are additionally protected by ownership checks in
`OrderService` (a customer can only read, edit and cancel their own orders; list queries are filtered
in SQL). Login, refresh and logout are rate limited per IP.

**Feature 3 - Fast and resilient catalogue reads.**
Catalogue endpoints are anonymous and read-heavy. A product by id is cached under
`catalog:product:{id}`; catalogue pages are cached under versioned keys
`catalog:page:v{n}:...`, where the version is stored in `catalog:version` and bumped on every
catalogue write. That invalidates every page atomically without flushing Redis. Anonymous HTTP GETs
for the catalogue are also covered by ASP.NET Core output caching (60 s, varies by query string).
Aggregate order statistics are cached for 30 s and invalidated on any order change. The cache sits
behind `ICacheService`, with an in-process `IMemoryCache` implementation for development and a
Redis implementation for Azure, selectable by configuration.

**Feature 4 - Operations and delivery.**
GitHub Actions pipelines (CI, CD with staging slot and automatic rollback, infrastructure, CodeQL,
nightly maintenance), Bicep infrastructure (App Service + staging slot, Entra-only Azure SQL, Redis,
Key Vault with managed identity, Log Analytics, Application Insights), health endpoints
(`/health/live`, `/health/ready`), structured logs, .NET metrics, a low-stock background monitor,
data retention jobs and a backup restore drill.

### 1.3 Technologies and tools

| Category | Tools |
| --- | --- |
| Language / runtime | C# 12, .NET 8, ASP.NET Core Web API |
| Data | Entity Framework Core 8.0.11, SQL Server / Azure SQL (Entra ID managed identity), SQLite in-memory for tests |
| Validation | DataAnnotations, FluentValidation 11.9.2, custom `ValidationFilterAttribute` |
| Security | JWT Bearer (HMAC-SHA256), role policies, PBKDF2 `PasswordHasher<User>`, rate limiter, security headers middleware, HSTS |
| Caching | `IMemoryCache`, `IDistributedCache` + StackExchange.Redis 8.0.11, output caching |
| Observability | Serilog, `System.Diagnostics.Metrics`, Application Insights, Log Analytics, health checks |
| API docs | Swashbuckle 6.8.1 (OpenAPI + Swagger UI in Development) |
| Tests | xUnit 2.9, EF Core SQLite provider, coverlet coverage collector |
| DevOps | GitHub Actions (OIDC), Azure Bicep, Azure CLI scripts, Docker multi-stage build, Docker Compose, ShellCheck, CodeQL |
| AI assistance | GitHub Copilot for scaffolding, debugging and drafting scripts/pipelines/tests (see `docs/copilot/COPILOT_PLAYBOOK.md` and `REFLECTION.md`) |

---

## 2. Architecture overview

```
Client ──HTTPS──> App Service (production slot / staging slot)
                     │  SecurityHeaders -> GlobalExceptionHandling -> Serilog request log
                     │  -> HSTS/HTTPS redirect -> Response compression -> CORS
                     │  -> Output cache -> Rate limiter -> AuthN (JWT) -> AuthZ (policies)
                     │  -> Controllers -> Services -> AppDbContext ──> Azure SQL (managed identity)
                     │                              │
                     │                              ├──> ICacheService (Memory or Redis)
                     │                              └──> OrderFlowMetrics (Meter "OrderFlow.Api")
                     └──> Key Vault (secrets, via managed identity), Application Insights + Log Analytics
```

Project layers:

- **Controllers** (`src/OrderFlow.Api/Controllers`) - routing, authorization attributes, HTTP shapes.
- **Services** (`src/OrderFlow.Api/Services`) - business rules, status transitions, stock, audit,
  cache invalidation, token rotation.
- **Data** (`src/OrderFlow.Api/Data`) - `AppDbContext` mapping, indexes, constraints, compiled query,
  seeder.
- **Cross-cutting** - middleware, validation filter, options, caching abstractions, telemetry.

Detailed design: [`docs/architecture.md`](docs/architecture.md).

---

## 3. Business logic, data model and API design

### 3.1 Data models and relationships

- `Customer 1 - * Order`, `Order 1 - * OrderItem`, `Product 1 - * OrderItem`
- `Customer 1 - * User` (optional link, used for Customer accounts), `User 1 - * RefreshToken`
- `AuditLog` is append-only and has no foreign key, so history survives account deletions.

Key model rules: unique `Username`, `Sku`, `OrderNumber`, `TokenHash`; `UnitsInStock >= 0` and
`UnitPrice > 0` check constraints; `RowVersion` optimistic concurrency tokens on `Product` and
`Order`; indexes on catalogue filters, `(CustomerId, Status, CreatedAtUtc)`, `(Status, CreatedAtUtc)`,
a filtered low-stock index, token lookup by hash and family, and audit lookups.

### 3.2 Order rules

| From | Event | To | Side effects |
| --- | --- | --- | --- |
| - | create (`POST /api/orders`) | `Draft` | pricing, temporary number then `ORD-{yyyy}-{id:D6}`, audit |
| `Draft` | update (`PUT /api/orders/{id}`) | `Draft` | lines replaced, pricing recomputed, audit |
| `Draft` | submit | `Submitted` | stock availability checked (not reserved yet) |
| `Submitted` | approve (Manager/Admin) | `Approved` | **stock reserved atomically**, audit |
| `Approved` | ship (Manager/Admin) | `Shipped` | audit |
| `Shipped` | deliver (Manager/Admin) | `Delivered` | audit |
| `Draft`, `Submitted` | cancel | `Cancelled` | audit |
| `Approved` | cancel | `Cancelled` | **stock released atomically**, audit (staff only) |

Illegal transitions return HTTP 409 with code `invalid_transition`; insufficient stock returns 409
`insufficient_stock`; a concurrent edit lost the race returns 409 `concurrency_conflict`.

### 3.3 API design (controllers and routes)

| Method and route | Auth / policy | Purpose |
| --- | --- | --- |
| `POST /api/auth/login` | anonymous, rate limited | returns access token + refresh token |
| `POST /api/auth/refresh` | anonymous, rate limited | rotates the refresh token |
| `POST /api/auth/logout` | anonymous, rate limited | revokes the refresh token (204) |
| `GET /api/auth/me` | authenticated | current identity (`id`, `username`, `role`, `customerId`) |
| `GET /api/products?category=&search=&page=&pageSize=` | anonymous, output cache | paged catalogue |
| `GET /api/products/{id}` | anonymous, output cache | product detail |
| `POST /api/products` | `ManagerOrAdmin` | create product (201) |
| `PUT /api/products/{id}` | `ManagerOrAdmin` | update product |
| `POST /api/products/{id}/restock` | `ManagerOrAdmin` | add stock |
| `DELETE /api/products/{id}` | `AdminOnly` | deactivate product (204) |
| `GET /api/orders?page=&pageSize=&status=&customerId=&search=` | authenticated | paged orders (customers see only their own) |
| `GET /api/orders/{id}` | authenticated + ownership | order detail |
| `GET /api/orders/stats` | `ManagerOrAdmin` | cached aggregates |
| `POST /api/orders` | authenticated | create draft order (201) |
| `PUT /api/orders/{id}` | authenticated + ownership | update draft |
| `POST /api/orders/{id}/submit` / `cancel` | authenticated + ownership | lifecycle |
| `POST /api/orders/{id}/approve` / `ship` / `deliver` | `ManagerOrAdmin` | staff lifecycle |
| `GET /api/customers`, `GET /api/customers/{id}` | `ManagerOrAdmin` | customers |
| `POST /api/customers`, `PUT /api/customers/{id}` | `ManagerOrAdmin` | customer maintenance |
| `GET /api/users`, `POST /api/users` | `AdminOnly` | user administration |
| `POST /api/maintenance/purge-expired-refresh-tokens` | `AdminOnly` | retention job |
| `POST /api/maintenance/purge-old-audit-logs` | `AdminOnly` | retention job |
| `POST /api/maintenance/clear-cache` | `AdminOnly` | invalidate catalogue and stats caches (204) |
| `GET /health/live`, `GET /health/ready` | anonymous | probes |

All errors use RFC 7807 `application/problem+json` with a machine-readable `code` and a `traceId`.
Validation errors return `ValidationProblemDetails` with per-field messages. See
`docs/architecture.md` for the full pipeline order.

---

## 4. Security

- **Authentication**: PBKDF2 password hashes (`PasswordHasher<User>`), JWT access tokens
  (HMAC-SHA256, issuer/audience validation, 15 min), rotating refresh tokens stored as SHA-256
  hashes with family reuse detection, logout revocation, account lockout after 5 failures for
  15 minutes, timing equalisation for unknown usernames, per-IP rate limiting on auth endpoints
  (10 requests/minute).
- **Role-based access control**: policies `AdminOnly` and `ManagerOrAdmin` on controllers plus
  authenticated-by-default; ownership checks in `OrderService` (`CurrentUser.CanAccessCustomer`) and
  SQL-filtered list queries so customers never see other customers' orders (403 rather than data on
  direct access).
- **Input validation**: DataAnnotations + FluentValidation validators (order lines 1..50, quantities
  1..1000, duplicate product rejection, SKU regex, password complexity, role/customer consistency) +
  `ValidationFilterAttribute` + database check constraints and unique indexes + EF Core LINQ only
  (no raw SQL concatenation).
- **Transport and headers**: HTTPS only, HSTS, TLS 1.2 minimum (App Service, SQL, Redis), security
  headers (`nosniff`, `DENY`, `no-referrer`, COOP, strict CSP), `no-store` on auth responses,
  explicit CORS origins only.
- **Secrets**: no secret in source, parameters or workflows; Key Vault references resolved by the
  App Service system-assigned managed identity with `Key Vault Secrets User`; Entra ID-only Azure
  SQL with managed-identity connection string; startup validation refuses missing or short `Jwt:Key`
  outside Development; `.env` is git-ignored with `.env.example` placeholders only.
- **Supply chain and delivery**: OIDC federated GitHub Actions (no cloud secret), CodeQL C# scan with
  `security-extended`, `dotnet list package --vulnerable --include-transitive` in CI, staging slot
  before production, generic error messages outside Development.

Full detail: [`docs/security.md`](docs/security.md).

---

## 5. Caching and state management

- **Caching** (see [`docs/performance.md`](docs/performance.md)): `ICacheService` single-flight
  `GetOrCreateAsync` with per-key `SemaphoreSlim`; `CatalogCache` with `catalog:version` key for
  atomic page invalidation and per-product keys with 300 s TTL; output cache policy `Catalog`
  (60 s, varies by `category`, `search`, `page`, `pageSize`); order statistics cached 30 s and
  invalidated on every order change; admin clear-cache endpoint.
- **State management**: durable state in SQL Server; an in-progress cart is a persisted `Draft`
  order (survives sessions and restarts); the authentication session is a stateless JWT plus a
  server-side rotating refresh-token record (hash, family, expiry, revocation), so sessions survive
  restarts and scale-out with no sticky sessions; per-request identity is derived from claims, not
  from server memory.
- **Performance**: `AsNoTracking` + DTO projections everywhere, pagination clamped to 100,
  compiled query for active products by id, set-based conditional `ExecuteUpdateAsync` stock
  movements inside a transaction, `ExecuteDeleteAsync` retention deletes, targeted composite and
  filtered indexes, optimistic concurrency (`rowversion`), retrying SQL execution strategy,
  Brotli/Gzip compression, low-stock background monitor with its own filtered index.

---

## 6. DevOps deliverables

| Path | What it is |
| --- | --- |
| `.github/workflows/ci.yml` | restore, build, tests + coverage, vulnerable package scan, Docker build check, Bicep compile, ShellCheck |
| `.github/workflows/cd.yml` | build/test, publish + zip, OIDC login, deploy to staging slot, smoke test, slot swap, post-swap verification, automatic swap-back on failure |
| `.github/workflows/infra-deploy.yml` | manual what-if / apply of Bicep for dev or prod |
| `.github/workflows/codeql.yml` | CodeQL C# static analysis (security-extended) |
| `.github/workflows/nightly-maintenance.yml` | health check, retention purge jobs, optional SQL restore drill |
| `infra/main.bicep`, `infra/dev.parameters.json`, `infra/prod.parameters.json` | infrastructure as code (Log Analytics, App Insights, Key Vault, Azure SQL Entra-only, Redis, App Service plan + web app + staging slot, diagnostics, RBAC) |
| `scripts/setup-local.sh` | local onboarding (checks tools, starts SQL Server/Redis containers) |
| `scripts/deploy.sh`, `scripts/rollback.sh` | manual CLI deployment to staging and swap-based rollback |
| `scripts/smoke-test.sh`, `scripts/health-check.sh` | post-deployment smoke test and health check |
| `scripts/maintenance/purge-expired-tokens.sh` | authenticated call to the retention endpoints |
| `scripts/maintenance/backup-verify.sh` | Azure SQL point-in-time restore drill |
| `scripts/bootstrap-database.sql` | one-time grant of database roles to the managed identities |
| `Dockerfile`, `docker-compose.yml`, `.dockerignore`, `.env.example`, `.gitignore` | containerised local stack, fake placeholder env template |
| `docs/architecture.md`, `docs/security.md`, `docs/performance.md`, `docs/deployment.md`, `docs/monitoring.md` | detailed design and operations docs |
| `docs/copilot/COPILOT_PLAYBOOK.md`, `REFLECTION.md` | GitHub Copilot usage, review rules, lessons learned |

**Activation notes**

- GitHub only reads workflows from the repository root `.github/workflows/`. The five YAML files
  live inside this folder so the course deliverable stays self-contained: copy them to the root
  `.github/workflows/` to enable them. Their `paths` filters and `working-directory` values already
  target `coursera/deployment-and-devops`.
- Required GitHub secrets/variables per workflow are listed in [`docs/deployment.md`](docs/deployment.md)
  and at the top of each YAML file.
- EF Core migrations are not committed; startup uses `EnsureCreated` when no migrations exist. See
  `docs/deployment.md` section 2 for the `dotnet ef migrations add InitialCreate` command.
- Monitoring and operations runbook: [`docs/monitoring.md`](docs/monitoring.md).

---

## 7. Local development and tests

```bash
scripts/setup-local.sh            # creates .env (fake values), starts SQL Server container
dotnet run --project src/OrderFlow.Api
dotnet test tests/OrderFlow.Tests/OrderFlow.Tests.csproj
```

- API (Development): `http://localhost:5190`, Swagger UI at `/swagger`.
- Demo accounts when the Development seed is enabled: `admin` (Administrator), `manager` (Manager),
  `customer1` (Customer). Passwords come from the `Seed` section of
  `src/OrderFlow.Api/appsettings.Development.json` and are fake local values only.
- Test project: `tests/OrderFlow.Tests` (xUnit + SQLite in-memory) contains 27 tests:
  - `PricingServiceTests` (5) - tax, shipping threshold, rounding, multi-line totals;
  - `ValidatorTests` (8) - order, user and product validation rules;
  - `OrderServiceTests` (14) - draft creation, pricing, lifecycle with stock reservation, over-sell
    rejection, cancel/restock release, ownership and role enforcement, draft update rules,
    submission stock check, statistics.
- Verification status: the code and tests were authored in an environment without a .NET SDK, so
  the first real compile/test run is the CI workflow (`ci.yml`) once activated. No benchmark or test
  result is claimed beyond the test definitions themselves; see `REFLECTION.md`.

---

## 8. Rubric mapping (course peer-review criteria)

| Criterion | Where it is addressed |
| --- | --- |
| Identification and description of at least three key features | Section 1.2 above; implemented in `Services/`, `Controllers/`, `Caching/`, `Middleware/`, `.github/workflows/`, `infra/` |
| Analysis of important development challenges and how they were addressed | `REFLECTION.md` ("Challenges and how they were addressed"); `docs/performance.md` sections 3 and 4; `docs/copilot/COPILOT_PLAYBOOK.md` section 2 |
| How business logic, caching and state management were structured and implemented | Sections 3 and 5 above; `docs/architecture.md`; `Services/OrderService.cs`, `Services/PricingService.cs`, `Caching/CatalogCache.cs`, `Caching/CacheService.cs` |
| Security approach: authentication, RBAC, input validation | Section 4 above; `docs/security.md`; `Security/TokenService.cs`, `Services/AuthService.cs`, `Program.cs` (policies, rate limiter, JWT), `Validation/Validators.cs`, `Validation/ValidationFilterAttribute.cs`, `Services/OrderService.cs` (ownership), `infra/main.bicep` (Key Vault, managed identity, Entra-only SQL) |
| Performance optimisation: queries, caching, other techniques | Section 5 above; `docs/performance.md`; `Data/CompiledQueries.cs`, `Data/AppDbContext.cs` (indexes), `Services/OrderService.cs` (`ExecuteUpdateAsync`, concurrency, retry strategy), `Caching/*`, `Program.cs` (output cache, compression, response caching policy) |
| Use of Microsoft Copilot to debug/improve the code | `REFLECTION.md`; `docs/copilot/COPILOT_PLAYBOOK.md` |
| Scripts generated with Copilot, CI/CD pipelines, IaC, monitoring and maintenance | Section 6 above and all files under `scripts/`, `.github/workflows/`, `infra/`, `docs/monitoring.md` |

---

## 9. Known limitations

- No front-end or integration tests over HTTP (`WebApplicationFactory`) yet; the current tests cover
  services, pricing and validation with a real relational engine (SQLite in-memory).
- Rate limiting is per instance (in-memory); a multi-instance deployment would need a distributed
  limiter.
- Azure SQL and Key Vault use public endpoints restricted by firewall and RBAC; Private Endpoint +
  VNet integration is the planned production hardening.
- Redis is optional and disabled by default locally; the API works with the in-memory cache alone.
