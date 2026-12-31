# Reflection - building OrderFlow with GitHub Copilot

## 1. What was built and how Copilot was used

OrderFlow is a secure, cache-aware order management API on ASP.NET Core 8 and Entity Framework Core 8,
delivered with CI/CD pipelines, Bicep infrastructure, operational scripts, monitoring and tests. The
work was done in a Copilot-assisted loop: requirements were written down first (entities, order state
machine, pricing rules, endpoints, authorization matrix), then Copilot was asked to draft the
repetitive parts (DTOs, options classes, controllers, validators, xUnit tests, bash scripts, YAML,
Bicep skeletons), and every draft was reviewed against the requirements before being kept.

`docs/copilot/COPILOT_PLAYBOOK.md` records the prompt patterns and review checklist. The sections
below summarise what Copilot contributed, where it was wrong, and what was learned.

## 2. Where Copilot saved time

- **Scaffolding by convention.** Controllers with `[ProducesResponseType]` annotations, options
  classes with `SectionName` constants, request DTOs with DataAnnotations and the JSON configuration
  in `Program.cs` are conventional ASP.NET Core code; Copilot produced a usable first draft quickly.
- **Test enumeration.** Given the list of order invariants, Copilot proposed most of the 14
  `OrderServiceTests` scenarios (insufficient stock at approval, cancel releasing stock, cross-customer
  access forbidden, draft update after submission). A few edge cases were added manually: an order
  that exactly reaches the free-shipping threshold and a staff account acting without a `CustomerId`.
- **Repetitive shell and YAML plumbing.** Argument parsing, usage text, `set -euo pipefail`, OIDC
  login and `azure/webapps-deploy` steps are well-known patterns; Copilot drafted them and they were
  then tightened by hand (quoted variables, `--fail-with-body`, no masked failure in retry loops,
  no credentials in files).
- **Documentation structure.** Turning implementation notes into consistent Markdown documents
  (architecture, security, performance, deployment, monitoring) was faster with a draft, but every
  factual claim was checked against the code.

## 3. Challenges and how they were addressed

| Challenge | How it was addressed |
| --- | --- |
| Overselling stock when two approvals run concurrently | Replaced read-modify-write with a conditional set-based `ExecuteUpdateAsync` (`WHERE UnitsInStock >= quantity`) inside a transaction, checked affected row count, and added `RowVersion` optimistic concurrency tokens on `Product` and `Order` (HTTP 409 `concurrency_conflict` on lost updates) |
| EF Core retrying execution strategy rejected user transactions (`EnableRetryOnFailure` + `BeginTransactionAsync`) | `ApproveAsync` and `CancelAsync` now run their transaction inside `_db.Database.CreateExecutionStrategy().ExecuteAsync(...)`, clearing the change tracker before each attempt. Copilot's first suggestion ignored this incompatibility; the error text was then given to Copilot to explain the two valid fixes and the wrapper was chosen |
| Tests needed a relational engine, not the InMemory provider | Switched to EF Core SQLite in-memory because transactions and `ExecuteUpdateAsync` are exercised. SQLite has no server-generated `rowversion`, so `TestAppDbContext` overrides the mapping with `.IsConcurrencyToken().ValueGeneratedOnAdd().HasDefaultValueSql("randomblob(8)")` |
| Refresh token theft and replay | Refresh tokens are stored only as SHA-256 hashes and rotate on every use. Each rotation creates a new row in the same `FamilyId`; presenting a revoked token again revokes the whole family. Copilot's initial draft stored the token in plain text and had no rotation |
| User enumeration and brute force | Unknown usernames are verified against a dummy hash so timing matches a real verification; accounts lock after 5 failures for 15 minutes; login/refresh/logout are rate limited (10 requests/minute per IP via a named fixed-window policy) |
| Authorization leaks on customer data | Role policies alone were not enough: ownership checks were added in `OrderService` (403 on foreign orders), customer list queries are filtered in SQL before pagination, and creating an order for another customer's id is rejected |
| Cache staleness after catalogue writes | Versioned page keys: `catalog:version` is incremented on any product write, making every old page key unreachable at once, plus per-product keys and output-cache TTL. No `KEYS *` or flush is needed |
| Safe seeding in non-development environments | Seeding only runs in Development or when `Seed:Enabled=true`; outside Development the passwords must come from configuration, and in Production a missing value throws at startup instead of falling back to a default. The `prod` Bicep parameters force demo seeding off |
| Secrets in deployment | No secret in the repository: `.env.example` holds fake placeholders, `appsettings.json` holds empty values, Azure uses Key Vault references resolved through managed identities, Azure SQL is Entra-only, and GitHub Actions uses OIDC. The initial Copilot draft of `appsettings.Development.json` used realistic-looking values that were replaced by clearly fake ones |
| Zero-downtime deployment with rollback | `cd.yml` deploys to the `staging` slot, runs `smoke-test.sh` (health, anonymous catalogue, 401 check, optional authenticated checks), swaps slots, verifies production, and swaps back automatically on failure. `rollback.sh` performs the same reversal manually |
| Schema creation without committed migrations | `DbSeeder` runs `MigrateAsync` when migrations exist and `EnsureCreatedAsync` otherwise, so a fresh Azure SQL database works after the one-time managed-identity bootstrap script |

