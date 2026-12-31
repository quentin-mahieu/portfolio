# User API - Simple CRUD API built with ASP.NET Core and GitHub Copilot

Peer-graded assignment for the course **"Back-End Development with .NET"** (Microsoft Full-Stack Developer specialization on Coursera): *"Project: Building a Simple API with Copilot"*.

A small, self-contained REST API that manages users: create, read, update and delete users, with data validation, a request-logging middleware, an API-key authentication middleware and consistent JSON error responses.

**Repository:** <https://github.com/quentin-mahieu/portfolio/tree/main/coursera/user-api>

---

## Overview

- **CRUD endpoints** for users: `GET`, `GET /{id}`, `POST`, `PUT /{id}`, `DELETE /{id}` under `/api/users`.
- **Data validation** with `System.ComponentModel.DataAnnotations` on the request DTOs (`[Required]`, `[EmailAddress]`, `[StringLength]`, `[RegularExpression]`) plus business rules in the service layer: e-mail normalization, unique e-mail, trimmed names, hashed passwords.
- **Middleware**:
  - `RequestLoggingMiddleware` logs every request (method, path, status code, duration, request id, client IP) and adds an `X-Request-Id` response header.
  - `ApiKeyAuthenticationMiddleware` protects every `/api` route with an `X-Api-Key` header.
  - `ExceptionHandlingMiddleware` converts exceptions into RFC 7807 `ProblemDetails` responses (404, 409, 500).
- **Clean responses**: passwords are stored as PBKDF2 hashes and are never returned by the API (dedicated `UserResponse` DTO).
- **Swagger UI** to explore and try every endpoint from the browser.
- **No database required**: users are stored in a thread-safe in-memory repository, so the project runs with a single `dotnet run`.

## Tech stack

| Component | Choice |
|---|---|
| Framework | ASP.NET Core Web API on .NET 8 (controllers, C# 12) |
| Validation | Data annotations on request DTOs + service-level rules |
| Storage | Thread-safe in-memory repository (`ConcurrentDictionary<int, User>`) |
| Password storage | PBKDF2-HMAC-SHA256, 100,000 iterations, 16-byte random salt (`Security/PasswordHasher.cs`) |
| API documentation | Swagger UI / OpenAPI via Swashbuckle.AspNetCore 6.6.2 |
| Error format | RFC 7807 `ProblemDetails` / `ValidationProblemDetails` |

## Project structure

```text
coursera/user-api/
├── Controllers/
│   └── UsersController.cs              # GET, POST, PUT, DELETE endpoints (/api/users)
├── Dtos/
│   ├── UserCreateRequest.cs            # POST payload + validation rules
│   ├── UserUpdateRequest.cs            # PUT payload + validation rules
│   └── UserResponse.cs                 # Response shape (no password fields)
├── Exceptions/
│   ├── NotFoundException.cs            # Mapped to HTTP 404
│   └── ConflictException.cs            # Mapped to HTTP 409
├── Middleware/
│   ├── RequestLoggingMiddleware.cs     # Logs every request + X-Request-Id header
│   ├── ApiKeyAuthenticationMiddleware.cs  # Requires X-Api-Key on /api routes
│   └── ExceptionHandlingMiddleware.cs  # Exceptions -> ProblemDetails JSON
├── Models/
│   └── User.cs                         # Internal entity (includes password hash)
├── Repositories/
│   ├── IUserRepository.cs
│   └── InMemoryUserRepository.cs       # In-memory store
├── Security/
│   └── PasswordHasher.cs               # PBKDF2 password hashing
├── Services/
│   ├── IUserService.cs
│   └── UserService.cs                  # Business rules (unique e-mail, hashing, timestamps)
├── Properties/
│   └── launchSettings.json             # Local profile: http://localhost:5080
├── examples/
│   └── user-api.http                   # Ready-to-send sample requests (VS Code REST Client)
├── appsettings.json                    # Logging and host settings (no secrets)
├── Program.cs                          # Service registration and middleware pipeline
├── UserApi.csproj
├── README.md
└── REFLECTION.md                       # How GitHub Copilot helped (generation, debugging, validation)
```

## Getting started

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download) (or newer) with the ASP.NET Core runtime.
- Optional: `curl`, or a REST client for the sample requests in `examples/user-api.http`.

### 1. Configure the API key

