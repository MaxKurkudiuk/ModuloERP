# API Route Ownership — ModuloERP

**Status:** Stage 32 Крок 4 (2026-12-31). Living document — update it when a
route group moves to its own service (the Inventory prefix moved in Stage 32;
the remaining groups follow in Stage 33–34) and when the compatibility alias
is retired.
**Related:** `Docs/Architecture/Context-Map.md`,
`Docs/Stages/Stage 31_Service-Boundaries-Decoupling-Plan.md` (Крок 6),
Stage 32/33/34 plans, `ERP.API/Middleware/ApiVersioningMiddleware.cs`,
`ERP.API/Middleware/CorrelationIdMiddleware.cs`.

Purpose: the «route → future service» map is the prerequisite for the physical
service extraction (Stage 32–34): the gateway (Stage 32) routes by the
`/api/v1` prefix, and the Stage 32/33/34 plans all list this document as a
start-condition (Stage 32 :5, Stage 33 :5, Stage 34 :5/:46). The prediction
that an extraction only swaps the host behind a prefix — no client-visible
route change — is half-history: the Inventory prefix is the first realized
case (Stage 32). During the transition BOTH hosts serve it and `ERP.Gateway`
(YARP, Stage 32 Крок 1) routes `/api[/v1]/warehouses|stocks` to the
`inventory` cluster — cutover is Stage 32 Крок 5, instant rollback via
`Gateway:Routes:inventory:Enabled=false` (routes fall back to the monolith
cluster without a rebuild; both hosts read the same `erp_inventory` data).

---

## Route map

Canonical prefix `/api/v1/...` since Stage 31 Крок 6 (the compatibility alias
`/api/...` is described below). All 23 controllers, grouped by prefix:

| Route prefix | Future service | Current module / host | Controllers |
|---|---|---|---|
| `/api/v1/auth`, `/api/v1/profile`, `/api/v1/users`, `/api/v1/items`, `/api/v1/core/*` | Core | `ERP.Core` / `ERP.API/Controllers` (hosted) | `AuthController`, `ProfileController`, `UsersController`, `ItemsController`, `MessagingController` (`ERP.Messaging.Admin`), `OutboxesController` |
| `/api/v1/warehouses`, `/api/v1/stocks` | Inventory (`ERP.Services.Inventory` — extracted, Stage 32) | `ERP.Modules.Inventory` served by BOTH `ERP.API/Controllers` (legacy until Stage 33/38) and `ERP.Services.Inventory/Controllers` (thin copies, same routes/roles) | `WarehousesController`, `StocksController`¹ |
| `/api/v1/orders` | Sales | `ERP.Modules.Sales` | `OrdersController` |
| `/api/v1/finance`, `/api/v1/finance/invoices`, `/api/v1/finance/rates`, `/api/v1/fiscal` | Finance | `ERP.Modules.Finance` | `FinanceController`, `InvoicesController`, `RatesController`, `FiscalController` |
| `/api/v1/analytics`, `/api/v1/analytics/read-models` | Analytics | `ERP.Modules.Analytics` | `AnalyticsController`, `ReadModelsController` |
| `/api/v1/purchasing/*` (`orders`, `reorder`, `reorder-rules`, `suppliers`) | Purchasing | `ERP.Modules.Purchasing` | `PurchaseOrdersController`, `ReorderController`, `ReorderRulesController`, `SuppliersController` |
| `/api/v1/crm/*` (`customers`, `loyalty`, `discount-rules`) | CRM | `ERP.Modules.CRM` | `CustomersController`, `LoyaltyController`, `DiscountRulesController` |
| `/api/v1/delivery` | Delivery | `ERP.Modules.Delivery` | `DeliveryController` |

¹ `StocksController` writes and exports through `ERP.Modules.Inventory`, but
the read GETs now differ per host: the extracted service answers
`GET /api/stocks/{warehouseId}` and `GET /api/stocks/movements` with its OWN
`StockReadService` — direct `InventoryDbContext` reads over `erp_inventory`
(the service owns that data; no cross-service read), with an `ICatalogReader`
HTTP client for catalog names/codes (degrading to «—»). Parity with the former
Analytics-backed responses (ordering, clamps, Ukrainian 404 texts) is pinned
by `InventoryReadQueryTests`/`HttpCatalogReaderDegradationTests`. The MONOLITH
keeps the Analytics-backed path (`GetStockLevelsQuery`/`GetStockMovementsQuery`
over the `analytics` read models) until its Inventory controllers are removed
(Stage 33/38) — after the gateway cutover it serves rollback traffic only.

