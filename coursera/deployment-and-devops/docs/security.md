# OrderFlow API - Security approach

This document describes the security controls implemented in the code, where each one lives, and the
threat it addresses.

## 1. Authentication

- **Password storage.** Passwords are hashed with ASP.NET Core Identity's `PasswordHasher<User>`
  (PBKDF2 with HMAC-SHA512, per-password salt, iteration count embedded in the hash). The plain
  password is never stored or logged. On successful login, `PasswordHasher.VerifyHashedPassword`
  reports `SuccessRehashNeeded` when the hashing parameters are outdated and the hash is upgraded
  transparently (`Services/AuthService.cs`).
- **Short-lived access tokens.** `TokenService` issues JWT access tokens signed with HMAC-SHA256
  using `Jwt:Key` (validated at startup to be at least 32 characters). Tokens carry `iss`, `aud`,
  `sub`, `username`, `role` and `customerId`, and expire after `Jwt:AccessTokenMinutes` (default 15).
  The bearer handler sets `MapInboundClaims = false`, `NameClaimType = "username"` and
  `RoleClaimType = "role"` so claim mapping cannot be abused to change role interpretation.
- **Rotating refresh tokens.** Every login creates a random refresh token (stored only as its SHA-256
  hash in `RefreshTokens.TokenHash`, unique index). Each refresh rotates the token: the old row is
  revoked, `ReplacedByTokenHash` links to the new row and both share a `FamilyId`.
  **Reuse detection:** if a token that was already rotated or revoked is presented again, the whole
  family is revoked immediately (`ExecuteUpdateAsync` on `FamilyId`) and the caller receives 401 with
  code `refresh_token_reuse`. A stolen refresh token is therefore usable at most once before the
  legitimate family is invalidated.
- **Logout** revokes the presented refresh token (idempotent; no error if already revoked).
- **Account lockout.** After `Security:MaxFailedLogins` (5) consecutive failures the account is locked
  for `Security:LockoutMinutes` (15). Unknown usernames are verified against a dummy hash to
  equalise response time and avoid user enumeration through timing. Failed logins increment the
  `orderflow.auth.login_failures` metric.
- **Rate limiting.** The fixed-window limiter policy `auth` allows 10 requests per minute per client
  IP on `/api/auth/login`, `/api/auth/refresh` and `/api/auth/logout`; rejected calls return 429
  with `Retry-After` in ProblemDetails form. IPs are resolved through `UseForwardedHeaders`
  (restricted to the platform proxy headers) so the real client IP is used behind App Service.
- **401 / 403 coherence.** JWT challenge (`OnChallenge`) and forbidden (`OnForbidden`) events write
  ProblemDetails JSON instead of empty bodies, so clients always get the same error shape.

## 2. Authorization and role-based access control (RBAC)

Three roles are defined in `UserRole`: `Customer`, `Manager`, `Administrator`.

| Policy | Required role | Applied to |
| --- | --- | --- |
| `AdminOnly` | Administrator | `UsersController` (list/create users), `MaintenanceController` (purge jobs, cache clear) |
| `ManagerOrAdmin` | Manager or Administrator | `POST/PUT/DELETE /api/products`, `POST /api/products/{id}/restock`, `GET /api/orders/stats`, order `approve`, `ship`, `deliver`, all of `CustomersController` |
| Authenticated (default `[Authorize]`) | any signed-in user | `GET /api/orders`, `GET /api/orders/{id}`, `POST /api/orders`, `PUT /api/orders/{id}`, `submit`, `cancel`, `GET /api/auth/me` |

Policies are registered in `Program.cs` with `RequireRole`; role claims are issued only by
`TokenService` from the `User.Role` column.

**Resource-level authorization (ownership).** Role checks alone are not enough for customer data.
`Services/OrderService.cs` enforces:

- a `Customer` can only create an order for their own `CustomerId` claim (`EnsureCanAccessCustomer`);
  a mismatched `CustomerId` in the request body is rejected with 403;
- `GetOrderAsync` and `UpdateDraftAsync` call `EnsureCanView` / ownership checks and return **403**
  (not 404 or the data) when a customer requests another customer's order;
- a customer can cancel only their own order and only while it is `Draft` or `Submitted`; cancelling an
  approved order is forbidden for customers;
- staff endpoints are listed as `[Authorize(Policy = "ManagerOrAdmin")]`; a customer calling them gets 403
  before the service is entered;
- list queries are filtered in SQL: `GetOrdersAsync` adds `o.CustomerId == currentUser.CustomerId` for
  customer callers, so pagination counts cannot leak other customers' orders.

## 3. Input validation

Validation is layered so that malformed input is rejected before it reaches business logic:

