# InventoryHub

InventoryHub is a small but complete full-stack sample: a **Blazor WebAssembly** front-end
(`ClientApp`) consumes a JSON API exposed by an **ASP.NET Core Minimal API** back-end
(`ServerApp`). It is the consolidated result of the four integration activities of the course:
project setup, debugging the front-end / back-end communication, aligning the JSON structure,
and optimizing the integration.

The product list is exposed on `GET /api/productlist` and returns an array of products with a
nested category:

```json
[
  { "id": 1, "name": "Laptop", "price": 1200.50, "stock": 25, "category": { "id": 101, "name": "Electronics" } },
  { "id": 2, "name": "Headphones", "price": 50.00, "stock": 100, "category": { "id": 102, "name": "Accessories" } }
]
```

## Repository layout

```
inventory-hub/
├── FullStackSolution.sln          Solution with both projects
├── README.md                      This file
├── REFLECTION.md                  Reflective summary on Microsoft Copilot usage
├── ServerApp/                     ASP.NET Core Minimal API (.NET 8)
│   ├── Program.cs                 DI, CORS, JSON options, error handling, endpoints
│   ├── Endpoints/ProductEndpoints.cs   /api routes, validation, ProblemDetails
│   ├── Services/ProductService.cs      Version-keyed IMemoryCache read-through cache
│   ├── Data/InventoryStore.cs          Thread-safe in-memory store (seed data)
│   ├── Models/                         Entities and JSON DTOs
│   ├── appsettings.json                CORS origins, cache TTL
│   └── ServerApp.http                  Ready-to-send requests (Visual Studio / Rider)
├── ClientApp/                     Blazor WebAssembly (.NET 8)
│   ├── Program.cs                 Registers HttpClient and ProductApiClient
│   ├── Pages/FetchProducts.razor  Product table + search + loading/error/empty states
│   ├── Pages/Home.razor           Endpoint overview
│   ├── Services/ProductApiClient.cs    Typed client: cache, de-duplication, error mapping
│   ├── Models/                    Product and Category DTOs (JsonPropertyName)
│   └── wwwroot/appsettings.json   ApiBaseUrl, ClientCache:ProductsTtlSeconds
├── contracts/                     JSON Schemas of the API payloads
├── docs/
│   ├── copilot-notes.md           Log of Copilot contributions
│   └── examples/                  Example requests/responses checked by the tests
└── tests/contracts/validate-contracts.mjs   Dependency-free contract tests (Node)
```

## Architecture

```
+---------------------------+        HTTP + JSON (CORS)        +---------------------------+
|  ClientApp (Blazor WASM)  |  GET /api/productlist          |  ServerApp (Minimal API)  |
|                           | -----------------------------> |                           |
|  FetchProducts.razor      | <----------------------------- |  ProductEndpoints         |
|    -> ProductApiClient    |  200 application/json          |    -> ProductService      |
|         TTL cache         |  or problem+json on error      |         IMemoryCache      |
|         in-flight dedupe  |                                |         (version-keyed)   |
+---------------------------+                                |    -> InventoryStore      |
                                                             +---------------------------+
```

- **ClientApp** runs on `http://localhost:5190`. The API address is read from
  `wwwroot/appsettings.json` (`ApiBaseUrl`, default `http://localhost:5180/`).
- **ServerApp** runs on `http://localhost:5180`. It exposes `/api/productlist` and CRUD routes
  under `/api/products`, plus `/api/categories` and `/health`.
- **CORS**: the server allows the Blazor origin listed in `Cors:AllowedOrigins`
  (`http://localhost:5190`). An empty list or `"*"` falls back to `AllowAnyOrigin()` for quick
  local experiments.

## Requirements

- .NET SDK 8.0
- Node.js 18+ (only for the optional contract tests)

## How to run

From the `inventory-hub` directory, in two terminals:

```bash
# Terminal 1: API on http://localhost:5180
dotnet run --project ServerApp

# Terminal 2: Blazor WebAssembly client on http://localhost:5190
dotnet run --project ClientApp
```

Then open `http://localhost:5190` and click **Products** (route `/products`, alias
`/fetchproducts`). From the solution root, `dotnet build FullStackSolution.sln` builds both
projects.

