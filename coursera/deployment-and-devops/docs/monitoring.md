# OrderFlow API - Monitoring, maintenance and operations

## 1. Health endpoints

Both endpoints are anonymous and excluded from authentication so App Service health checks and
external monitors can call them:

| Endpoint | Tags evaluated | Healthy / Degraded | Unhealthy |
| --- | --- | --- | --- |
| `GET /health/live` | `live` (self check: the process responds) | 200 | 503 |
| `GET /health/ready` | `ready` (`AppDbContext` check on SQL Server + `CacheHealthCheck` probe on the cache) | 200 | 503 |

`/health/ready` returns JSON with the overall status, total duration and one entry per check
(`name`, `status`, `durationMs`, `description`). `CacheHealthCheck` performs a set/get/remove probe
through `ICacheService`; an unreachable cache yields `Degraded` (the API still works against SQL).

App Service health check path is set to `/health/ready` in `infra/main.bicep`; instances failing it
are replaced by the platform.

## 2. Logs

- **Structured application logs** through Serilog (`Program.cs`): console sink with a readable
  template, `FromLogContext` enrichment, request logging (`UseSerilogRequestLogging`, one line per
  request with method, path, status code and elapsed time). Levels: `Information` by default,
  `Warning` for `Microsoft.AspNetCore`, `Debug` in Development (EF Core SQL command logging at
  `Information` locally only).
- **Log destinations**: App Service console output is forwarded to Log Analytics through the
  diagnostic setting created by Bicep (`AppServiceConsoleLogs`, `AppServiceHTTPLogs`,
  `AppServiceAppLogs`, `AppServicePlatformLogs`). Local runs write to stdout.
- **What is never logged**: passwords, refresh tokens, JWT values, raw request bodies for auth
  endpoints, connection string secrets. `GlobalExceptionHandlingMiddleware` logs the exception with
  its stack trace server-side and returns a generic message to the client outside Development.
- **Correlation**: each ProblemDetails response carries `traceId` equal to
  `HttpContext.TraceIdentifier`, so a user-reported error can be found in the logs.

Example KQL queries in Log Analytics:

```kusto
// HTTP errors over the last 24 hours
AppServiceHTTPLogs
| where TimeGenerated > ago(24h)
| where ScwStatus >= 400
| summarize count() by ScStatus, CsUriStem
| order by count_ desc

// Failed logins (metric in App Insights, structured log here)
AppServiceConsoleLogs
| where TimeGenerated > ago(24h)
| where ResultDescription has "Login failed"
| project TimeGenerated, ResultDescription
```

## 3. Metrics and telemetry

`Telemetry/OrderFlowMetrics.cs` defines a .NET `Meter` named `OrderFlow.Api`:

| Instrument | Type | Meaning |
| --- | --- | --- |
| `orderflow.orders.status_changes` | Counter | Order status transitions, tagged with the target status |
| `orderflow.orders.value` | Histogram (EUR) | Total amount of newly created orders |
| `orderflow.auth.login_failures` | Counter | Failed login attempts (possible brute force indicator) |
| `orderflow.catalog.cache_invalidations` | Counter | Catalogue cache invalidations |
| `orderflow.catalog.low_stock_products` | Observable gauge | Active products at or below their reorder level |

`AddMetrics()` plus `AddApplicationInsightsTelemetry()` in `Program.cs` export these instruments,
together with standard ASP.NET Core request metrics (rate, latency, error rate), to Application
Insights. `ApplicationInsights:ConnectionString` comes from Key Vault in Azure and is empty locally
(telemetry disabled, no outbound calls).

Suggested Application Insights alerts (to be created in Azure Monitor or via `az monitor`):

- `requests/failed` > 5 in 5 minutes on the production App Service;
- `requests/duration` p95 > 1 s for 10 minutes;
- `orderflow.auth.login_failures` > 50 in 5 minutes (credential stuffing);
- `orderflow.catalog.low_stock_products` > 0 evaluated hourly;
- availability test on `GET /health/ready` from two regions, alert on 2 consecutive failures.

