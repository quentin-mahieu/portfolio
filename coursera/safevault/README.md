# SafeVault

SafeVault is a small, secure ASP.NET Core 8 web application and REST API for
storing sensitive records (financial notes, recovery codes, credentials notes).
It is the Capstone project of the course *Security and Authentication* and builds
on the three activities: secure input validation with SQL injection prevention,
authentication and role-based authorization with JSON Web Tokens, and debugging /
fixing SQL injection and cross-site scripting.

The project ships the application, the NUnit security test suite and a
standard-library-only Python mirror harness that executes the same security rules
on any machine with Python 3.

## Security controls at a glance

| Threat | Control | Where |
| --- | --- | --- |
| SQL injection | Parameterized SQL only (`@parameter`); LIKE wildcards escaped with `ESCAPE '!'` | `src/SafeVault.Web/Data/UserRepository.cs`, `Data/VaultRepository.cs` |
| Stored / reflected XSS | Allow-list validation, tag-stripping sanitizer (fixed point), HTML output encoding, CSP `script-src 'self'`, client code uses `textContent` only | `Security/InputValidator.cs`, `Controllers/VaultController.cs`, `wwwroot/app.js`, `Security/SecurityHeadersMiddleware.cs` |
| Password theft | bcrypt (work factor 12) with per-password random salt; never stored or logged in plaintext | `Security/PasswordHasher.cs`, `Services/AuthService.cs` |
| Account enumeration | Generic login error for both unknown user and wrong password; dummy hash check equalizes timing | `Services/AuthService.cs` |
| Broken authentication | JWT HMAC-SHA256, key from configuration or `SAFEVAULT_JWT_KEY` (>= 32 bytes, never committed), issuer/audience/signature/lifetime validated | `Security/JwtTokenService.cs`, `Program.cs` |
| Broken access control | `[Authorize(Roles = "Admin")]` on admin endpoints, `[Authorize]` on vault endpoints, `[AllowAnonymous]` only on register/login, self-registration always `User` | `Controllers/AdminController.cs`, `Controllers/VaultController.cs`, `Security/Roles.cs` |
| IDOR | Every vault query scoped by the authenticated user id from the JWT (`WHERE OwnerID = @ownerId`) | `Data/VaultRepository.cs` |
| Missing headers | `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, Content-Security-Policy | `Security/SecurityHeadersMiddleware.cs` |
| Weak input validation | Username allow-list `^[A-Za-z0-9._-]{3,32}$`, strict email (bare address, dotted domain, length <= 254), strong password (12-128 chars, upper + lower + digit + symbol) | `Security/InputValidator.cs` |

## Repository layout

```
coursera/safevault/
  README.md
  REFLECTION.md                       # vulnerabilities, fixes, Copilot contribution
  docs/SECURITY_FIXES.md              # vulnerable baseline vs fixed code
  scripts/verify_security.py          # executable stdlib-only mirror harness (40 tests)
  src/SafeVault.Web/
    Program.cs                        # DI, JWT bearer authentication, pipeline
    appsettings.json                  # no secrets: issuer, audience, expiry, database path
    Models/User.cs                    # User, VaultRecord, request DTOs
    Security/InputValidator.cs        # validation, sanitization, HTML encoding
    Security/PasswordHasher.cs        # bcrypt hashing and verification
    Security/JwtTokenService.cs       # token creation + TokenValidationParameters
    Security/Roles.cs                 # role constants and access decisions
    Security/SecurityHeadersMiddleware.cs
    Data/Database.cs                  # SQLite schema (Users, VaultRecords)
    Data/UserRepository.cs            # parameterized user queries
    Data/VaultRepository.cs           # parameterized, owner-scoped vault queries
    Services/AuthService.cs           # register / login orchestration
    Controllers/AuthController.cs     # POST /api/auth/register, /api/auth/login
    Controllers/VaultController.cs    # /api/vault CRUD, search, HTML preview
    Controllers/AdminController.cs    # /api/admin/dashboard, role management
    wwwroot/webform.html              # hardened registration form
    wwwroot/app.js                    # fetch + textContent (no innerHTML)
  tests/SafeVault.Tests/
    SafeVault.Tests.csproj            # NUnit 4 + Microsoft.NET.Test.Sdk
    TestInputValidation.cs            # TestForSQLInjection, TestForXSS, username/email/password
    TestSqlInjectionPrevention.cs     # payloads against lookups, login, search, DROP TABLE
    TestXssPrevention.cs              # sanitizer and encoder
    TestAuthentication.cs             # hashing, login, JWT validation, tampering
    TestAuthorizationRbac.cs          # attributes, roles, IDOR owner scoping
