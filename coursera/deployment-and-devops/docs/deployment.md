# OrderFlow API - Deployment guide

## 1. Local development

Prerequisites: .NET 8 SDK, Docker Desktop / Docker Engine with Compose v2, `curl`, `jq`.

```bash
# 1. Start SQL Server (and optionally Redis) and create .env from .env.example
scripts/setup-local.sh              # add --with-redis for the Redis profile

# 2. Run the API (Development environment, demo seed enabled)
dotnet run --project src/OrderFlow.Api
# API:        http://localhost:5190
# Swagger UI: http://localhost:5190/swagger
# Health:     http://localhost:5190/health/ready

# 3. Run the tests
dotnet test tests/OrderFlow.Tests/OrderFlow.Tests.csproj
```

Demo accounts created in Development (usernames `admin`, `manager`, `customer1`; passwords from the
`Seed` section of `src/OrderFlow.Api/appsettings.Development.json`, fake local values only).

Environment overrides use standard ASP.NET Core configuration: for example
`ConnectionStrings__DefaultConnection`, `Jwt__Key`, `Cache__RedisEnabled`.

## 2. Database schema and migrations

The repository does not commit EF Core migrations. `Data/DbSeeder.cs` calls
`Database.MigrateAsync()` when migrations exist and falls back to `EnsureCreatedAsync()` otherwise,
so a fresh database starts working immediately.

To adopt versioned migrations:

```bash
dotnet tool install --global dotnet-ef --version 8.*
dotnet ef migrations add InitialCreate --project src/OrderFlow.Api --output-dir Data/Migrations
```

Generate the migration in an environment that has the .NET SDK, commit it, and the same startup
path applies it on deployment. Schema changes in production should be reviewed and applied by an
administrator principal before the application is promoted.

## 3. Azure infrastructure (Bicep)

`infra/main.bicep` provisions one resource group:

| Resource | Purpose |
| --- | --- |
| Log Analytics workspace | Central log store (30 days dev, 90 days prod) |
| Application Insights | Request, dependency and exception telemetry (workspace-based) |
| Key Vault (RBAC, soft delete + purge protection) | Stores the JWT signing key, SQL connection string, Redis connection string, App Insights connection string |
| Azure SQL logical server + database | Entra ID-only authentication, TLS 1.2 minimum; geo-redundant backups in prod |
| Azure Cache for Redis | TLS-only distributed cache |
| App Service Plan (Linux) + Web App + `staging` slot | Runs the API; system-assigned managed identity on both site and slot |
| Diagnostic setting | App Service console/HTTP/platform logs and metrics to Log Analytics |
| Role assignment `Key Vault Secrets User` | Lets site and slot identities read Key Vault secrets |

### Deployment identity prerequisites

The identity that deploys the template needs:

1. `Contributor` (or `Owner`) on the target resource group and permission to create role assignments
   (`User Access Administrator` or `Owner`), and
2. **data-plane** permission to write secrets into the Key Vault it creates: `Key Vault Secrets Officer`
   on the vault. On the very first deployment, grant this to yourself (or the CI service principal)
   once the vault exists, then re-run the deployment.

### Entra ID administrator for Azure SQL

Azure SQL has no SQL login. The parameters `sqlEntraAdminObjectId` and `sqlEntraAdminLogin` must be
the object id (not the application id) and user principal name (or group name) of the Entra ID
identity that administers the database. The values in `dev.parameters.json` and
`prod.parameters.json` are placeholders (`REPLACE-WITH-...`).

### Manual deployment

```bash
az group create --name rg-orderflow-dev --location westeurope

az deployment group what-if \
  --resource-group rg-orderflow-dev \
  --template-file infra/main.bicep \
  --parameters infra/dev.parameters.json \
  --parameters sqlEntraAdminObjectId=<object-id> sqlEntraAdminLogin=<upn>

az deployment group create \
  --resource-group rg-orderflow-dev \
  --template-file infra/main.bicep \
  --parameters infra/dev.parameters.json \
  --parameters sqlEntraAdminObjectId=<object-id> sqlEntraAdminLogin=<upn>
```

The same flow runs from GitHub Actions with `infra-deploy.yml` (what-if by default, apply only when
the `apply` input is checked). It is triggered manually and uses OIDC, with the resource group name
taken from `AZURE_RESOURCE_GROUP_DEV` / `AZURE_RESOURCE_GROUP_PROD`.

### Database bootstrap (once per environment)

After the first infrastructure deployment, an Entra ID administrator must grant the App Service
managed identities access to the database. Connect as the Entra administrator and run
`scripts/bootstrap-database.sql` after replacing the example principal names
(`app-orderflow-dev` and `app-orderflow-dev/staging`).

```bash
sqlcmd -S <server>.database.windows.net -d sqldb-orderflow -G -U <admin-upn> -i scripts/bootstrap-database.sql
```

Remove `db_ddladmin` from both principals after the first successful start (the script contains the
commented statements).

## 4. CI/CD pipelines (GitHub Actions)