The API key is a server secret and is **never stored in this repository**. Provide it at run time.

Linux / macOS (current terminal session):

```bash
export ApiKey__Value="$(openssl rand -hex 24)"
```

Or persist it with the .NET user-secrets feature (stored outside the repository, in your user profile):

```bash
dotnet user-secrets set "ApiKey:Value" "choose-a-long-random-key"
```

Windows PowerShell:

```powershell
$env:ApiKey__Value = "choose-a-long-random-key"
```

> If no key is configured, `/api` endpoints answer `500 Server configuration error` with an explanatory log message, while `/health` and the Swagger UI keep working.

### 2. Run the API

From the `coursera/user-api` folder:

```bash
dotnet run
```

| Address | Purpose |
|---|---|
| <http://localhost:5080/swagger> | Swagger UI (click **Authorize** and enter your `X-Api-Key` key) |
| <http://localhost:5080/health> | Health check, no API key needed |
| <http://localhost:5080/api/users> | Users resource (API key required) |

Users are kept in memory: restarting the API clears all users.

## Authentication

Every route under `/api` requires the header `X-Api-Key: <your key>`.

| Situation | Response |
|---|---|
| Header missing or empty | `401 Unauthorized` - `ProblemDetails` with title `Missing API key` |
| Header does not match the configured key | `401 Unauthorized` - `ProblemDetails` with title `Invalid API key` |
| Server key not configured | `500 Internal Server Error` - `ProblemDetails` with title `Server configuration error` |

The supplied key and the configured key are compared in constant time (`CryptographicOperations.FixedTimeEquals`). Request headers are never written to the logs. `/health` and `/swagger` stay public so the API can be probed and documented.

## Endpoints

| Method | Route | Description | Success | Error responses |
|---|---|---|---|---|
| `GET` | `/api/users` | List every user, ordered by id | `200 OK` + array of users | `401` |
| `GET` | `/api/users/{id}` | Get one user by id | `200 OK` + user | `401`, `404` |
| `POST` | `/api/users` | Create a user | `201 Created` + user + `Location` header | `400` (validation), `401`, `409` (e-mail already used) |
| `PUT` | `/api/users/{id}` | Replace a user's details (password optional) | `200 OK` + updated user | `400` (validation), `401`, `404`, `409` (e-mail already used) |
| `DELETE` | `/api/users/{id}` | Delete a user | `204 No Content` | `401`, `404` |
| `GET` | `/health` | Health probe | `200 OK` `{ "status": "healthy" }` | none |

## Request and response examples

All examples assume `BASE_URL=http://localhost:5080` and `API_KEY=<your key>`.

### Create a user - `POST /api/users`

```bash
curl -i -X POST "$BASE_URL/api/users" \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: $API_KEY" \
  -d '{
        "fullName": "Alex Rivera",
        "email": "alex.rivera@example.com",
        "password": "SecurePass123"
      }'
```

`201 Created` (with `Location: http://localhost:5080/api/users/1`):

```json
{
  "id": 1,
  "fullName": "Alex Rivera",
  "email": "alex.rivera@example.com",
  "createdAtUtc": "2026-01-15T10:24:31.482173Z",
  "updatedAtUtc": "2026-01-15T10:24:31.482173Z"
}
```

Notice that neither the password nor the password hash is part of the response.

### Invalid data - `POST /api/users` with `400 Bad Request`

```bash
curl -i -X POST "$BASE_URL/api/users" \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: $API_KEY" \
  -d '{
        "fullName": "A",
        "email": "not-an-email",
        "password": "short"
      }'
```

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "FullName": ["Full name must be between 2 and 80 characters."],
    "Email": ["Email must be a valid e-mail address."],
    "Password": [
      "Password must be between 8 and 100 characters.",
      "Password must contain at least one letter and one digit."
    ]
  },
  "traceId": "00-6f1d0a9b2c4e8f7a1b3d5e7f9a0c2e4d-1a2b3c4d5e6f7a8b-00"
}
```

Because the controller is marked `[ApiController]`, this validation happens before the action executes: invalid data never reaches the service or the repository.

### Duplicate e-mail - `409 Conflict`

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Conflict",
  "status": 409,
  "detail": "A user with email 'alex.rivera@example.com' already exists.",
  "instance": "/api/users"
}
```

E-mails are compared case-insensitively: `Alex.Rivera@Example.com` and `alex.rivera@example.com` are the same address.