Quick check of the API without a browser:

```bash
curl http://localhost:5180/health
curl http://localhost:5180/api/productlist
curl "http://localhost:5180/api/productlist?categoryId=101&inStockOnly=true"
curl -i http://localhost:5180/api/products/999        # 404 problem+json
```

### Configuration

| Setting | File | Default | Purpose |
|---|---|---|---|
| `ApiBaseUrl` | `ClientApp/wwwroot/appsettings.json` | `http://localhost:5180/` | Base address used by `HttpClient` |
| `ClientCache:ProductsTtlSeconds` | `ClientApp/wwwroot/appsettings.json` | `30` | Lifetime of the client-side product cache |
| `Cache:ProductsTtlSeconds` | `ServerApp/appsettings.json` | `60` | Lifetime of the server-side product cache |
| `Cors:AllowedOrigins` | `ServerApp/appsettings.json` | `["http://localhost:5190"]` | Origins allowed to call the API |

## API reference

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/health` | 200 `{ "status": "Healthy", "service": "InventoryHub.ServerApp" }` | - |
| GET | `/api/productlist[?categoryId=101][&inStockOnly=true]` | 200 JSON array of products | - |
| GET | `/api/products/{id}` | 200 product | 404 `Product not found` |
| POST | `/api/products` | 201 product + `Location` header | 400 validation problem |
| PUT | `/api/products/{id}` | 200 updated product | 400 validation problem, 404 not found |
| DELETE | `/api/products/{id}` | 204 no content | 404 not found |
| GET | `/api/categories` | 200 JSON array of `{ id, name }` | - |

Errors follow **RFC 7807 / RFC 9457** (`application/problem+json`):

```json
{ "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5", "title": "Product not found", "status": 404, "detail": "No product exists with id 999." }
```

Validation errors use the `errors` dictionary keyed by field name (`name`, `price`, `stock`,
`categoryId`), for example `{ "errors": { "name": ["Name is required."] } }`.

The JSON Schemas in `contracts/` are the written form of this contract:
`product.schema.json`, `product-list.schema.json`, `product-request.schema.json` and
`problem.schema.json`.

## Error handling

Three layers, from the server outward:

1. **Server input validation** - Minimal APIs do not run data annotations automatically, so
   `ProductEndpoints.Validate` checks `name` (required, 100 characters max), `price >= 0`,
   `stock >= 0` and that the category exists, then returns `Results.ValidationProblem`.
2. **Server error bodies** - missing ids return `Results.Problem(404, ...)`; `AddProblemDetails()`,
   `UseExceptionHandler()` and `UseStatusCodePages()` guarantee that unhandled exceptions and
   status-only responses also come back as problem details instead of empty bodies. An unexpected
   exception becomes a 500 problem details response and is logged by the framework.
3. **Client error mapping** - `ProductApiClient` turns each failure mode into an `ApiException`
   with a message meant for the user and logs the technical detail: non-success status (title and
   detail read from the problem details body when present), unreachable host
   (`HttpRequestException`), timeout (`OperationCanceledException` when the caller did not cancel),
   and malformed or empty JSON (`JsonException` / null result). `FetchProducts.razor` catches
   `ApiException`, shows the message in an alert box with a **Try again** button, and keeps a
   generic fallback for anything unexpected.

## Performance optimizations

Server (`ServerApp`):

- **Read-through cache** - `ProductService` caches product lists in `IMemoryCache` with a TTL
  (`Cache:ProductsTtlSeconds`). Keys embed a version counter that is incremented on every create,
  update or delete, so a write can never be followed by stale data even though `IMemoryCache`
  has no "clear all"; old entries simply expire. The version is also sent as an `ETag` with a
  short `Cache-Control: public, max-age=30`.
- **Query filters on the server** - `categoryId` and `inStockOnly` filter inside the cached query
  instead of sending the whole inventory to the browser.
- **One projection per cache miss** - `Query` loads the categories into a dictionary once and
  maps each product to its DTO in a single pass, so the nested category is not re-searched for
  every product.
- **Async I/O only** - handlers are synchronous over the in-memory store and serialization is
  done by the framework's source-generated JSON pipeline for minimal APIs.

Client (`ClientApp`):

- **TTL cache** - `ProductApiClient` keeps the last product list for `ClientCache:ProductsTtlSeconds`
  (default 30 s), so navigating from Home to Products and back does not call the API again. The
  **Refresh from API** button forces a fresh request (`forceRefresh: true`).
- **In-flight de-duplication** - if a second component asks for the product list while a request
  is already running, it awaits the same task instead of sending a duplicate HTTP request. A
  `SemaphoreSlim` protects the shared state.
- **Streaming read** - `HttpCompletionOption.ResponseHeadersRead` plus
  `JsonSerializer.DeserializeAsync` avoid buffering the whole response before parsing starts.
- **In-memory search** - the search box filters the loaded list in memory; typing never triggers
  a request.
- **Defensive de-duplication** - `DistinctBy(product => product.Id)` and null filtering keep the
  rendered list clean before it reaches the DOM, where rows use `@key="product.Id"` so Blazor
  updates existing rows in place.

## How the project covers the peer-review criteria

| Criterion | Where it is covered |
|---|---|
| 1. Created and published a GitHub repository with the project | The repository holds `FullStackSolution.sln`, `ServerApp/`, `ClientApp/` and this documentation. |
| 2. Generated and refined integration code for front-end / back-end communication | `ClientApp/Services/ProductApiClient.cs` (typed HTTP client, route constant, JSON options), `ClientApp/Program.cs` (`HttpClient` registration, base address), `ClientApp/Pages/FetchProducts.razor` (calling the client, rendering states), `ServerApp/Program.cs` (CORS, JSON naming policy), `ServerApp/Endpoints/ProductEndpoints.cs` (routes). |
| 3. Debugged and resolved integration issues with Microsoft Copilot | `REFLECTION.md` (Step 2: route mismatch `/api/products` vs `/api/productlist`, CORS, malformed JSON), `docs/copilot-notes.md`, and the `Copilot:` comments in the code. |
| 4. Created and implemented JSON structures for API communication | `ServerApp/Models/ProductDtos.cs` (`ProductResponse`, `CategoryResponse`, `ProductRequest`, mapping), `ClientApp/Models/Product.cs` and `Category.cs` (`JsonPropertyName`), `contracts/*.schema.json`, `docs/examples/*.json`. |
| 5. Optimized integration code for performance using Microsoft Copilot | Server: version-keyed `IMemoryCache` in `ServerApp/Services/ProductService.cs`, `ETag` / `Cache-Control` in `ProductEndpoints.cs`, server-side query filters. Client: TTL cache and in-flight de-duplication in `ProductApiClient.cs`, in-memory search, `ResponseHeadersRead`, `DistinctBy`. See "Performance optimizations" above. |
| 6. Included a reflective summary of how Copilot helped at each step | `REFLECTION.md` (Steps 1-4, what Copilot did not do). |

## Testing and verification

Contract tests (no dependencies, Node.js):

```bash
node tests/contracts/validate-contracts.mjs
```

They check that the examples in `docs/examples/` match the schemas in `contracts/`, that
deliberately broken payloads are rejected (missing category, negative price, wrong types, extra
properties, invalid status codes), and that key constants stay aligned between the client, the
server and the contract.

Manual checks:

- `ServerApp/ServerApp.http` contains ready-to-send requests covering every route, including the
  validation error and the 404.
- In the browser, open DevTools > Network: loading `/products` shows one `GET /api/productlist`
  request with status 200 and `application/json`; a second navigation within the TTL reuses the
  cache (no new request); **Refresh from API** sends a new request.
- Stop the API and load `/products`: the page shows "The inventory service is unreachable..."
  with a **Try again** button instead of crashing.

## Limitations and next steps

- The store is in memory and resets when the API restarts; a real deployment would replace
  `InventoryStore` with EF Core without changing the endpoints or DTOs.
- There is no authentication: the course material mentions JWT for production APIs, and adding
  it would be the natural next step (a JWT bearer handler on the server, an `Authorization`
  header on the client). It is intentionally out of scope for this integration sample.
- Writes (POST, PUT, DELETE) are exposed by the API and documented in `ServerApp.http`, but the
  Blazor UI only reads the product list, which is what the integration activities asked for.