## 4. Where Copilot was wrong or risky

- It suggested `Serilog.Sinks.ApplicationInsights`; the extra sink was removed because console logs
  already flow to Log Analytics through App Service diagnostics and Application Insights collects
  requests, dependencies and exceptions. Fewer dependencies, same observability.
- It proposed the EF Core InMemory provider for tests, which would not have exercised transactions
  or `ExecuteUpdateAsync` and would have hidden real SQL issues.
- It produced a lost-update pattern for stock (`entity.UnitsInStock -= qty` then save) and a
  plain-text refresh token - both replaced (see table above).
- Some documentation drafts contained confident performance claims ("60 % faster") without any
  benchmark; all such numbers were removed. The performance document states what is implemented and
  that measurement is pending.
- Shell suggestions occasionally lacked strict error handling (`curl` without `--fail-with-body`,
  retry loops that swallowed failures, unquoted variables). These were corrected and ShellCheck runs
  in CI.

## 5. Verification status and honesty note

The code, tests, pipelines, infrastructure and scripts in this folder were written in a sandbox
without a .NET SDK, Azure subscription or Docker daemon, so:

- **Not executed here**: `dotnet build`, `dotnet test`, `docker build`, `az bicep build`,
  `shellcheck`, and every GitHub Actions workflow. They are defined to run in CI (`.github/workflows/ci.yml`)
  and the first activation of that pipeline is the first real compile and test run.
- **What is verified by construction here**: consistency of names, routes, JSON shapes and file
  references across code and documentation, absence of real secrets, and shell syntax review by
  reading. Static files (JSON, YAML, bash) can be syntax-checked with ordinary parsers.
- **What must be checked on first run**: package restore, nullable reference warnings, the exact
  health-check JSON shape consumed by the smoke test, and the Azure resource provider versions in
  `infra/main.bicep` (compile with `az bicep build` before `infra-deploy.yml`).

This honesty matters: an impressive README that claims passing tests and benchmark numbers that were
never observed is worse than a correct design with an explicit "to verify" list. The next practical
steps are to run `dotnet test`, activate `ci.yml`, then run `infra-deploy.yml` in what-if mode.

## 6. Lessons learned

- **Copilot accelerates shape, not invariants.** It writes a controller in seconds, but concurrency,
  transaction scope, authorization ownership and token lifecycle need explicit thought and review.
- **Error text plus context is the best prompt.** Pasting the exact EF Core exception and the
  surrounding snippet produced correct, specific explanations; vague "fix this" prompts produced
  plausible but wrong changes.
- **Tests are the contract.** Writing the invariants as SQLite-backed tests made both manual review
  and Copilot suggestions checkable; several suggestions were rejected because no test could observe
  their effect.
- **Security review belongs in the loop, not at the end.** Secrets, hashing, rotation, rate limiting
  and ownership were easier to get right when reviewed at each step than when audited afterwards.
- **DevOps is part of the feature.** Health probes, smoke tests, slot swaps, rollback, retention jobs
  and restore drills turn a working API into an operable service; Copilot helped draft each artefact
  faster once the operational requirement was stated precisely.
