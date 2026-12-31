# GitHub Copilot playbook - how Copilot was used on OrderFlow

This playbook records how GitHub Copilot was used while building the order management API and its
DevOps assets, and the rules that kept its output safe. `REFLECTION.md` at the repository root gives
the fuller narrative and what was accepted, corrected or rejected.

## 1. Where Copilot helped

| Area | Copilot contribution | Files |
| --- | --- | --- |
| Boilerplate and structure | initial scaffolding of DTOs, options classes, controllers and their attributes | `Dtos/*`, `Options/AppOptions.cs`, `Controllers/*` |
| Validation | first draft of the FluentValidation rules and regular expressions for SKU and password rules | `Validation/Validators.cs` |
| Debugging | explaining EF Core error messages (retrying execution strategy vs user transactions, SQLite not supporting `rowversion`) and proposing fixes | `Services/OrderService.cs`, `tests/OrderFlow.Tests/OrderServiceTests.cs` |
| Tests | generating test cases from requirements ("customer cannot cancel another customer's draft", "approve decrements stock and writes an audit row") and the in-memory SQLite fixture | `tests/OrderFlow.Tests/*.cs` |
| Scripts | drafting strict-mode bash scripts with `set -euo pipefail`, argument parsing and usage text | `scripts/*.sh`, `scripts/maintenance/*.sh` |
| Pipelines | GitHub Actions YAML drafts for .NET build/test, OIDC login, zip deploy, slot swap and rollback | `.github/workflows/*.yml` |
| Infrastructure | Bicep resource skeletons and parameter-file structure | `infra/main.bicep`, `infra/*.parameters.json` |
| Documentation | turning the implementation notes and the course rubric into structured Markdown sections | `README.md`, `docs/*.md` |

## 2. Where Copilot was not trusted blindly

Copilot suggestions are drafts. Every accepted suggestion had to pass a review:

1. **Compile-time and API accuracy.** Suggestions were checked against the actual package versions
   in `OrderFlow.Api.csproj` (EF Core 8.0.11, FluentValidation 11.9, .NET 8). For example, a
   suggested `Serilog.Sinks.ApplicationInsights` package was removed because the console sink plus
   Application Insights request telemetry already covers the need without another dependency.
2. **Security review.** Copilot's first draft of the login path did not equalise timing for unknown
   users and stored refresh tokens in plain text. Both were changed: a dummy hash verification runs
   for unknown usernames, and only the SHA-256 hash of the refresh token is persisted with a family
   id for reuse detection.
3. **Data-integrity review.** Copilot first proposed reading `Product.UnitsInStock` into memory,
   subtracting the quantity and saving. That is a lost-update race under concurrent approvals. It
   was replaced by a conditional `ExecuteUpdateAsync` inside a transaction plus `RowVersion`
   optimistic concurrency.
4. **Retry-strategy correctness.** A Copilot explanation that "transactions just work with
   EnableRetryOnFailure" is wrong: EF Core throws when a user-initiated transaction is not wrapped
   in the execution strategy. `ApproveAsync` and `CancelAsync` were rewritten to run inside
   `CreateExecutionStrategy().ExecuteAsync(...)`.
5. **Test fixture realism.** Copilot initially suggested the EF Core InMemory provider. It was
   replaced by SQLite in-memory because the tests exercise transactions and `ExecuteUpdateAsync`,
   which the InMemory provider does not support faithfully. A `TestAppDbContext` overrides the
   SQL Server `rowversion` mapping (`randomblob(8)`) because SQLite has no server-generated
   rowversion.
6. **Shell and YAML hygiene.** Copilot scripts sometimes used unquoted variables, `curl` without
   `--fail-with-body`, or real-looking placeholder credentials. The final versions use strict mode,
   quote every variable, fail on HTTP errors, and contain only clearly fake placeholders. No secret
   value appears in any committed file.
7. **No invented numbers.** Copilot's documentation drafts occasionally contained confident
   benchmark claims ("reduces latency by 60%"). Those were removed because no measurement was made;
   `README.md` and `docs/performance.md` say explicitly what is implemented and what still needs to
   be measured.

## 3. Reusable prompt patterns

Prompts that worked well, and why:

- **Scoped generation with constraints:**
  "Write a bash script `scripts/health-check.sh` for an ASP.NET Core API exposing `/health/live` and
  `/health/ready` returning ProblemDetails JSON. Requirements: `set -euo pipefail`, no hard-coded
  credentials, `curl` must not mask failures, exit non-zero on non-200, print each health check
  status. Reply with the script only."
- **Ask for failure modes first:**
  "List the concurrency risks in this order approval code before proposing changes." This produced
  the oversell scenario and led to the conditional UPDATE.
- **Explain an error, not a fix:**
  "Explain why EF Core throws 'The configured execution strategy SqlServerRetryingExecutionStrategy
  does not support user-initiated transactions' and list the two valid fixes." Then the fix was
  chosen deliberately.
- **Generate tests from invariants:**
  "Here are the order status transitions and stock rules. Produce xUnit tests using SQLite in
  memory that fail if stock goes negative, if a customer cancels another customer's order, or if a
  cancelled approved order does not restore stock."
- **Review my diff:**
  "Review this diff for security issues (authentication, authorization, input validation, secrets)
  and list findings with file and line, most severe first."

## 4. Review checklist applied to every Copilot suggestion

- [ ] Compiles conceptually against the exact package versions in the project file.
- [ ] No secret, token or personal data in code, comments, YAML or test fixtures.
- [ ] Input validated at the boundary; authorization checked in the service, not only the controller.
- [ ] Transactions and concurrency handled explicitly when stock or status changes.
- [ ] Errors are specific and logged; no swallowed exceptions.
- [ ] Tests cover the new behaviour or the fix.
- [ ] No unmeasured performance claim in comments or documentation.

## 5. Lessons

- Copilot is strongest on shape (scaffolding, attribute syntax, YAML keys, repetitive DTOs) and
  weakest on invariants (transactions, concurrency, authorization ownership). Spend review time in
  inverse proportion to how confident the suggestion sounds.
- Giving Copilot the exact error text and the relevant file snippet produced better answers than
  asking "why doesn't this work?".
- Scripts and workflows benefit from an explicit checklist because a small quoting bug in a deploy
  script surfaces only in production.