## 4. Background monitoring: low stock

`Services/StockAlertService.cs` is a `BackgroundService` started by
`AddHostedService<StockAlertService>()`:

- waits 15 seconds after startup, then runs on an interval of `Monitoring:StockCheckIntervalMinutes`
  (default 5, minimum 1);
- creates a scope, queries active products where `UnitsInStock <= ReorderLevel` (covered by the
  filtered index `IX_Products_LowStock`), updates the `orderflow.catalog.low_stock_products` gauge
  and writes a structured warning per SKU (`Low stock for {Sku}: {UnitsInStock} units left, reorder
  level {ReorderLevel}`);
- catches and logs exceptions so a transient database failure does not stop the host; the next tick
  retries.

## 5. Nightly maintenance workflow

`.github/workflows/nightly-maintenance.yml` runs every day at 03:00 UTC (and on demand):

1. `scripts/health-check.sh` - calls `/health/live` and `/health/ready`, prints each dependency
   status, exits non-zero on any non-200 code (the run turns red and GitHub notifies maintainers).
2. `scripts/maintenance/purge-expired-tokens.sh` - logs in as an Administrator account from GitHub
   secrets, verifies the role through `/api/auth/me`, then calls:
   - `POST /api/maintenance/purge-expired-refresh-tokens` - deletes tokens that expired, or that
     were revoked, more than `Maintenance:RefreshTokenRetentionDays` (30) ago;
   - `POST /api/maintenance/purge-old-audit-logs` - deletes audit rows older than
     `Maintenance:AuditRetentionDays` (180).
   Both use `ExecuteDeleteAsync`, are idempotent and return
   `{ operation, affectedRows, executedAtUtc }`. Audit rows are only removed by the retention policy;
   the application never updates or deletes them otherwise.
3. `backup-verify.sh` (only when `vars.ENABLE_BACKUP_VERIFY = 'true'`) - Azure SQL point-in-time
   restore drill: restores the database to a temporary `sqldb-orderflow-verify-<timestamp>` at
   `now - 5 minutes`, checks the restored DB status is `Online`, then deletes the temporary
   database. This proves backups are restorable, not just enabled.

Manual cache clear: `POST /api/maintenance/clear-cache` (Administrator) bumps the catalogue version
and removes the order statistics key; it is useful after a bulk catalogue import.

## 6. Application Insights and log retention

- Application Insights is workspace-based and writes into the Log Analytics workspace from Bicep.
- Retention: 30 days (dev), 90 days (prod) via `retentionInDays` on the workspace.
- Sampling and cost: default adaptive sampling applies; the nightly `affectedRows` and health
  results are visible in the Actions run history.

## 7. Operational runbook

| Symptom | First check | Action |
| --- | --- | --- |
| `/health/ready` returns 503 | JSON `checks` shows which dependency failed (`sql` or `cache`) | SQL: check Azure SQL status/firewall and managed identity role; cache: if Redis is down the cache check is `Degraded` and requests still work against SQL |
| Login works but every call returns 401 | `Jwt:Key` changed (infra redeploy without stable `jwtSigningKey`) | Pass a stable `jwtSigningKey` secret to the infra deployment; affected users sign in again |
| 429 on `/api/auth/*` | Rate limiter `auth` (10 requests/minute per IP) | Expected under brute force; wait one minute or investigate the source IP in logs |
| 409 `concurrency_conflict` | Two clients edited the same product or order simultaneously | Client re-fetches and retries; no data corruption possible |
| 409 `insufficient_stock` | Stock changed between order submission and approval | Reorder or reduce quantity; order stays in its previous status |
| Pipeline fails after swap | `cd.yml` automatically swaps back | Check the Actions logs and Application Insights exceptions on the staging slot |
| Expired/rotated token reused | `refresh_token_reuse` 401 | The token family is already revoked; the user must sign in again; investigate if unexpected |
| Low stock noise | `orderflow.catalog.low_stock_products` | Adjust `ReorderLevel` on products or restock through `POST /api/products/{id}/restock` |
