# Copilot Contribution Log

This log records, step by step, where Microsoft Copilot contributed and what was changed after
review. Code comments that mark a Copilot contribution carry the `Copilot:` prefix.

| Step | Goal | What Copilot proposed | Kept | Changed after review |
|---|---|---|---|---|
| 1. Setup | First Blazor page calling the API | `Product` model, `HttpClient.GetFromJsonAsync` in `OnInitializedAsync` | Model shape, async loading pattern | Moved the HTTP call out of the component into `ProductApiClient`; base URL moved to `wwwroot/appsettings.json` |
| 2. Debug | Explain the failed first request | Suspected route mismatch, missing CORS, malformed JSON | All three leads | Route kept in one constant `ProductApiClient.ProductListRoute = "api/productlist"`; CORS origins read from configuration instead of an unconditional `AllowAnyOrigin()` |
| 2. Debug | Error handling around deserialization | `try`/`catch` around `JsonSerializer.Deserialize` | Try/catch idea | Centralized in `ProductApiClient`; specific `ApiException` messages + `ILogger` logging; rejected "return an empty list on error" |
| 3. JSON | Normalize product + nested category | `ProductResponse`, `CategoryResponse` records, mapping method | DTO records and mapping | Added `JsonPropertyName` on the client model and JSON Schemas in `contracts/` |
| 3. JSON | Test the endpoint | Postman collection idea, sample payloads | Sample payloads | Stored as `docs/examples/*.json` and verified by `tests/contracts/validate-contracts.mjs`; `.http` file in `ServerApp/ServerApp.http` |
| 4. Optimize | Back-end caching | `IMemoryCache` for the list | Cache with TTL from `Cache:ProductsTtlSeconds` | Version-keyed keys + invalidation on writes; ETag and Cache-Control headers |
| 4. Optimize | Fewer round trips from the client | Client-side cache | TTL cache in `ProductApiClient` | Added in-flight request de-duplication (`_inFlight` + `SemaphoreSlim`), `ResponseHeadersRead`, in-memory search, `DistinctBy` |
| 4. Refactor | Reduce repetition in endpoints | One validation helper for POST and PUT | `Validate` in `ProductEndpoints.cs` | Explicit checks because Minimal APIs do not run DataAnnotations automatically |
| 4. Document | Explain Copilot usage | Section outline | Outline | Written by hand in `REFLECTION.md`, with the limitations observed |

## Prompts that worked best

- "Here is the console error and the network response; list the most likely causes in order."
- "Rewrite this handler so validation is not duplicated between POST and PUT."
- "What can make a Blazor WebAssembly client call an ASP.NET Core Minimal API fail with a CORS error?"
- "Review this method for repeated work when it is called several times by different components."

## Prompts that needed correction

- Asking Copilot to "handle the error" produced a `catch` that returned an empty list, hiding
  failures. The final code throws an `ApiException` with a user-facing message and logs details.
- Asking for CORS produced an unconditional `AllowAnyOrigin()`. The final code reads allowed
  origins from configuration.