Non-`/api` paths are host-level and never move with a module: `/health*`,
`/metrics`, `/swagger`. `ERP.Services.Inventory` exposes its own anonymous
`/health`, `/health/ready`, `/health/live`, `/metrics` and an
`X-Service-Version` header (the gateway does not proxy `/health`); the
role-gated `/health*` endpoints of `ERP.API` are unaffected.

---

## API versioning

- **Canonical:** `/api/v1/...` — every controller declares it
  (`[Route("api/v1/...")]`). The Swagger doc was already titled `v1`, so the
  UI paths now match the canonical routes.
- **Compatibility alias:** `/api/...` — `ApiVersioningMiddleware` rewrites it
  onto `/api/v1/...` **before endpoint routing** (an explicit `UseRouting()`
  in `Program.cs` pins the match-point after the rewrite). The rewrite is
  segment-boundary safe (`/apiary/...` is untouched), preserves the query
  string, and leaves non-`/api` paths (`/health`, `/metrics`, `/swagger`)
  alone.
- **Version passthrough:** a path that already carries a version segment
  (`^v\d+$`, e.g. `/api/v2/...`) passes through untouched — a future version
  must never be silently folded into v1 (it 404s until that version exists).
- **Who is on the alias (deliberately, transition period):** the Angular app
  (`ApiService` base `/api`, dev fallback `https://localhost:7001/api`), the
  containerized nginx proxy (`location /api/`), the `ERP.API.http` examples
  and the existing integration tests.
- **Retirement plan:** the Stage 32+ gateway routes by the `/api/v1` prefix;
  retiring the alias is deleting the rewrite layer — no route itself changes.

---

## Error contract

Fixed by Stage 31 Крок 6 as documentation — the code was **not** changed (the
format was already unified). Two response shapes:

- `application/problem+json` `{ title, status, detail }` — written by
  `ExceptionHandlingMiddleware` for domain exceptions;
- `ValidationProblem` (400) — FluentValidation failures.

| Code | Meaning | Current mapping |
|---|---|---|
| 400 | Invalid operation / validation | `InvalidOperationException`, FluentValidation `ValidationProblem` |
| 401 / 403 | JWT authentication / authorization | ASP.NET Core authN/authZ |
| 404 | Resource not found | `KeyNotFoundException` |
| 409 | Conflict — state or stock | `InsufficientStockException`, `InvalidOrderStatusTransitionException`, `DuplicateResourceException`, `OperationInProgressException` |
| 422 | **Reserved** — business-rule validation | Not used today: business rules currently map onto 409/400 |
| 502 | Upstream/carrier answered with a rejected or invalid response | `DeliveryApiException` — carrier-down currently maps here too; separating it onto 503 is a separate future step (architect M-2), not this delta |
| 503 | Messaging broker unavailable | `MessagingUnavailableException` (defense in depth — the messaging controller already catches it and answers 503 itself) |
| 500 | Unexpected error | fallback arm |

A full migration to RFC 7807 `ProblemDetails` is Stage 32+ (Stage 31 plan,
«Поза межами Stage 31»).

---

## Correlation

- **Header:** `X-Correlation-Id` — the gateway/client may supply it;
  otherwise (or when the charset is invalid — allowlist
  `^[A-Za-z0-9._-]{1,128}$`) a fresh GUID is generated.
- **Echo:** the id is echoed on the response so clients/gateways can
  correlate. The dev CORS policy exposes the header for browser JS on
  `:4200` (the same-origin nginx flow needs no exposure).
- **Logs:** the id is pushed into the logging scope (`BeginScope`), so every
  log line of the request carries it.
- **Events:** `CorrelationContext` (AsyncLocal, `ERP.Core`) carries the id
  through the request flow; `EventPublisher` stamps it onto
  `IntegrationEvent.CorrelationId` at the publish boundary. An explicit
  call-site value always wins; background publishes (no ambient context)
  carry `null`.

---

*Created 2026-12-25 as part of Stage 31 Крок 6.*
