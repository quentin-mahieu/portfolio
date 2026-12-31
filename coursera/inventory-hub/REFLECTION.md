# Reflective Summary: How Microsoft Copilot Helped at Each Step

This document retraces how I used Microsoft Copilot while building InventoryHub, a small
full-stack application made of a Blazor WebAssembly front-end (`ClientApp`) and an ASP.NET Core
Minimal API back-end (`ServerApp`). The four course activities (project setup, debugging
integration issues, JSON structure alignment, and optimization) also shaped the structure of
this reflection. In each section I describe what I asked Copilot, what it proposed, what I kept,
what I changed, and what I had to verify myself.

## Step 1: Setting up the two projects and the first HTTP call

I started from two separate templates: a `blazorwasm` client and a `webapi` server. Copilot helped
me scaffold the `Product` model (`Id`, `Name`, `Price`, `Stock`) and the first `FetchProducts.razor`
component. It suggested calling the API from `OnInitializedAsync` with `HttpClient.GetFromJsonAsync`,
which was a good starting point, but it kept the URL in the component. I moved the call into a
dedicated `ProductApiClient` class and the address into `wwwroot/appsettings.json` (`ApiBaseUrl`), so
the component no longer knows where the API lives.

What I learned: Copilot is fast at producing the boilerplate of a Blazor page, but the separation
between UI, HTTP client and configuration remained my decision.

## Step 2: Debugging the integration

The first requests failed, and this is where Copilot was the most useful. I pasted the browser
console error and the API response into the chat. Copilot proposed three likely causes in order:
a route mismatch (`/api/products` on the client against `/api/productlist` on the server), a
missing CORS policy, and malformed JSON.

- **Route mismatch:** Copilot spotted that the client called `/api/products` while the server
  exposed `/api/productlist`. Instead of fixing it in one component, I made the route a public
  constant (`ProductApiClient.ProductListRoute`) used everywhere.
- **CORS:** Copilot generated the `AddCors` / `UseCors` registration. The Activity 2 version used
  `AllowAnyOrigin()`, which works locally but is too permissive. In the consolidated project the
  allowed origins come from configuration (`Cors:AllowedOrigins`, `http://localhost:5190`), and the
  wildcard is only used when the configuration asks for it.
- **Malformed JSON:** Copilot suggested wrapping `JsonSerializer.Deserialize` in a `try`/`catch`
  for `JsonException`. I kept the idea but moved the deserialization into `ProductApiClient`,
  added a friendly `ApiException` for each failure mode (HTTP error status, unreachable host,
  timeout, malformed payload), and logged the technical detail with `ILogger`.

Copilot was confident but not always right: one of its suggestions was to swallow the exception
and return an empty list. I rejected that, because an empty list would have been indistinguishable
from a real empty inventory.

## Step 3: Designing the JSON structure

Following Activity 3, I normalized the response into a product with a nested category:
`{ "id": 1, "name": "Laptop", "price": 1200.50, "stock": 25, "category": { "id": 101, "name": "Electronics" } }`.
Copilot helped me write the DTOs (`ProductResponse`, `CategoryResponse`) and the `ToResponse`
mapping, and it proposed the `JsonPropertyName` attributes on the client model so the C# names and
the JSON names stay explicitly linked.

I then wrote a JSON Schema for each payload (`contracts/*.schema.json`) and a dependency-free
Node script (`tests/contracts/validate-contracts.mjs`) that checks the examples in `docs/examples/`
and rejects deliberately broken payloads. I used Postman and the `.http` file
(`ServerApp/ServerApp.http`) to inspect the real responses and compare them with the schemas.

## Step 4: Optimization and consolidation

In Activity 4 Copilot helped me look for repeated work on both sides of the wire.

- **Back-end:** Copilot proposed `IMemoryCache` for the product list. Plain caching would have
  served stale data after a POST, PUT or DELETE, so I keyed the cache on a version counter
  incremented on every write, and exposed the same version as an `ETag` with a short
  `Cache-Control`. It also suggested server-side filters (`categoryId`, `inStockOnly`) and a
  single query projection that looks up each category once.
- **Front-end:** Copilot suggested a simple cache in `ProductApiClient`. I added a TTL, a
  lock-protected in-flight request so two components asking for the list at the same time share
  one HTTP call, and in-memory search on the `Products` page so typing never triggers a request.
  It also proposed `HttpCompletionOption.ResponseHeadersRead` and removing duplicated entries by
  id before rendering.

For the refactoring, Copilot helped merge the repetitive validation code into one `Validate`
method in `ProductEndpoints.cs`, since Minimal APIs do not run data annotations automatically.

## What Copilot did not do

Copilot never ran or tested the application. Every suggestion was read, adapted and verified by
hand: reading the response codes, comparing payloads against the schemas, running the contract
tests, and checking that the documented routes matched the code. The most valuable use of
Copilot was not generating code as fast as possible; it was as a second opinion when something
failed, and as a checklist of failure modes I might have forgotten.