1. **DataAnnotations** on request DTOs (`[Required]`, `[StringLength]`, `[Range]`, `[RegularExpression]`),
   for example SKU must match `^[A-Z0-9][A-Z0-9\-]{2,31}$`, prices are bounded `0.01 .. 1,000,000`.
2. **FluentValidation** validators in `Validation/Validators.cs` for cross-field and collection rules:
   order must contain between 1 and 50 lines, quantities 1..1000, no duplicate `ProductId` in one order,
   password complexity (upper, lower, digit, symbol, length 10..128), a `Customer` role user must have a
   `CustomerId` while staff must not.
3. **`ValidationFilterAttribute`** runs the FluentValidation validator for each action argument and
   returns a `ValidationProblemDetails` with per-field errors (HTTP 400, code `validation_failed`)
   before the action executes; it also short-circuits invalid `ModelState` from DataAnnotations.
4. **Database-level guarantees.** Check constraints (`CK_Products_UnitsInStock`, `CK_Products_UnitPrice`),
   unique indexes (username, SKU, order number, token hash), foreign keys with restricted deletes and
   string-to-enum conversion make corrupted states impossible even if a future code path forgets a rule.
5. **Parameterised data access only.** All queries use EF Core LINQ or compiled queries; there is no
   string-concatenated SQL anywhere in the code base, which removes SQL injection as a class.
6. **Business-rule validation in services** returns typed errors: insufficient stock → 409
   `insufficient_stock`; invalid state transition → 409 `invalid_transition`; duplicate username/SKU →
   409; forbidden ownership → 403.

## 4. Other protective measures

- **HTTPS and transport.** `httpsOnly: true` and `minTlsVersion: 1.2` on the App Service (Bicep), HSTS
  and `UseHttpsRedirection` outside Development, Azure SQL `minimalTlsVersion: 1.2`, Redis TLS-only
  (`enableNonSslPort: false`).
- **Security headers.** `SecurityHeadersMiddleware` sets `X-Content-Type-Options: nosniff`,
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Permissions-Policy`,
  `Cross-Origin-Opener-Policy: same-origin` and a strict `Content-Security-Policy`
  (`default-src 'none'; frame-ancestors 'none'; base-uri 'none'`). Auth endpoints add
  `Cache-Control: no-store`.
- **CORS.** Disabled unless `Security:AllowedOrigins` lists explicit origins; credentials are not
  allowed with a wildcard origin.
- **No secrets in source or images.** `appsettings.json` contains only empty values and a Microsoft
  Entra connection string without any password. Production values come from Key Vault references
  (`@Microsoft.KeyVault(...)`) resolved through the App Service system-assigned managed identity,
  which holds only the `Key Vault Secrets User` role. `Jwt:Key` has no default in Production: startup
  validation fails if it is missing or shorter than 32 characters. Local development uses the fake
  values in `appsettings.Development.json` and `.env.example` (git-ignored `.env`).
- **Azure SQL without SQL passwords.** The server is configured with Entra ID-only authentication
  (`azureADOnlyAuthentication: true`); the application connects with
  `Authentication=Active Directory Managed Identity`. The `sa` account does not exist in Azure.
  The managed identity has `db_datareader` / `db_datawriter`; `db_ddladmin` is granted only for the
  first schema creation and should be removed afterwards (`scripts/bootstrap-database.sql`).
- **Least-privilege CI/CD.** GitHub Actions authenticates to Azure with OpenID Connect federated
  credentials (no stored cloud secret). The deployment package is built once, scanned by CodeQL, and
  tested before any deployment.
- **Error handling without information leaks.** `GlobalExceptionHandlingMiddleware` returns a generic
  message for unhandled exceptions outside Development and logs the exception server-side with the
  trace id; stack traces are never returned to clients.
- **Seed safety.** Demo data is only created in Development or when `Seed:Enabled=true` on a
  non-Production environment; in Production a missing seed password throws at startup instead of
  falling back to a default. The `prod` Bicep parameters force `seedDemoData: false`.
- **Log hygiene.** Serilog request logging does not log request bodies or `Authorization` headers;
  tokens and passwords are never logged. `scripts/maintenance/purge-expired-tokens.sh` passes
  credentials through environment variables and never echoes them.

## 5. Known limitations and next steps

- No multi-factor authentication; the API is a back end for a first-party client, and adding MFA
  belongs in the identity provider (for example Entra External ID) rather than in this service.
- Access tokens cannot be revoked before expiry (15 minutes); reducing `AccessTokenMinutes` or moving
  to a token denylist are the usual trade-offs.
- Rate limiting is per instance in memory; with several instances a distributed limiter (Redis) would
  give exact global limits.
- `Key Vault` and Azure SQL are reachable over public endpoints restricted by firewall rules; a
  production hardening step is Private Endpoint + VNet integration for both.
