# SafeVault: vulnerable baseline vs. fixed code

This document records the security issues that were present in the initial
SafeVault baseline (the three course activities) and the exact code changes that
resolved them. Line references point to the fixed C# implementation under
`src/SafeVault.Web/`.

## 1. SQL injection in user lookup and vault search

**Vulnerable baseline** (string concatenation: user input becomes SQL syntax):

```csharp
public User FindByUsername(string username)
{
    var sql = "SELECT * FROM Users WHERE Username = '" + username + "'";
    // input: admin' --   -> returns the admin row without knowing the password
    // input: '; DROP TABLE Users; --  -> destroys the table
}
```

**Fix** (`Data/UserRepository.cs`, `Data/VaultRepository.cs`): every statement
uses parameters (`@username`, `@email`, `@login`, `@id`, `@ownerId`, `@pattern`).
The payload is bound as a value and can never change the parsed SQL:

```csharp
command.CommandText = $"{SelectColumns} WHERE Username = @username LIMIT 1;";
command.Parameters.AddWithValue("@username", username);
```

The search endpoint additionally escapes LIKE wildcards (`%`, `_`, `!`) and uses
`ESCAPE '!'`, so a search for `%` cannot enumerate every record.

## 2. Cross-site scripting in the registration form and vault preview

**Vulnerable baseline** (user input written into HTML without encoding;
inline script handlers allowed):

```csharp
var html = "<h1>Welcome " + username + "</h1>";          // <script>alert(1)</script> executes
var preview = "<div class='record'>" + record.Content + "</div>";
```

**Fix, three layers:**

1. **Input validation** (`Security/InputValidator.cs`): username allow-list
   `^[A-Za-z0-9._-]+$`; email must be a bare address with a dotted domain;
   free text is limited in length.
2. **Sanitization before storage** (`InputValidator.SanitizeFreeText`): tags are
   stripped to a fixed point (so nested payloads such as `<scr<script>ipt>` cannot
   reassemble a tag) and control characters are removed.
3. **Output encoding** (`InputValidator.EncodeForHtml` = `WebUtility.HtmlEncode`)
   on every value embedded in HTML, including the `VaultController.Preview`
   endpoint. The browser receives `&lt;script&gt;`, never an executable tag.

The client script `wwwroot/app.js` writes server responses with `textContent`,
never `innerHTML`. A Content-Security-Policy (`default-src 'self'; script-src 'self'`)
is added by `Security/SecurityHeadersMiddleware.cs`, so inline scripts cannot run
even if an encoding mistake were ever introduced.

## 3. Plaintext password storage

**Vulnerable baseline:** the `Users` table had no password column for hashing, and
credentials were compared as plain text.

**Fix** (`Security/PasswordHasher.cs`, `Services/AuthService.cs`): passwords are
hashed with bcrypt, work factor 12, which embeds a random salt per password.
`schema`: `PasswordHash TEXT NOT NULL`. Two users with the same password get
different hashes. Login uses a generic `Invalid username or password.` message and
verifies a dummy hash when the account does not exist, so timing and wording do
not reveal whether an account exists.

## 4. Missing authentication and role-based access control

**Vulnerable baseline:** the admin dashboard endpoint had no authorization check.

**Fix** (`Controllers/AdminController.cs`, `Security/JwtTokenService.cs`):

```csharp
[Authorize(Roles = Roles.Admin)]   // anonymous -> 401, role User -> 403
public sealed class AdminController : ControllerBase
```

- `[Authorize]` on `VaultController`, `[AllowAnonymous]` only on register/login.
- Self-registration always assigns the least-privileged role `User`; roles can
  only be changed by an existing `Admin` (`PUT /api/admin/users/{id}/role`), and
  the database enforces `CHECK (Role IN ('User', 'Admin'))`.
- JWT tokens are signed with HMAC-SHA256. The signing key is read from
  configuration or the `SAFEVAULT_JWT_KEY` environment variable, must be at least
  32 bytes, and is never committed. Validation checks issuer, audience, signature
  and lifetime (`ValidateIssuer`, `ValidateAudience`, `ValidateIssuerSigningKey`,
  `ValidateLifetime`).

## 5. Insecure direct object reference (IDOR) on vault records

**Vulnerable baseline:**

```csharp
var record = _db.FindRecord(id);   // any logged-in user can read any record id
```

**Fix** (`Data/VaultRepository.cs`, `Controllers/VaultController.cs`): every query
is scoped by the owner id taken from the validated JWT (`ClaimTypes.NameIdentifier`):

```csharp
command.CommandText = $"{SelectColumns} WHERE RecordID = @recordId AND OwnerID = @ownerId LIMIT 1;";
```

Requesting another user's record returns `404`, which does not reveal that the
record exists.

## 6. Weak configuration and missing security headers

- JWT lifetime is limited (default 60 minutes, `Jwt:ExpiryMinutes`).
- Security headers on every response: `X-Content-Type-Options: nosniff`,
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer` and the CSP above
  (`Security/SecurityHeadersMiddleware.cs`).
- No secret is stored in the repository: `appsettings.json` holds only issuer,
  audience and expiry. The application refuses to start without a strong key.

## 7. Input validation bypasses

- `string`-typed allow-list regex for usernames; `MailAddress` alone was not
  enough because it accepts `Name <a@b.com>`, so the parsed address must equal the
  input and the domain must contain a dot.
- Passwords: 12 to 128 characters, upper and lower case, digit and symbol, no
  control characters.
- Every request property is nullable and checked; `[ApiController]` rejects
  malformed JSON with `400`.
