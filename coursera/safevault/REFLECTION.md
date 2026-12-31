# SafeVault Capstone: Reflection

## 1. Vulnerabilities identified

Starting from the three course activities, the SafeVault baseline had the
following weaknesses:

1. **SQL injection.** User lookups and vault search built SQL by concatenating
   strings (`"SELECT * FROM Users WHERE Username = '" + username + "'"`). A login
   with `admin' --` skipped the password check, and `'; DROP TABLE Users; --`
   could destroy the table. The search box was equally injectable and, in
   addition, passed `%` and `_` straight to `LIKE`, so a single `%` returned every
   record in the vault.
2. **Cross-site scripting (stored and reflected).** The registration form echoed
   values straight into HTML, and the vault preview inserted record title and
   content into a page without encoding. A record titled
   `<script>alert(1)</script>` executed for every visitor of the preview page.
   The baseline HTML also relied on inline scripts, which prevents a strict
   Content-Security-Policy from being effective.
3. **Plaintext passwords.** Credentials were compared as plain text and would have
   been stored unhashed in the `Users` table.
4. **Missing authentication and authorization.** The admin dashboard had no access
   check, every logged-in user could reach it, and self-registration allowed
   arbitrary role values to be supplied in the request.
5. **Insecure direct object reference (IDOR).** Vault records were fetched by
   record id only, so any authenticated user could read another user's record by
   changing the id in the URL.
6. **Weak JWT configuration.** A hard-coded, short signing key and validation that
   skipped lifetime checks would allow token forgery and replay of expired tokens.
7. **Permissive input validation.** Email validation with `MailAddress` alone
   accepted `Name <user@example.com>` and newline-injected variants; passwords had
   no strength policy; usernames accepted quotes, spaces and angle brackets.

## 2. Fixes applied

- **Parameterized queries everywhere.** `UserRepository` and `VaultRepository` use
  `@parameter` placeholders for every user value. An attack test that bypasses
  validation and inserts `bob'; DROP TABLE Users; --` as a username stores the
  payload literally and leaves the table intact. LIKE search escapes `%`, `_`
  and `!` and uses `ESCAPE '!'`.
- **Defense in depth against XSS.** (1) Allow-list validation for usernames
  (`^[A-Za-z0-9._-]+$`, 3 to 32 characters), strict email parsing (the parsed
  address must equal the input and the domain must contain a dot), strong
  password policy (12 to 128 characters, upper, lower, digit, symbol).
  (2) `InputValidator.SanitizeFreeText` removes tags until the string stops
  changing, so nested payloads such as `<scr<script>ipt>` cannot reassemble a tag,
  and strips control characters. (3) `InputValidator.EncodeForHtml`
  (`WebUtility.HtmlEncode`) encodes title and content in the HTML preview.
  (4) `wwwroot/app.js` renders API responses with `textContent`, never `innerHTML`.
  (5) A middleware adds `Content-Security-Policy: default-src 'self'; script-src 'self'`,
  `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and
  `Referrer-Policy: no-referrer`.
- **Password hashing.** bcrypt with work factor 12 and a random salt per password
  (`PasswordHasher`). Verified with two users sharing the same password receiving
  different hashes. Login returns the same `Invalid username or password.` message
  for an unknown user and a wrong password, and verifies a dummy bcrypt hash in
  the unknown-user branch so the response time does not reveal account existence.
- **Authentication and RBAC.** `AuthService.Login` issues an HMAC-SHA256 JWT with
  the user id, name and role claims. `JwtTokenService` reads the signing key from
  configuration or the `SAFEVAULT_JWT_KEY` environment variable, refuses keys
  shorter than 32 bytes, and validates issuer, audience, signature and lifetime.
  `AdminController` is protected by `[Authorize(Roles = Roles.Admin)]`,
  `VaultController` by `[Authorize]`, and only register and login are
  `[AllowAnonymous]`. Self-registration always assigns the `User` role; only an
  admin can call `PUT /api/admin/users/{id}/role`, which accepts only `Admin` or
  `User` (also enforced by a database CHECK constraint).
- **IDOR.** Every vault query includes `OwnerID = @ownerId`, where the owner id is
  read from the validated JWT. Another user's record returns `404`, revealing
  nothing about its existence.
- **Tests.** Five NUnit fixtures (`tests/SafeVault.Tests`) and an executable
  Python mirror (`scripts/verify_security.py`, 40 tests, standard library only)
  cover validation, SQL injection payloads, XSS sanitization and encoding, bcrypt
  / PBKDF2 hashing, JWT validation, RBAC attributes and owner-scoped queries.

## 3. How Microsoft Copilot contributed

Copilot was used as a pair programmer throughout the debugging and hardening
process, not as an unchecked code generator:

- **Finding the flaws.** Pasting the concatenated query and the HTML preview into
  Copilot Chat and asking "how could this be exploited?" produced the concrete
  payloads used in the tests (`admin' --`, `'; DROP TABLE Users; --`,
  `<scr<script>ipt>`), including the nested-tag bypass that a single regex pass
  would have missed.
- **Input validation and SQLi prevention.** Copilot proposed the allow-list
  username regex and the `@parameter` rewrite of the repository methods. Its first
  sanitizer suggestion removed `<script>...</script>` blocks with one regex; that
  was rejected after testing showed nested tags could survive, and it was replaced
  by the strip-until-stable loop in `InputValidator.SanitizeFreeText`.
- **Authentication and RBAC.** Copilot generated the bcrypt hash/verify wrapper
  (including the `SaltParseException` handling), the `JwtTokenService` token
  creation code and the `TokenValidationParameters` block. Its initial example
  hard-coded a signing key in `appsettings.json`; this was rejected and replaced
  by the environment-variable key with a minimum-length check. The role attribute
  on `AdminController` and the registration tests came from prompting for
  "role-based access control with ASP.NET Core attributes".
- **Debugging and tests.** Copilot turned the attack payloads into NUnit test
  cases (including the parameterized `[TestCase]` lists) and suggested edge cases
  such as `Name <user@example.com>` for email validation and identical-password
  hash comparison. Every generated test was reviewed and executed; the Python
  mirror was written to execute the same rules in an environment without the .NET
  SDK, and all 40 of its tests pass.

The main lesson was that Copilot accelerates the mechanics of a fix, but the
security decisions remain with the developer: review each suggestion, ask how it
can be bypassed, and prove the result with an executable test.