### List all users - `GET /api/users`

```bash
curl "$BASE_URL/api/users" -H "X-Api-Key: $API_KEY"
```

```json
[
  {
    "id": 1,
    "fullName": "Alex Rivera",
    "email": "alex.rivera@example.com",
    "createdAtUtc": "2026-01-15T10:24:31.482173Z",
    "updatedAtUtc": "2026-01-15T10:24:31.482173Z"
  }
]
```

(`[]` when no user has been created yet.)

### Get one user - `GET /api/users/{id}`

```bash
curl -i "$BASE_URL/api/users/1" -H "X-Api-Key: $API_KEY"
```

`200 OK` with the user, or `404 Not Found`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "detail": "User with id 42 was not found.",
  "instance": "/api/users/42"
}
```

### Update a user - `PUT /api/users/{id}`

```bash
curl -i -X PUT "$BASE_URL/api/users/1" \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: $API_KEY" \
  -d '{
        "fullName": "Alex Rivera",
        "email": "alex.rivera@example.com"
      }'
```

`200 OK` with the updated user. In this example the `password` field is omitted, so the existing password is kept and only `updatedAtUtc` changes. To change the password, include it:

```json
{
  "fullName": "Alex Rivera",
  "email": "alex.rivera@example.com",
  "password": "NewSecurePass456"
}
```

When the password is present it must satisfy the same rules as on creation (8 to 100 characters, at least one letter and one digit). Changing a user's e-mail to one already used by another user returns `409 Conflict`; updating an unknown id returns `404 Not Found`.

### Delete a user - `DELETE /api/users/{id}`

```bash
curl -i -X DELETE "$BASE_URL/api/users/1" -H "X-Api-Key: $API_KEY"
```

`204 No Content` with an empty body, or `404 Not Found` when the id does not exist.

### Calling without an API key - `401 Unauthorized`

```bash
curl -i "$BASE_URL/api/users"
```

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.2",
  "title": "Missing API key",
  "status": 401,
  "detail": "The X-Api-Key header is required to call this endpoint.",
  "instance": "/api/users"
}
```

## Data validation rules

| Field | Rule | Enforced by |
|---|---|---|
| `fullName` (create, update) | Required; 2 to 80 characters; trimmed before it is stored | `[Required]`, `[StringLength(80, MinimumLength = 2)]` on `UserCreateRequest` / `UserUpdateRequest`; `Trim()` in `UserService` |
| `email` (create, update) | Required; valid e-mail format; at most 254 characters; trimmed, lower-cased and unique across users | `[Required]`, `[EmailAddress]`, `[StringLength(254)]`; normalization and uniqueness check in `UserService` (duplicates return `409 Conflict`) |
| `password` (create) | Required; 8 to 100 characters; at least one letter and one digit; stored only as a PBKDF2 hash | `[Required]`, `[StringLength(100, MinimumLength = 8)]`, `[RegularExpression]`; `PasswordHasher.Hash` |
| `password` (update) | Optional; when omitted (`null`) the current password is kept; when supplied, the create rules apply | Same data annotations (they ignore `null`) and `UserService.Update` |
| Unknown or malformed JSON | Rejected with `400 Bad Request` and a `ProblemDetails` body | ASP.NET Core model binding + `[ApiController]` |

Every validation failure returns HTTP `400 Bad Request` with a `ValidationProblemDetails` JSON document listing each invalid field and its message(s). The controller action does not run until the payload is valid.

## Middleware pipeline

`Program.cs` registers three custom middlewares (executed in the order below):

```csharp
app.UseMiddleware<RequestLoggingMiddleware>();      // 1. outermost: status code + duration + X-Request-Id
app.UseMiddleware<ExceptionHandlingMiddleware>();   // 2. exceptions -> ProblemDetails (404 / 409 / 500)
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    apiBranch => apiBranch.UseMiddleware<ApiKeyAuthenticationMiddleware>());  // 3. X-Api-Key check
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
```

### 1. `RequestLoggingMiddleware` (`Middleware/RequestLoggingMiddleware.cs`)

Logs one structured line per request after the response is produced, and attaches an `X-Request-Id` header (reusing the incoming one when the client provides it):