```

## How to run the tests

### 1. Python mirror harness (no dependency, runs everywhere)

Requires Python 3.10+. Nothing to install.

```bash
python3 -I scripts/verify_security.py -v
```

The harness re-implements the same security rules with the standard library only
(`sqlite3`, `hashlib.pbkdf2_hmac`, `hmac`, `html`, `re`) and checks them against
real SQLite databases and real HMAC-SHA256 tokens. Password hashing uses
PBKDF2-HMAC-SHA256 (600,000 iterations, 16-byte random salt) in the mirror because
`bcrypt` is not part of the standard library; the C# application uses bcrypt.

Last execution of this repository (Python 3.15.3, macOS, 2026-12-31):

```
$ python3 -I scripts/verify_security.py -v
...
test_admin_role_travels_in_the_token (__main__.AuthenticationTests...) ... ok
...
----------------------------------------------------------------------
Ran 40 tests in 1.694s

OK
```

Tests cover: allow-list username validation, strict email validation, password
strength, HTML sanitization to a fixed point and output encoding, SQL injection
payloads (`' OR '1'='1`, `admin' --`, `'; DROP TABLE Users; --`) against user
lookups, login, registration and vault search, LIKE wildcard escaping, salted
password hashing, duplicate registration, generic login errors, JWT validation
(signature, issuer, audience, expiry, tampered token, wrong key, short key),
role checks for the admin dashboard and role management, and owner-scoped vault
access (IDOR).

### 2. NUnit test suite (.NET 8 SDK required)

```bash
dotnet test tests/SafeVault.Tests/SafeVault.Tests.csproj --verbosity normal
```

The five test fixtures mirror the same checks against the real C# classes and a
temporary SQLite database per test. The application and its tests were written
without a .NET SDK on the authoring machine, so `dotnet test` has not been
executed there yet; build and run it on any machine with the .NET 8 SDK.

## How to run the application

Requirements: .NET 8 SDK. Dependencies are restored by NuGet: `BCrypt.Net-Next`
4.0.3, `Microsoft.AspNetCore.Authentication.JwtBearer` 8.0.8 and
`Microsoft.Data.Sqlite` 8.0.8.

```bash
# The signing key is never stored in the repository (minimum 32 bytes).
export SAFEVAULT_JWT_KEY="$(openssl rand -base64 48)"

# Optional: database file location (default: safevault.db in the working folder)
export SAFEVAULT_DB_PATH="safevault.db"

dotnet run --project src/SafeVault.Web
```

The SQLite schema is created on first start. The registration form is served at
`/webform.html`.

### API

| Method | Route | Access | Purpose |
| --- | --- | --- | --- |
| `POST` | `/api/auth/register` | anonymous | Create an account (always role `User`) |
| `POST` | `/api/auth/login` | anonymous | Exchange username or email + password for a JWT |
| `GET` | `/api/vault` | authenticated | List the caller's records |
| `POST` | `/api/vault` | authenticated | Create a record (title <= 120, content <= 2000 chars, sanitized) |
| `GET` | `/api/vault/{id}` | authenticated, owner | Read one record (404 for another user's record) |
| `GET` | `/api/vault/search?q=term` | authenticated, owner | Search title/content, wildcards escaped |
| `GET` | `/api/vault/{id}/preview` | authenticated, owner | HTML preview with encoded title and content |
| `GET` | `/api/admin/dashboard` | role `Admin` | List users (401 anonymous, 403 non-admin) |
| `PUT` | `/api/admin/users/{id}/role` | role `Admin` | Change a user's role (`Admin` or `User` only) |

Example session:

```bash
curl -X POST http://localhost:5000/api/auth/register \
  -H 'Content-Type: application/json' \
  -d '{"username":"alice","email":"alice@example.com","password":"Correct-Horse-7-Battery"}'