> **Activation note.** The workflow files live in `coursera/deployment-and-devops/.github/workflows/`
> because the course deliverable is confined to this folder. GitHub only reads workflows from the
> repository root `.github/workflows/`. To activate them, copy the five YAML files to
> `.github/workflows/` at the repository root (the paths filters and `working-directory` values
> already point at `coursera/deployment-and-devops`).

| Workflow | Trigger | Purpose |
| --- | --- | --- |
| `ci.yml` | push / PR touching this folder, manual | restore, build, 27 unit tests with coverage (XPlat collector), vulnerable package scan, Docker build check, Bicep compile, ShellCheck on scripts |
| `cd.yml` | push to `main` on `src/`, `tests/`, `scripts/`, manual | build + test, publish, deploy zip to the `staging` slot, smoke test, swap into production, verify production, swap back on failure |
| `infra-deploy.yml` | manual only | what-if preview or apply `infra/main.bicep` for `dev` or `prod` |
| `codeql.yml` | push / PR on `src/`, weekly schedule | CodeQL C# analysis (`security-extended`) |
| `nightly-maintenance.yml` | daily 03:00 UTC, manual | `/health/live` + `/health/ready` check, purge expired refresh tokens and old audit logs, optional Azure SQL point-in-time restore drill |

### Required GitHub configuration for `cd.yml`

Secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (OIDC federated app),
optional `SMOKE_USERNAME` / `SMOKE_PASSWORD` (an account used for the authenticated smoke checks).
Variables: `AZURE_RESOURCE_GROUP`. Create GitHub environments `dev` (and `staging` if used) so that
deployments can be protected by required reviewers.

The federated app registration needs `Website Contributor` on the App Service and `Reader` on the
resource group (and `Key Vault Secrets User` is not needed by the pipeline itself; the App Service
identities have it).

### Rollback

- Automatic: if the post-swap verification fails, `cd.yml` swaps the slots again, restoring the
  previous production build.
- Manual: `scripts/rollback.sh <resource-group>` swaps staging (which holds the previous production
  build) back into production after confirmation, then runs the health check. `scripts/deploy.sh`
  and `scripts/rollback.sh` are the CLI equivalents of the pipeline for operators.

## 5. Container deployment

`Dockerfile` is a multi-stage build (SDK 8 publish, `aspnet:8.0` runtime, non-root `$APP_UID`,
HTTP on port 8080). `docker-compose.yml` starts SQL Server 2022 and the API, with Redis behind the
`redis` profile. The API container reads `SQL_SA_PASSWORD`, `JWT_SIGNING_KEY` and optional
`APPLICATIONINSIGHTS_CONNECTION_STRING` from `.env` (copied from `.env.example`, fake values only).
The image can also be pushed to Azure Container Registry and the Web App switched to a container
deployment; the Bicep template currently deploys the framework-dependent zip package.

## 6. Configuration reference

| Setting | Default | Notes |
| --- | --- | --- |
| `ConnectionStrings:DefaultConnection` | placeholder | Required; Key Vault reference in Azure |
| `Jwt:Issuer` / `Jwt:Audience` | `OrderFlow.Api` / `OrderFlow.Client` | Token validation |
| `Jwt:Key` | empty | Required, 32+ characters, Key Vault reference in Azure |
| `Jwt:AccessTokenMinutes` / `Jwt:RefreshTokenDays` | 15 / 7 | Token lifetimes |
| `Jwt:ClockSkewSeconds` | 30 | Clock skew tolerance |
| `Order:TaxRate` / `FreeShippingThreshold` / `FlatShippingFee` | 0.077 / 500 / 25 | Pricing rules |
| `Order:MaxLinesPerOrder` / `MaxQuantityPerLine` | 50 / 1000 | Validation bounds |
| `Cache:RedisEnabled` | `false` | Switches to `RedisCacheService` |
| `Cache:RedisConnectionString` / `InstanceName` | empty / `orderflow:` | Redis connection and key prefix |
| `Cache:CatalogSeconds` / `ProductSeconds` / `OrderStatsSeconds` | 60 / 300 / 30 | Cache TTLs |
| `Security:MaxFailedLogins` / `LockoutMinutes` | 5 / 15 | Account lockout |
| `Security:AllowedOrigins` | `[]` | CORS origins; empty disables CORS |
| `Maintenance:RefreshTokenRetentionDays` / `AuditRetentionDays` | 30 / 180 | Purge job cutoffs |
| `Monitoring:StockCheckIntervalMinutes` | 5 | Low-stock background scan interval |
| `Seed:Enabled` | `false` | Demo data; `true` for non-prod environments only |
| `Seed:AdminPassword` / `ManagerPassword` / `CustomerPassword` | empty | Required in Production if seeding is enabled |
| `ApplicationInsights:ConnectionString` | empty | Enables telemetry export |

Secrets never appear in `appsettings.json`, parameter files or workflow YAML; they come from
environment variables locally and Key Vault references in Azure.