```text
info: UserApi.Middleware.RequestLoggingMiddleware[0]
      HTTP POST /api/users responded 201 in 42 ms (request 7b2c9d4e8f1a4c3b9d6e5f7a8b1c2d3e, client ::1)
warn: UserApi.Middleware.RequestLoggingMiddleware[0]
      HTTP GET /api/users/42 responded 404 in 3 ms (request 2f4e6a8c0b1d3f5a7c9e1b3d5f7a9c1e, client ::1)
```

Log level follows the status code: `Information` for 2xx/3xx, `Warning` for 4xx, `Error` for 5xx. Sensitive headers such as `X-Api-Key` are never logged.

### 2. `ExceptionHandlingMiddleware` (`Middleware/ExceptionHandlingMiddleware.cs`)

Catches exceptions thrown by controllers and services and returns RFC 7807 `ProblemDetails` JSON with `application/problem+json`:

| Exception | HTTP status | Body |
|---|---|---|
| `NotFoundException` | `404 Not Found` | `ProblemDetails` with the exception message as `detail` |
| `ConflictException` | `409 Conflict` | `ProblemDetails` with the exception message as `detail` |
| Any other exception | `500 Internal Server Error` | Generic `ProblemDetails`; the stack trace is logged on the server, never returned |

### 3. `ApiKeyAuthenticationMiddleware` (`Middleware/ApiKeyAuthenticationMiddleware.cs`)

Applied only to `/api` routes. It reads the expected key from configuration (`ApiKey:Value`), rejects missing or invalid keys with `401 Unauthorized` and a `ProblemDetails` body, and compares keys in constant time. Swagger UI and `/health` remain reachable without a key.

## Error format

- Validation errors (`400`): `ValidationProblemDetails` with an `errors` dictionary keyed by property name.
- Business and infrastructure errors (`401`, `404`, `409`, `500`): RFC 7807 `ProblemDetails` with `type`, `title`, `status`, `detail` and `instance`.
- Every response, including errors, carries an `X-Request-Id` header that matches the corresponding server log line.

## How the assignment criteria are covered

| Criterion (5 points each) | Where it is covered |
|---|---|
| GitHub repository created for the project | Public repository `quentin-mahieu/portfolio`, folder `coursera/user-api`: <https://github.com/quentin-mahieu/portfolio/tree/main/coursera/user-api> |
| CRUD endpoints for user management: GET, POST, PUT, DELETE | `Controllers/UsersController.cs`: `GetAll`, `GetById`, `Create`, `Update`, `Delete` on `/api/users`; backed by `Services/UserService.cs` and `Repositories/InMemoryUserRepository.cs` |
| Copilot used to debug the code | `REFLECTION.md` documents how GitHub Copilot was used to generate, review and debug the API (exposed password hash, case-sensitive duplicate e-mails, middleware ordering, constant-time key comparison, error format) |
| Additional features such as validation that only valid user data is processed | `Dtos/UserCreateRequest.cs` and `Dtos/UserUpdateRequest.cs` (data annotations), automatic `400 ValidationProblemDetails` from `[ApiController]`, e-mail normalization/uniqueness (`409`), password strength rules and PBKDF2 hashing (`Security/PasswordHasher.cs`) |
| Middleware implemented in the project, such as logging or authentication middleware | `Middleware/RequestLoggingMiddleware.cs` (logging), `Middleware/ApiKeyAuthenticationMiddleware.cs` (authentication), `Middleware/ExceptionHandlingMiddleware.cs` (error handling), wired in `Program.cs` |

## Design decisions and limitations

- **In-memory storage** keeps the assignment focused on the API layer and lets reviewers run it without installing a database. Swapping in Entity Framework Core later only requires a new `IUserRepository` implementation.
- **DTOs instead of the entity** in responses guarantee that `PasswordHash` can never be serialized to a client.
- **PUT is a full replacement** of `fullName` and `email`; `password` is the only optional field (omitted means unchanged).
- **No login/token endpoint**: authentication is intentionally a simple API-key middleware, as suggested by the assignment. Password hashing is included so stored users never contain clear-text passwords.
- **In-memory data is lost on restart**, and the API is meant to run behind a reverse proxy that terminates TLS in a real deployment (no HTTPS redirection is configured so that `http://localhost:5080` works out of the box).
- All sample data (`Alex Rivera`, `alex.rivera@example.com`) is fictional; `example.com` is reserved by RFC 2606 for documentation.
