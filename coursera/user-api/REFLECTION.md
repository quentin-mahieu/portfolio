# Reflection: how GitHub Copilot helped build and debug the User API

This project was developed with GitHub Copilot as a pair programmer, as requested by the
assignment *"Project: Building a Simple API with Copilot"*. Copilot was used at every
stage: scaffolding the ASP.NET Core project, writing the CRUD endpoints, adding data
validation, implementing the middleware and, most importantly, finding and fixing bugs
in the first drafts.

## 1. Generating the initial API structure

The first prompt described the goal in plain language: a REST API in ASP.NET Core that
manages users with `GET`, `POST`, `PUT` and `DELETE`, keeps data in memory, and documents
itself with Swagger. Copilot proposed a clean layout that I kept almost unchanged:

- `Controllers/UsersController.cs` with one action per HTTP verb and explicit
  `[ProducesResponseType]` attributes;
- request DTOs (`UserCreateRequest`, `UserUpdateRequest`) separate from the response DTO
  (`UserResponse`) and from the internal entity (`Models/User.cs`);
- a repository interface (`IUserRepository`) with an in-memory implementation;
- a service layer (`IUserService` / `UserService`) for the business rules.

Splitting the code this way made the rest of the work easier: when a bug appeared, it was
almost always obvious which layer was responsible.

## 2. Debugging with Copilot

Several real defects were found by asking Copilot to review the code and explain what
could go wrong. Each one changed the final code:

1. **Password hash exposed in responses.** The first version returned the `User` entity
   directly from the controller, so the serialized JSON included `passwordHash`. Copilot
   pointed out the leak during a review of `UsersController.cs`. Fix: responses now use
   the `UserResponse` DTO, which has no password property at all, so the hash cannot be
   returned even by mistake.

2. **Duplicate e-mails with different casing.** The initial uniqueness check compared
   strings with `==`, so `Alex@Example.com` and `alex@example.com` could both be created.
   Copilot suggested normalizing addresses (trim + lower case) in `UserService` and
   comparing them case-insensitively. The service now returns `409 Conflict` for a
   duplicate, on creation and on update.

3. **Wrong status code in the request logs.** In the first draft the logging middleware
   ran *after* the error-handling middleware. When a controller threw an exception, the
   log line was written before the error handler set the status code, so failures were
   logged as `200`. Copilot explained the middleware order semantics and proposed putting
   the logging middleware outermost. It also suggested registering the `X-Request-Id`
   header with `Response.OnStarting` so the header survives a `Response.Clear()` inside
   the exception handler.

4. **Exceptions returned empty 500 responses.** An unknown user id threw
   `InvalidOperationException` and ASP.NET Core answered with a bare 500. I asked Copilot
   to design a global error handler. The result is `ExceptionHandlingMiddleware`, which
   maps `NotFoundException` to 404, `ConflictException` to 409 and anything else to a
   generic 500, always as an RFC 7807 `ProblemDetails` JSON document. Stack traces stay in
   the server logs.

5. **Sensitive headers in logs.** A generated version of the logging middleware logged
   every request header, which would have written the `X-Api-Key` value into the log
   files. Copilot flagged this as a security problem; the final middleware logs only the
   method, path, query string, status code, duration, request id and client IP.

6. **Timing attack on the API-key check.** The first authentication middleware compared
   keys with `string.Equals`. Copilot recommended a constant-time comparison and the code
   now uses `CryptographicOperations.FixedTimeEquals`.

7. **Password update bypassing validation.** For `PUT`, leaving the `password` field out
   of the JSON set it to `null`, and an early version hashed `null`, throwing an exception.
   Copilot proposed making the property nullable and treating `null` as "keep the current
   password", while an empty or weak string is still rejected with `400` by the data
   annotations.

## 3. Validation

Copilot generated the data annotations on the request DTOs (`[Required]`,
`[EmailAddress]`, `[StringLength]`, `[RegularExpression]`) with clear error messages. It
also explained *where* validation should live: at the boundary (DTO annotations, checked
automatically by `[ApiController]`, which returns `400 ValidationProblemDetails` before
the action runs), and in the service for rules that need the current state (unique
e-mail address). I added the password strength rule (at least one letter and one digit,
8 to 100 characters) and the trimming of names to make sure only clean, valid data is
processed and stored.

## 4. Middleware

Copilot proposed the three middleware classes and the order in which they must be
registered in `Program.cs`: logging first, error handling second, API-key authentication
only for `/api` routes (`app.UseWhen(...)`), so that Swagger UI and `/health` stay
reachable. It also explained how to write a custom middleware correctly in modern
ASP.NET Core (constructor injection of `RequestDelegate` and `ILogger`, an `InvokeAsync`
method) and why the repository should be a singleton while the service is scoped.

## 5. What I learned about using Copilot effectively

- **Copilot is fast for boilerplate, but review is my job.** Every generated file was
  read line by line; the bugs above were found by questioning the code, not by trusting
  it.
- **Specific prompts give better answers.** Asking "why would this middleware log 200
  when an exception is thrown?" produced a precise explanation and fix, whereas "is this
  code good?" produced only vague advice.
- **Security needs deliberate questions.** Asking Copilot to look for security problems
  (exposed password hash, logged API keys, timing attacks) paid off more than generic
  reviews.
- **Keep secrets out of the repository.** The API key is read from configuration supplied
  at run time (environment variable or user-secrets); no real key is stored in the
  source code.

Overall, GitHub Copilot shortened the scaffolding time dramatically and acted as a
reviewer that spotted subtle problems (middleware order, case-insensitive duplicates,
constant-time comparison) that a first version would have shipped unnoticed. The final
design, however, is the result of testing those suggestions against the code and keeping
only what made the API simpler and safer.