TOKEN=$(curl -s -X POST http://localhost:5000/api/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"alice","password":"Correct-Horse-7-Battery"}' | jq -r .token)

curl -X POST http://localhost:5000/api/vault \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"title":"Bank account","content":"IBAN and PIN"}'

curl -H "Authorization: Bearer $TOKEN" http://localhost:5000/api/vault/search?q=Bank
```

Expected access decisions: anonymous requests to `/api/vault/*` or
`/api/admin/*` return `401`; an authenticated `User` calling `/api/admin/dashboard`
returns `403`; requesting a vault record that belongs to another user returns `404`.

## How the rubric criteria are covered

| Criterion (5 points each) | Evidence in this repository |
| --- | --- |
| 1. GitHub repository with the secured code and tests from the three activities | This folder (application in `src/SafeVault.Web`, tests in `tests/SafeVault.Tests` and `scripts/verify_security.py`) |
| 2. Used Copilot for secure input validation and SQL injection prevention | `Security/InputValidator.cs` (allow-list regex, strict email, password policy, fixed-point sanitizer), `Data/UserRepository.cs`, `Data/VaultRepository.cs` (parameterized queries, LIKE escaping); tests `TestInputValidation.cs`, `TestSqlInjectionPrevention.cs`; reviewed suggestions in `REFLECTION.md` |
| 3. Used Copilot for authentication and authorization including RBAC | `Security/PasswordHasher.cs` (bcrypt), `Security/JwtTokenService.cs` (validated HMAC-SHA256 tokens), `Security/Roles.cs`, `[Authorize(Roles = Roles.Admin)]` in `Controllers/AdminController.cs`, `[Authorize]` in `Controllers/VaultController.cs`; tests `TestAuthentication.cs`, `TestAuthorizationRbac.cs` |
| 4. Debugged and resolved SQL injection and XSS vulnerabilities | Fixed code in `Data/UserRepository.cs`, `Data/VaultRepository.cs`, `Controllers/VaultController.cs` (`Preview` encodes title and content), `Security/InputValidator.cs`, `Security/SecurityHeadersMiddleware.cs` (CSP), `wwwroot/app.js` (`textContent`); before/after in `docs/SECURITY_FIXES.md`; tests `TestSqlInjectionPrevention.cs`, `TestXssPrevention.cs` |
| 5. Generated and executed security tests | NUnit fixtures in `tests/SafeVault.Tests/` (input validation with `TestForSQLInjection` and `TestForXSS`, SQLi, XSS, authentication, RBAC) and the executed stdlib harness `scripts/verify_security.py` (40 tests, output above) |
| 6. Brief summary of vulnerabilities, fixes and Copilot contribution | `REFLECTION.md` and the submission summary |

## Configuration notes

- `Jwt:Key` is deliberately absent from `appsettings.json`. Provide it through
  `SAFEVAULT_JWT_KEY` or `dotnet user-secrets`. `JwtTokenService` throws
  `InvalidOperationException` at startup when the key is missing or shorter than
  32 bytes.
- `Database:Path` / `SAFEVAULT_DB_PATH` selects the SQLite file (default
  `safevault.db`). Never point a production instance at a file inside the web root.
- Registration self-service only creates `User` accounts. The first `Admin` must
  be promoted by an existing administrator (or by an operator with direct access
  to the database during initial setup).
