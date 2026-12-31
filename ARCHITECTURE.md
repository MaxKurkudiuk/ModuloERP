# Architecture

ModuloERP is a modular-monolith ERP: a .NET 10/ASP.NET Core API backed by PostgreSQL 17,
with an Angular 21 SPA. Business capabilities are split into module class libraries that
share a small kernel but own their data, while a thin shared API host exposes them.

This document is generated from the GitNexus knowledge graph for **ModuloERP** (indexed
at HEAD on 2026-12-07): 779 files, 8,766 nodes, 19,073 edges, 508 clusters, and 395
execution flows. Graph traces are supplemented with source inspection where static
analysis stops at an interface or a MediatR publication boundary. The Stage 29
sections (observability, deployment and CI) were added manually on 2026-12-21,
the Stage 30 integration-bus sections on 2026-12-22 and the Stage 32
gateway/extraction sections on 2026-12-31 — the knowledge graph does not model
Dockerfiles, compose services, workflows, the RabbitMQ bus or the gateway
(see `Docs/ADR/0001-rabbitmq-masstransit.md` and `Docs/ADR/0005-yarp-gateway.md`).

## System at a glance

```text
Angular SPA (erp-frontend)
        │  HTTPS/JSON + Bearer JWT — host dev: gateway https://localhost:7001 / http://localhost:5001;
        │  compose: nginx erp_frontend (:4300) same-origin /api → erp_gateway (published 127.0.0.1:5010)
        ▼
ERP.Gateway (YARP, Stage 32)  ── routing, JWT validation, CORS, rate limiting, X-Correlation-Id,
        │                         health/metrics; no DbContext/business logic (GatewayBoundaryTests);
        │                         rollback flag Gateway:Routes:inventory:Enabled (ADR 0005)
        ├── /api/warehouses|stocks/*  (+ /api/v1/... rewritten to the bare paths)
        │       ▼
        │  ERP.Services.Inventory — first extracted service (Stage 32, ADR 0006):
        │  host dev http://localhost:5101, compose-internal erp_inventory:8080 (published :5101 for probing);
        │  own StockReadService reads, HttpCatalogReader, MassTransit bus outbox on InventoryDbContext
        │       └── dedicated database erp_inventory (schema inventory) — shared with the monolith until Stage 33/38
        │
        └── everything else (/api/orders, /api/auth, catch-all /api/{**})
                ▼
ERP.API (monolith)  ── controllers, validation, auth, error mapping, DI composition
        │
        ├── ERP.Core           shared kernel: users, catalog, JWT, events, exceptions
        ├── ERP.Contracts      integration-event contracts (zero references)
        ├── ERP.Messaging      MassTransit/RabbitMQ bus: composition root, DLQ admin
        ├── ERP.Modules.Inventory   warehouses, stock, stock-movement journal (module library — hosted by both hosts)
        ├── ERP.Modules.Sales       orders, prices, order lifecycle, CRM pricing hooks
        ├── ERP.Modules.CRM         customers, interactions, loyalty, discounts, RFM
        ├── ERP.Modules.Purchasing  suppliers, purchase orders, receipts, reorder
        ├── ERP.Modules.Delivery    carriers (Nova Poshta / Ukrposhta): ТТН, tracking, sync
        ├── ERP.Modules.Finance     invoices, transactions, NBU rates, fiscal receipts (ПРРО)
        └── ERP.Modules.Analytics   analytics schema: read models + projections
        │
        ▼
PostgreSQL 17 — modulo_erp_db (core · sales · crm · purchasing · delivery · finance + analytics;
                inventory schema frozen) + dedicated erp_inventory (Stage 32 Крок 3)
RabbitMQ 4    — integration bus (Stage 30): 19 per-event queues `erp-api-<module>-<event>`
                (+ `erp-inventory-<consumer>` for the extracted service's queue prefix) and `<queue>_error`
                DLQs, selected by `Messaging:Mode` (InProcess default / Dual / Broker)
```

In development the full stack runs containerized (`docker compose up -d`): the
nginx-served SPA (`erp_frontend`, :4300) reverse-proxies `/api` same-origin to
the gateway (`erp_gateway`, published on `127.0.0.1:5010` — the public entry
since the Stage 32 Крок 5 cutover; `erp_api` is internal-only behind it), the
extracted Inventory service (`erp_inventory`, internal `:8080`, published on
`127.0.0.1:5101` for direct probing) joins the `inventory` cluster, the
RabbitMQ broker (`erp_rabbitmq`, :5672/:15672 loopback, Stage 30 — inert
under the monolith's default `Messaging:Mode=InProcess`, while the container
API runs `Dual` and the Inventory service requires the bus) backs the
integration bus, and Prometheus/Grafana/postgres_exporter observe the API,
the gateway, the service and the database. See «Deployment and CI» below.

## Functional areas

GitNexus reports 508 Leiden clusters. They mostly separate implementation layers and
individual Angular pages (`Services`, `Controllers`, `DTOs`, `Order-list`,
`Stock-management`, `Invoice-list`, `Transactions`, `Customer-details`, etc.), so the
module/project boundaries below are the reliable architectural unit.

| Area | Location | Owns / responsibility |
|---|---|---|
| API gateway | `ERP.Gateway/` | YARP reverse proxy (Stage 32 Крок 1, ADR 0005): the single entry point — route table (orders-write, inventory both prefixes, auth anonymous, catch-all monolith), JWT validation (default claim mapping, same secret/issuer/audience), CORS `Frontend`, partitioned rate limiting (`api`/`orders-write`/`auth`), `X-Correlation-Id` generate/forward/echo, Ukrainian ProblemDetails (401/403/429/502), health/metrics, rollback flag `Gateway:Routes:inventory:Enabled`; no DbContext/business logic (`GatewayBoundaryTests`) |
| API host | `ERP.API/` | HTTP endpoints (including the Admin `users` and `core/outbox` APIs), JWT authentication/authorization, FluentValidation dispatch, exception-to-HTTP mapping, DI composition, Swagger, background workers; canonical `/api/v1` routes + the `/api` alias rewrite — «route → future service» map: `Docs/Architecture/Api-Route-Ownership.md` (Stage 31 Крок 6). Since Stage 32 the Inventory controllers remain registered during the transition (rollback target; removal after stabilization — Stage 38) and its `InventoryDbContext` points at the dedicated `erp_inventory` database |
| Inventory service | `ERP.Services.Inventory/` | The first extracted service (Stage 32 Крок 2, ADR 0006): bare `/api/warehouses` + `/api/stocks` controllers (roles mirrored from the monolith), own `StockReadService` reads, `HttpCatalogReader` for catalog names («—» degradation parity), MassTransit bus outbox on `InventoryDbContext` + flushing `BusEventPublisher`, module consumers (`erp-inventory` queue prefix), anonymous `/health*` + `/metrics`, `X-Service-Version`; references only the Inventory module/Contracts/Messaging (`InventoryServiceBoundaryTests`); dedicated database `erp_inventory` |
| Shared kernel | `ERP.Core/` | `CoreDbContext` (`core` schema: `Users` with role/status, catalog `Items`), `UserAdminService`, JWT token service, shared MediatR events and behaviors, shared DTOs/exceptions, `IEventPublisher` (contract-event journaling), in-process `ICatalogReader` (`CoreCatalogReader`, Stage 31 Крок 4) |
| Integration contracts | `ERP.Contracts/` | 18 integration-event contracts (Stage 31 Крок 4: +`ShipmentSynced`/`ShipmentDelivered`) + base envelope + three in-process read contracts (`ICatalogReader`/`IOrderReader`/`IInventoryReader` — HTTP swap Stage 32/34); immutable records of primitives and own DTOs only, **zero project/package references** (Stage 30 — future services consume the same contracts) |
| Integration bus | `ERP.Messaging/` | MassTransit composition root: `AddErpMessaging` (bus only when `Messaging:Mode != InProcess` **and** `RabbitMq:Enabled`), mode-aware outbox contract dispatchers (Bridge/Dual/Bus), Admin queue/DLQ service, RabbitMQ health check |
| Inventory | `ERP.Modules.Inventory/` | `inventory` schema: `Warehouses`, `Stocks`, append-only `StockMovements`; stock adjustment/transfer; reacts to sales and purchase-receipt events; serves warehouse/stock reads via the `IInventoryReader` contract (Stage 31 Крок 4). Since Stage 32 a **shared module library**: its DI composition point `AddInventoryModule()` is used by both the monolith and `ERP.Services.Inventory`, and the HTTP warehouse/stock surface is served by the extracted service after the Крок 5 cutover |
| Sales | `ERP.Modules.Sales/` | `sales` schema: `Orders`, `OrderItems`; order creation (priced by CRM, optional delivery prefill), status/payment transitions, cancellation compensation, `ShippedAt` stamp; delivery tracking mirror (`TrackingNumber`, `ShippingProviderId`, `ShippedAt`, `DeliveryCost`, `DeliveryStatus` — applied by Sales' shipment consumers/bridge handlers from Delivery's post-commit facts, Stage 31 Крок 4); publishes order events; consumes `ShipmentSynced`/`ShipmentDelivered` (Крок 4) |
| CRM | `ERP.Modules.CRM/` | `crm` schema: `Customers`, `CustomerInteractions`, `CustomerOrders`, `LoyaltyAccounts`, `LoyaltyTransactions`, `DiscountRules`; customer directory/quote, loyalty ledger, discount resolution, LTV/RFM metrics, journal-driven reconcile (replays the Stage 23 journal; no Sales reference since Stage 31 Крок 4); post-commit order handlers |
| Purchasing | `ERP.Modules.Purchasing/` | `purchasing` schema: `Suppliers`, `SupplierItems`, `PurchaseOrders`, `PurchaseOrderItems`, `ReorderRules`; price lists, order lifecycle, receipt event publisher, reorder suggestions/drafts; item/warehouse/stock reads via `ICatalogReader`/`IInventoryReader` (no Inventory reference since Stage 31 Крок 4) |
| Finance | `ERP.Modules.Finance/` | `finance` schema: `Invoices`, `InvoiceItems`, `FinancialTransactions`, `CurrencyRates`, `FiscalReceipts`, `CommittedOrders`/`CommittedOrderLines` (own projection of the committed-order fact, Stage 31 Крок 2); invoice sync from its own projection, payment facts published as `InvoicePaid`/`InvoiceVoided` integration events (ADR 0003 — no Sales dependency), NBU rates, profit summary; ПРРО fiscalization (Checkbox / Вчасно.Каса typed clients) issuing a receipt on the committed `Paid` transition with a Failed-row repair path |
| Delivery | `ERP.Modules.Delivery/` | `delivery` schema: `DeliveryProviders`, `Shipments` (unique `OrderId`), `ShipmentTracking` (append-only carrier history); Nova Poshta / Ukrposhta typed HTTP clients, ТТН creation, tracking sync/sweep; order lookup via the `IOrderReader` contract and the Sales mirror via post-commit `ShipmentSynced`/`ShipmentDelivered` facts (Stage 31 Крок 4 — no Sales reference); listens to `OrderStatusChangedCommittedEvent` (`Shipped` advances a `Created` shipment to `InTransit`) |
| Analytics | `ERP.Modules.Analytics/` | `analytics` schema: CQRS read models (`ItemReadModels`, `WarehouseReadModels`, `StockLevelReadModels`, `StockMovementReadModels`, `OrderReadModels`, `ProjectionCheckpoints`); payload-only projections fed by integration-event facts and journal replay (`IIntegrationEventJournal`, Stage 31 Крок 3 — references ERP.Core/ERP.Contracts only, no foreign DbContexts), MediatR queries serve dashboard/stock/movement reads, rebuild/reconcile/status operations repair drift |
| Frontend | `erp-frontend/` | Angular 21 standalone SPA; lazy feature routes (`crm`, `purchasing`, `delivery`, `fiscal`, `admin`, …), auth/guest/admin guards, JWT interceptor, global error/toast handling |
| Test harness | `ERP.IntegrationTests/` | HTTP-level tests through `WebApplicationFactory<Program>` and a shared Testcontainers PostgreSQL database; Stage 31 Крок 6 adds `ApiVersioningTests`/`CorrelationIdTests` and an `EventPublisher` correlation-stamping harness (commit series 31.6.x) |
| Architecture tests | `ERP.ArchitectureTests/` | Metadata-only boundary rules (module boundaries, contracts, thin controllers) — no host/database; CI fail-fast step (Stage 31 Крок 5) |
| Containerization & CI | `Dockerfile`, `erp-frontend/Dockerfile`, `docker-compose.yml`, `prometheus/`, `grafana/`, `.github/workflows/` | Container images (API, frontend + nginx), the compose dev stack, monitoring configs, GitHub Actions CI |

### Project dependencies

```text
ERP.API       → ERP.Core, ERP.Messaging, Inventory, Sales, CRM, Purchasing, Delivery, Finance, Analytics
ERP.Gateway   → (none — no ProjectReferences; YARP/JwtBearer/rate-limit packages only, ADR 0005)
ERP.Services.Inventory → ERP.Modules.Inventory, ERP.Contracts, ERP.Messaging
                         (no CoreDbContext, no sibling modules — InventoryServiceBoundaryTests, ADR 0006)
Purchasing    → ERP.Core, ERP.Contracts            (no Inventory reference since Stage 31 Крок 4; stock reads via IInventoryReader)
CRM           → ERP.Core, ERP.Contracts            (no Sales reference since Stage 31 Крок 4; reconcile replays the journal)
Delivery      → ERP.Core, ERP.Contracts            (no Sales reference since Stage 31 Крок 4; reads via IOrderReader, writes via facts)
Finance       → ERP.Core, ERP.Contracts            (no Sales reference since Stage 31 Крок 2)
Analytics     → ERP.Core, ERP.Contracts            (no Inventory/Sales references since Stage 31 Крок 3)
Inventory     → ERP.Core, ERP.Contracts
Sales         → ERP.Core, ERP.Contracts
ERP.Messaging → ERP.Core, ERP.Contracts
ERP.Contracts → (none — zero project/package references)
```

Every module references `ERP.Contracts` — for event types and the three in-process
read contracts (`ICatalogReader`, `IOrderReader`, `IInventoryReader`; Stage 31 Крок 4 —
ACL-like, swapped to HTTP clients at Stage 32/34 without touching consumer code).
`ERP.Messaging` is referenced by `ERP.API` (the monolith's bus composition —
`MessagingExtension`: per-context EF outbox scaffolding + module consumer
assemblies via `AddConsumers`, dispatcher selection per `Messaging:Mode`) and,
since Stage 32, by `ERP.Services.Inventory` (its own composition —
`ConfigureInventoryMessaging`: bus outbox on `InventoryDbContext` + the
module's consumer assembly). `ERP.Gateway` references neither — it is a pure
proxy (ADR 0005).

No module references another module: the `CRM`/`Delivery` → Sales and
`Purchasing` → Inventory references were dropped in Stage 31 Крок 4 —
enforced by `ERP.ArchitectureTests` (Stage 31 Крок 5): a new cross-module
call goes only through `ERP.Contracts` + the bus or an HTTP client, never
through a `ProjectReference` to a sibling module. CRM reconcile no
longer pages `sales."Orders"` — it replays the Stage 23 journal through
`IIntegrationEventJournal` (CRM-owned `CustomerOrderStatus` enum; a status guard keeps
a committed-only fold from rolling back live-applied statuses); Delivery reads an order
recipient via `IOrderReader` (missing → 404) and mirrors tracking back through
post-commit `ShipmentSynced`/`ShipmentDelivered` facts applied by Sales' consumers and
bridge handlers. `Finance` is decoupled as of Stage 31 Крок 2 (ADR 0003): invoice payment
facts travel as `InvoicePaid`/`InvoiceVoided` integration events applied by Sales
consumers, and `/sync` plus the fiscal receipt data read Finance's own
`CommittedOrders` projection instead of `sales."Orders"`/`ISalesService`. `Analytics` is
decoupled as of Stage 31 Крок 3: its rebuild/reconcile/status services no longer read
Core/Inventory/Sales — they replay the Stage 23 journal through the
`IIntegrationEventJournal` read contract, and the projections consume integration-event
payloads only. `Purchasing` validates items via `ICatalogReader` and warehouses/stock via
`IInventoryReader`. All are deliberately narrow cross-context integrations, not a
license for arbitrary joins.

## Data ownership

- One PostgreSQL instance, eight schemas: `core`, `inventory`, `sales`, `crm`,
  `purchasing`, `delivery`, `finance`, and `analytics` — but since Stage 32
  Крок 3 the `inventory` schema lives in a **dedicated database
  `erp_inventory`** (ADR 0006): both `ERP.Services.Inventory` and, for the
  transition period, the monolith's `InventoryDbContext` point at it through
  `ConnectionStrings:Inventory` (fail-fast in both hosts) — one database, one
  schema, no dual-write. The old `modulo_erp_db.inventory` schema stays
  frozen until Stage 33/38 (rollback safety; stale `__EFMigrationsHistory`
  rows are cleaned at Stage 38). Data moved per-table via
  `pg_dump --data-only --column-inserts` in FK order (`Warehouses` →
  `Stocks` → `StockMovements`); pg_dump `setval` calls advanced the identity
  sequences; parity verified with `scripts/verify-inventory-migration.sql`.
- Core, Inventory, Sales, CRM, Purchasing, Delivery, Finance, and Analytics each own a
  `DbContext`, entity configurations, and migrations. `analytics` holds only derived read
  models and projection checkpoints; no other module writes to it.
- Migration order matters: CRM must run before Sales, because
  `ReplaceCustomerInfoWithCrm` backfills `crm."Customers"`/`"CustomerOrders"` from the
  legacy `sales."Orders"."CustomerInfo"` column. `AnalyticsDbContext` runs last, after
  every source schema.
- `sales."Orders"` stores a CRM reference plus a snapshot: `CustomerId?` (null only for
  legacy rows), `CustomerName`/`CustomerPhone`, and the price breakdown
  (`Subtotal`, `DiscountPercent`, `DiscountAmount`, `PointsRedeemed`,
  `PointsDiscountAmount`, `TotalAmount`). Stage 28 added the delivery mirror:
  `TrackingNumber?`, `ShippingProviderId?` (plain cross-schema int, no FK), `ShippedAt?`,
  `DeliveryCost`, `DeliveryStatus` (string enum) — written only by Sales' shipment
  consumers/bridge handlers (`UpdateOrderDeliveryAsync`) reacting to Delivery's
  post-commit facts (Stage 31 Крок 4); `ShippedAt` is stamped on the Sales transition
  path (`UpdateOrderStatusAsync`).
- `delivery."Shipments"."OrderId"` is unique (one ТТН per order; a repeat is a 409) and
  `ShipmentTracking` is append-only carrier data — local status advances (the `Shipped`
  order event listener) never write tracking rows.
- Cross-schema references (`ItemId`, `OrderId`, `InvoiceId`, `CustomerId`, …) are plain
  integers, not foreign keys. Referential integrity across modules is application-level.
- User accounts are never deleted: `core."Users"."Status"`
  (`Active`/`PendingApproval`/`Blocked`, stored as a string) is the soft lifecycle, and
  an administrator cannot block themselves or change their own role.
- PostgreSQL identifiers are PascalCase and quoted (`core."Users"`); Npgsql folds
  unquoted identifiers to lowercase.
- Timestamps crossing the API are UTC (`timestamptz`); Npgsql rejects
  `DateTimeKind.Unspecified`.

## Key execution flows

The knowledge graph’s process list is dominated by Angular state transitions
(`OnTypeChange`, `NextPage`, filter handlers). The flows below were selected for
business importance, with their graph traces and the event fan-out that static analysis
does not follow.

### 1. Create an order

**Graph trace:** `CreateOrder` (`OrdersController`) → `CreateOrderAsync` (`SalesService`)
→ `OrderCreatedEvent`.

1. `OrdersController.CreateOrder` validates `CreateOrderDto`
   (`warehouseId`, `customerId`, `redeemPoints`, `items`) and reads the user id from the
   JWT.
2. `SalesService.CreateOrderAsync` opens a Sales transaction, loads prices through the
   `ICatalogReader` read contract (Stage 31 Крок 4 — no `CoreDbContext` in Sales; price
   is a historical fact, ADR 0004 §5), computes the subtotal, and snapshots each price
   into `OrderItem.PriceAtSale`.
3. It calls `ICustomerDirectory.GetForOrderAsync(customerId, subtotal, redeemPoints)`:
   unknown customers → 404, blocked/inactive → 400, and the quote supplies the tier/rule
   discount, the clamped points, the `CustomerName`/`CustomerPhone` snapshot and the
   amount payable. Sales never prices a customer itself.
4. It saves the order with the snapshot and breakdown and publishes `OrderCreatedEvent`
   **inside** the transaction.
5. Inventory’s `OrderCreatedEventHandler` checks stock for the warehouse, decrements it,
   and appends an Outbound `StockMovement`. Insufficient stock throws
   `InsufficientStockException` → HTTP 409, and the Sales transaction rolls back.
6. After commit, Sales publishes `OrderCommittedEvent`. Finance’s handler creates one
   invoice per order (idempotent); CRM’s handler projects the order, reserves the quoted
   points and recomputes LTV/RFM/tier. Failures are logged, not surfaced; missing
   invoices are recoverable with `POST /api/finance/invoices/sync`, and CRM can repair
   its projection with `POST /api/crm/customers/reconcile`.

   Stage 30 note: the post-commit events are contract-shaped — `IEventPublisher`
   journals them for the bus in every mode, and `Dual` additionally delivers them
   through RabbitMQ to the module consumers. The in-transaction
   `OrderCreatedEvent` stock decrement stays on MediatR until the Stage 33
   reservation saga (MT 8.5.13 collapses `UseBusOutbox` to one bus context).

### 2. Adjust stock

**Graph trace:** `AdjustStock` (`StocksController`) → `AdjustStockAsync`
(`InventoryService`) → `StockMovement`.

1. The controller accepts `{ warehouseId, itemId, quantity }`.
2. `InventoryService.AdjustStockAsync` creates or updates the matching `Stock` row.
3. It appends an `Inbound`/`Outbound` `StockMovement` in the same `SaveChanges`, so the
   quantity and journal cannot diverge.
4. The resulting `StockDto` is returned. Stock transfer moves both stock legs in one
   transaction and appends a single `Transfer` journal row.

   Stage 32 note: since the Крок 5 cutover the warehouses/stocks HTTP surface is served by
   `ERP.Services.Inventory` behind the gateway (own `StockReadService` reads; parity with the
   monolith pinned by `InventoryServiceParityTests`, ADR 0006). The monolith controllers stay
   registered as the rollback target (`Gateway:Routes:inventory:Enabled=false`), and both hosts
   write the same `erp_inventory` database.

### 3. Mark an invoice paid/void (Stage 31 Крок 2 event flow)

**Graph trace (pre-decoupling):** `UpdateInvoiceStatus` (`InvoicesController`) →
`UpdateInvoiceStatusAsync` (`InvoiceService`) → `UpdateOrderPaymentStatusAsync`
(`SalesService`) → `GetOrderAsync` → `ToDetailsAsync` → `OrderDetailsDto`.
The synchronous tail no longer exists — since Stage 31 Крок 2 (ADR 0003) the
payment fact travels as an integration event.

1. Finance validates the transition (`Issued → Paid | Void`; repeating the
   same status is a no-op without the sync flag).
2. It updates `Invoice.Status` (and `PaidAt` when paid).
3. Marking an invoice paid also writes an `Income`/`Sales` `FinancialTransaction` with a
   deterministic `SourceKey` (`invoice:{id}:income`), preventing duplicate accrual.
4. Post-commit, `InvoiceService` journals `InvoicePaidIntegrationEvent` /
   `InvoiceVoidedIntegrationEvent` through `IEventPublisher` (Stage 23 journal,
   decision D1 — not inside the invoice transaction: its `CoreDbContext` journal
   is not shareable with the invoice transaction, and MT 8.5.13 collapses
   bus-outbox interception to one bus context). The refreshed `InvoiceDto` is
   returned with `paymentSyncPending = true` — the response never guarantees
   the synchronous order update.
5. In `Dual`/`Broker` modes the Sales consumers (`SalesInvoicePaidConsumer` /
   `SalesInvoiceVoidedConsumer`) apply `Order.PaymentStatus` through
   `SalesService.UpdateOrderPaymentStatusAsync` (state-based idempotency; a
   missing order is logged and acked, a terminal-state mismatch propagates to
   retry → DLQ) and republish `PaymentStatusChangedIntegrationEvent` for
   Analytics/CRM (no consumer yet — published fact). Under the default
   `InProcess` the fact is journaled but not delivered: the sync needs the bus
   modes (the containerized stack runs `Dual`).

### 4. Record a finance transaction

**Graph trace:** `CreateTransaction` (`FinanceController`) →
`CreateFinancialTransactionAsync` (`InvoiceService`) → `GetRateAsync`
(`CurrencyRateService`) → `CurrencyRate`.

1. Finance maps the string type/category to enums and rejects mismatched pairs.
2. UAH uses rate `1`; a supplied rate is accepted; otherwise the NBU rate for the
   occurrence date is resolved through `ICurrencyRateService`.
3. `AmountBase` is stored alongside the original amount/currency/rate.
4. The transaction is persisted and returned as `FinancialTransactionDto`.
5. `NbuRateService` is a typed `HttpClient` pointed at `Nbu:BaseUrl`; rates can also be
   refreshed explicitly through `POST /api/finance/rates/refresh`.

### 5. Log in

**Graph trace:** `Login` (`AuthController`) → `ToResponse` → `GenerateToken`
(`IJwtTokenService`).

1. `AuthController` loads the user by email and verifies the BCrypt hash.
2. Accounts in `PendingApproval` are rejected with HTTP 403 until an administrator
   activates them; `Blocked` accounts are rejected with their own 403 message.
3. `JwtTokenService` issues an HMAC-SHA256 token with `sub`, email, display name, and
   role claims.
4. The SPA stores the token and attaches it through `authInterceptor`; `authGuard`,
   `guestGuard` and `adminGuard` control route access.

### 6. Preview a CRM quote and redeem points

**Graph trace:** `GetQuote` (`CustomersController`) → `GetQuoteAsync` (`CustomerService`)
→ `CustomerDirectory` → `DiscountService` / `LoyaltyMath`.

1. The controller validates `CustomerQuoteRequestDto` (`subtotal`, `redeemPoints`).
2. `CustomerDirectory` loads the customer and loyalty account (a missing account falls
   back to Bronze/0 **without writing**), rejecting unknown ids (404) and
   blocked/inactive customers (400).
3. `DiscountService.ResolveAsync` compares the tier base percentage with the best active
   discount rule (tier/segment/min-amount/validity/priority) and caps it at the subtotal.
4. `LoyaltyMath.MaxRedeemable` clamps points to
   `min(balance, 20 % of subtotal, subtotal − discount)`; 1 point = 1 UAH.
5. The DTO returns tier/rule names, subtotal, discount, points and `TotalAmount`.
   Nothing is written or reserved — the same directory is called again on save, and the
   post-commit CRM handler reserves the applied points.

### 7. Receive a purchase order

**Graph trace:** `Receive` (`PurchaseOrdersController`) → `ReceiveOrderAsync`
(`PurchaseOrderService`) → `PurchaseOrderReceivedEvent` → `PurchaseOrderReceivedEventHandler`
(Inventory).

1. Finance-style ordering rules apply: `Ordered → Received` only; repeat receives are
   no-ops.
2. The status and `ReceivedAt` commit **first**, then `PurchaseOrderReceivedEvent` is
   published after commit; an Inventory failure is logged, not returned.
3. Inventory upserts `Stock` per `(WarehouseId, ItemId)` and appends Inbound
   `StockMovement` rows with `Reference = "PO-{id}"`.
4. A filtered unique index on `(Reference, ItemId)` makes the handler idempotent;
   `POST /api/purchasing/orders/{id}/repost` (Admin) re-publishes the event for repair.
   Like the other post-commit events, `PurchaseOrderReceivedEvent` is contract-shaped
   and journaled for the bus in every mode (`Dual` also delivers it to the Inventory
   consumer; Analytics no longer consumes it — the receipt effect is covered by the
   `StockLevelChanged`/`StockMovementRecorded` facts, Stage 31 Крок 3).

### 8. Serve a read from the Analytics read models

**Graph trace:** `GetSummary` (`AnalyticsController`) → `GetDashboardSummaryQuery` →
`GetDashboardSummaryQueryHandler` → `analytics` read models.

1. Dashboard, low-stock, warehouse-stock and stock-movement GETs are MediatR queries
   handled by `ERP.Modules.Analytics`; controllers no longer inject a read service over
   source contexts. Stage 32: through the gateway, `GET /api/stocks/{warehouseId}` and
   `GET /api/stocks/movements` are served by `ERP.Services.Inventory`'s own
   `StockReadService` (parity with these queries, ADR 0006); the dashboard/low-stock
   queries stay Analytics reads in the monolith.
2. Writes stay on their module service and transaction. After commit, the source module
   journals integration-event facts (Stage 31 Крок 3: Inventory publishes absolute
   `StockLevelChanged` + `StockMovementRecorded` facts and the order-deduction/return
   cascade — `ORDER-{orderId}` / `ORD-{orderId}` movements); Analytics projects
   payload-only through handlers/queue jobs — it never reads a source schema.
3. Reads are eventually consistent: a GET immediately after a write may briefly return
   the previous projection. Stock adjust/transfer responses carry the committed
   `StockDto`, so `StockManagement` updates the affected row from the POST response
   instead of reloading and racing the projection.
4. Integration tests configure `Analytics:ProjectionMode=Inline`, which projects inside
   the write path so POST→GET assertions are deterministic. Production uses the bounded
   queue plus a safety-net sweep that replays `StockMovementRecorded` journal rows after
   the movements checkpoint watermark.
5. `POST /api/analytics/read-models/rebuild` (Admin) rebuilds all or selected projections
   by replaying the Stage 23 journal in dependency order (orders: two disjoint passes —
   commits first, then transitions); `POST /reconcile` compares the latest journal fact
   per key against the read models and repairs drift; `GET /status` reports counts,
   checkpoints and the journal backlog. A shared gate returns 409
   (`OperationInProgressException`) while a rebuild or reconcile is already running.

### 9. Administer users (Stage 25)

**Graph trace:** `GetUsers`/`Block`/`UpdateRole` (`UsersController`) →
`GetUsersAsync`/`BlockAsync`/`UpdateRoleAsync` (`UserAdminService`) → `CoreDbContext`.

1. `UsersController` is `[Authorize(Roles = "Admin")]`; it reads the current user id from
   the JWT `sub`/`NameIdentifier` claim (the same helper as `ProfileController`).
2. `UserAdminService` pages `core."Users"` with `ILike` search over email/first/last name
   plus optional status/role filters, newest first, with the page size clamped to 100.
3. Mutations are status/role transitions only: `PendingApproval → Active` (activate),
   `Active|PendingApproval → Blocked` (block), `Blocked → Active` (unblock) and a role
   set. There is no delete path; blocking is the soft alternative.
4. Self-protection lives in the service: blocking yourself or changing your own role
   throws `InvalidOperationException` → 400, unknown ids throw `KeyNotFoundException` →
   404. `PATCH /api/users/{id}/status` is the unified setter the admin table uses.
5. The SPA `/admin` area is lazy and sits behind `adminGuard` (Admin → pages, other roles
   → dashboard, anonymous → login with `returnUrl`); the sidebar shows «Користувачі» and
   «Черга повідомлень» only for Admin. `/admin/outbox` reuses the Stage 23 Admin outbox
   endpoints (list/status/retry/process-now/cleanup) with no new backend.
6. Login re-checks the persisted status: `Blocked` and `PendingApproval` both return 403
   with a Ukrainian message, so a blocked account cannot obtain a new token. An
   already-issued token stays valid until it expires; the 60-minute lifetime bounds that
   window.

### 10. Deliver a paid order and fiscalize the payment (Stage 28; mirror via post-commit facts since Stage 31 Крок 4)

**Graph trace:** `CreateShipment` (`DeliveryController`) → `DeliveryService.CreateShipment`
→ carrier API + post-commit `ShipmentSyncedIntegrationEvent` (journalled → bridge
handlers / bus consumers in Sales); `SyncTrackingStatus` → carrier + `ShipmentSynced`
fact + `ShipmentDelivered` fact on Delivered. Fiscal side: the outbox delivers the
committed `OrderStatusChangedCommittedEvent` (`NewStatus == Paid`) → Finance
`FiscalService`.

1. A `Pending → Paid` transition commits in Sales; the post-commit
   `OrderStatusChangedCommittedEvent` goes through the Stage 23 outbox. Finance's
   handler filters `NewStatus == "Paid"` and issues a fiscal receipt (Checkbox /
   Вчасно.Каса typed client): success stores `Sent` with the receipt number/fiscal sign;
   a provider failure stores a `Failed` row with the error message and never fails the
   order. `POST /api/fiscal/receipts/{id}/reissue` (Admin) retries a `Failed` receipt
   through its own provider; a repeated provider refusal answers 200 with the refreshed
   `Failed` row.
2. A manager creates the ТТН for the Paid order (`POST /api/delivery/shipments`,
   Admin/Manager): `DeliveryService` resolves the order recipient through the
   `IOrderReader` contract (missing order → 404), pre-checks the unique `OrderId`
   (repeat → 409), calls the carrier (failure → `DeliveryApiException` → 502, nothing
   stored), then saves the `Shipment` + first tracking row and, **after commit**,
   publishes `ShipmentSyncedIntegrationEvent` (`TrackingNumber`/`ProviderId`/
   `DeliveryCost`/`DeliveryStatus`). Sales' bridge handlers / bus consumers apply the
   mirror onto the order (`UpdateOrderDeliveryAsync`); a failed publish is logged as a
   warning, never a 500. The mirror therefore lags slightly (eventual consistency),
   while an orphan ТТН stays impossible — the shipment commits first; the `/sync`
   sweep republishes non-terminal shipments (self-heal).
3. `POST /api/delivery/shipments/{id}/sync` (or `sync-all`) polls the carrier, appends an
   append-only `ShipmentTracking` row and publishes the mirror fact. Terminal statuses
   never regress on a stale poll; the delivery-status string is compared, never enum-
   parsed (Крок 2 precedent).
4. When the carrier reports `Delivered`, the sync publishes
   `ShipmentDeliveredIntegrationEvent` (best-effort, same warn-not-500 rule): Sales'
   handler transitions the order to `Shipped` — a non-Shippable order is logged and
   skipped, the sync still answers 200; the same-status no-op makes repeated Delivered
   polls harmless. `ShippedAt` is stamped by the Sales transition.
5. The committed `Shipped` transition is delivered back to Delivery by the outbox: its
   listener advances the order's shipment `Created → InTransit` locally — no carrier call,
   no tracking rows (the tracking table stays pure carrier data), so the automatic path
   cannot loop.

Related graph-visible flows: `UpdateStatus` (`OrdersController`) →
`UpdateOrderStatusAsync` → `GetOrderAsync` → `ToDetailsAsync` → `OrderDetailsDto` covers
the order lifecycle and publishes `OrderStatusChangedCommittedEvent`, which CRM uses to
stamp revenue / earn points once (`Pending → Paid/Shipped`) or restore and reverse them
(`→ Cancelled`); `GetSummary → AnalyticsSummaryDto` and
`GetLowStock → LowStockItemDto` are MediatR queries over the `analytics` read models;
purchasing adds `CreateOrder`/`Receive`/`Generate` (`ReorderService`) → `PurchaseOrder`
flows. Cancelling a paid order restores stock inside the Sales transaction and publishes
the post-commit cancellation event for Finance; Finance does **not** auto-void the
invoice.

## Architecture diagram

```mermaid
flowchart TB
  subgraph Browser["Angular 21 SPA — erp-frontend"]
    UI["Lazy feature pages<br/>auth · dashboard · inventory · sales · crm · catalog · movements · finance · purchasing · delivery · fiscal · profile · admin"]
    API_SVC["ApiService + authInterceptor<br/>Bearer JWT"]
    UI --> API_SVC
  end

  subgraph Gateway["ERP.Gateway — YARP (Stage 32, ADR 0005)"]
    GW["Routing · JWT · CORS · rate limit<br/>X-Correlation-Id · health/metrics<br/>rollback: Gateway:Routes:inventory:Enabled<br/>host dev 7001/5001 · compose :5010 public entry"]
  end

  subgraph Host["ERP.API — .NET 10 host"]
    MW["ExceptionHandlingMiddleware<br/>domain exception to HTTP status"]
    CTRL["Controllers<br/>Auth · Warehouses · Stocks · Orders · Items · Analytics · ReadModels · Users · Outboxes · Finance · Fiscal · Delivery · CRM · Purchasing · Profile"]
    MED["MediatR<br/>integration events + audit behavior"]
    MW --> CTRL
    CTRL --> MED
  end

  subgraph Core["ERP.Core — shared kernel"]
    CORE_DB[("CoreDbContext<br/>core schema<br/>Users · Items · OutboxMessages")]
    CORE_CAT["CoreCatalogReader<br/>in-process ICatalogReader<br/>(HTTP swap — Stage 32/34)"]
    UA["UserAdminService<br/>activate · block · role"]
    JWT["JWT token service"]
    CORE_CAT --> CORE_DB
  end

  subgraph Inventory["ERP.Modules.Inventory — shared module library (both hosts)"]
    INV_SVC["InventoryService<br/>warehouses · stocks · transfers · journal"]
    INV_H["Order event handlers<br/>decrement / restore stock"]
    INV_DB[("InventoryDbContext<br/>inventory schema<br/>Warehouses · Stocks · StockMovements<br/>Stage 32: erp_inventory database — both hosts")]
    INV_SVC --> INV_DB
    INV_H --> INV_DB
  end

  subgraph InvSvc["ERP.Services.Inventory — first extracted service (Stage 32, ADR 0006)"]
    SVC_CTRL["WarehousesController · StocksController<br/>StockReadService (own reads) · HttpCatalogReader<br/>BusEventPublisher (bus outbox + flush)<br/>host dev :5101 · compose erp_inventory:8080"]
    SVC_CTRL -->|"AddInventoryModule()"| INV_SVC
  end

  subgraph Sales["ERP.Modules.Sales"]
    SALES_SVC["SalesService<br/>orders · status transitions · cancellation<br/>customer quote + snapshot"]
    SALES_CONS["SalesInvoicePaidConsumer · SalesInvoiceVoidedConsumer<br/>apply Order.PaymentStatus (ADR 0003)<br/>SalesShipmentSyncedConsumer · SalesShipmentDeliveredConsumer<br/>delivery mirror + Shipped transition (Stage 31 Крок 4)"]
    SALES_DB[("SalesDbContext<br/>sales schema<br/>Orders · OrderItems<br/>customer snapshot + totals")]
    SALES_SVC --> SALES_DB
    SALES_CONS --> SALES_SVC
  end

  subgraph CRM["ERP.Modules.CRM"]
    CRM_SVC["CustomerService · CustomerDirectory<br/>customers · quote · loyalty · discounts"]
    CRM_H["Order committed / status handlers<br/>projection · reserve/earn points · metrics"]
    CRM_MET["CustomerMetricsService · CustomerReconciliationService"]
    CRM_DB[("CrmDbContext<br/>crm schema<br/>Customers · CustomerInteractions<br/>CustomerOrders · LoyaltyAccounts<br/>LoyaltyTransactions · DiscountRules")]
    CRM_SVC --> CRM_DB
    CRM_H --> CRM_DB
    CRM_MET --> CRM_DB
  end

  subgraph Purchasing["ERP.Modules.Purchasing"]
    PUR_SVC["PurchaseOrderService · ReorderService<br/>suppliers · orders · receipts · reorder"]
    PUR_DB[("PurchasingDbContext<br/>purchasing schema<br/>Suppliers · SupplierItems<br/>PurchaseOrders · PurchaseOrderItems · ReorderRules")]
    PUR_SVC --> PUR_DB
  end

  subgraph Delivery["ERP.Modules.Delivery"]
    DEL_SVC["DeliveryService<br/>ТТН creation · tracking sync · sweep"]
    DEL_CAR["NovaPoshtaApiService · UkrposhtaApiService<br/>typed HttpClients (carrier APIs)"]
    DEL_H["OrderStatusChangedCommitted handler<br/>Shipped advances Created → InTransit"]
    DEL_DB[("DeliveryDbContext<br/>delivery schema<br/>DeliveryProviders · Shipments · ShipmentTracking")]
    DEL_SVC --> DEL_CAR
    DEL_SVC --> DEL_DB
    DEL_H --> DEL_DB
  end

  subgraph Finance["ERP.Modules.Finance"]
    FIN_SVC["InvoiceService · FiscalService<br/>invoices · transactions · summaries · ПРРО receipts<br/>no Sales dependency (Stage 31 Крок 2)"]
    FIN_H["Order committed / status handlers<br/>create invoice + projection · observe cancellation<br/>issue fiscal receipt on Paid"]
    FIN_PRR["CheckboxFiscalService · VchasnoCasaFiscalService<br/>typed HttpClients (ПРРО APIs)"]
    RATE["CurrencyRateService<br/>+ NbuRateService"]
    FIN_DB[("FinanceDbContext<br/>finance schema<br/>Invoices · InvoiceItems<br/>FinancialTransactions · CurrencyRates<br/>FiscalReceipts · CommittedOrders projection")]
    FIN_SVC --> FIN_DB
    FIN_SVC --> FIN_PRR
    FIN_H --> FIN_SVC
    FIN_H --> FIN_DB
    RATE --> FIN_DB
  end

  subgraph Analytics["ERP.Modules.Analytics"]
    AN_Q["Queries<br/>summary · low stock · stocks · movements"]
    AN_H["Payload-only handlers/consumers<br/>items · warehouses · stock levels<br/>movements · orders"]
    AN_OP["Rebuild / reconcile / status<br/>Admin operations · journal replay"]
    AN_W["ReadModelQueue + workers<br/>payload projector · watermark sweep"]
    AN_DB[("AnalyticsDbContext<br/>analytics schema<br/>Item · Warehouse · StockLevel<br/>StockMovement · Order read models<br/>ProjectionCheckpoints")]
    AN_Q --> AN_DB
    AN_H --> AN_DB
    AN_OP --> AN_DB
    AN_W --> AN_DB
  end

  subgraph Data["PostgreSQL 17"]
    PG[("modulo_erp_db<br/>core · sales · crm · purchasing · delivery · finance + analytics<br/>(inventory schema frozen until Stage 33/38)")]
    PG2[("erp_inventory<br/>dedicated database (Stage 32 Крок 3)<br/>inventory schema + MassTransit bus outbox")]
  end

  NBU["NBU public API<br/>currency rates"]
  CARRIERS["Nova Poshta / Ukrposhta APIs<br/>ТТН + tracking"]
  PRR["Checkbox / Вчасно.Каса APIs<br/>fiscal receipts"]

  API_SVC -->|"HTTPS JSON"| GW
  GW -->|"everything else (orders · auth · catch-all)"| MW
  GW -->|"/api/warehouses · /api/stocks (+ /api/v1 rewrite)"| SVC_CTRL
  CTRL -->|"DI interfaces"| INV_SVC
  CTRL --> SALES_SVC
  CTRL --> CRM_SVC
  CTRL --> PUR_SVC
  CTRL --> DEL_SVC
  CTRL --> FIN_SVC
  CTRL --> AN_Q
  CTRL --> AN_OP
  CTRL --> JWT
  CTRL --> UA
  UA --> CORE_DB
  CTRL -.->|"users, catalog"| CORE_DB

  SALES_SVC -.->|"read catalog prices via<br/>ICatalogReader"| CORE_CAT
  SALES_SVC -.->|"ICustomerDirectory<br/>authoritative quote"| CRM_SVC
  SALES_SVC -->|"OrderCreatedEvent / OrderCancelledEvent<br/>inside transaction"| MED
  SALES_SVC -->|"OrderCommittedEvent / OrderCancelledCommittedEvent<br/>OrderStatusChangedCommittedEvent · after commit"| MED
  PUR_SVC -->|"PurchaseOrderReceivedEvent<br/>after commit"| MED
  MED --> INV_H
  MED --> FIN_H
  MED --> CRM_H
  MED --> AN_H
  MED --> DEL_H

  CRM_MET -.->|"reconcile: replay Stage 23 journal<br/>(IIntegrationEventJournal, Крок 4)"| CORE_DB
  PUR_SVC -.->|"catalog checks via<br/>ICatalogReader"| CORE_CAT
  PUR_SVC -.->|"stock checks via<br/>IInventoryReader (in-process)"| INV_SVC

  DEL_SVC -.->|"order lookup via<br/>IOrderReader"| SALES_SVC
  DEL_SVC -.->|"ShipmentSynced / ShipmentDelivered<br/>post-commit journal → bridge / consumers (Крок 4)"| SALES_CONS
  DEL_CAR -->|"HTTP"| CARRIERS
  FIN_PRR -->|"HTTP"| PRR

  INV_SVC -.->|"catalog via<br/>ICatalogReader"| CORE_CAT
  SVC_CTRL -.->|"item names/codes via HTTP<br/>(HttpCatalogReader → monolith catalog;<br/>degrades to «—» on failure)"| CTRL
  FIN_SVC -.->|"InvoicePaid / InvoiceVoided<br/>post-commit journal → bus<br/>(Stage 31 Крок 2, ADR 0003)"| SALES_CONS
  AN_OP -.->|"rebuild / reconcile / status<br/>journal replay (IIntegrationEventJournal)"| CORE_DB
  AN_W -.->|"sweep: StockMovementRecorded<br/>journal watermark"| CORE_DB
  RATE -->|"HTTP"| NBU

  CORE_DB --> PG
  INV_DB --> PG2
  SALES_DB --> PG
  CRM_DB --> PG
  PUR_DB --> PG
  DEL_DB --> PG
  FIN_DB --> PG
  AN_DB --> PG
```

## Cross-cutting concerns

### Authentication and authorization

- JWT Bearer authentication is configured in `ERP.API/Extensions/IdentityExtension.cs`;
  the token is issued by `ERP.Core/Services/JwtTokenService`.
- Role checks use `[Authorize(Roles = "Admin,Manager")]` on controllers/actions; the SPA
  mirrors route protection with `authGuard`/`guestGuard`, plus `adminGuard` for `/admin`.
  CRM customer reads
  (list/card/interactions/loyalty/quote/tiers) are `[Authorize]` only because the Sales
  picker needs them for every role; customer writes are `Admin,Manager`, discount-rule
  writes and points/metrics/reconcile are `Admin`. The Analytics dashboard/stock/movement
  GETs are authenticated for every role, while `/api/analytics/read-models`
  (`status`, `rebuild`, `reconcile`), `/api/users` and `/api/core/outbox` are `Admin` only.
  Delivery (`/api/delivery/*`) is `Admin,Manager` like the rest of the supply chain, while
  fiscal receipts (`/api/fiscal/*`) are `Admin` only; the SPA mirrors both with the
  `/fiscal` route behind `adminGuard` and the role-gated sidebar links.
- Registration creates a `PendingApproval` user and does not return a token. Login is
  rejected with 403 while the account is `PendingApproval` or `Blocked`, each with its own
  Ukrainian message; the Admin UI (`/admin/users`) activates and blocks accounts.
- There is no global `JsonStringEnumConverter`; registration uses numeric roles
  (`0` Admin, `1` Manager, `2` WarehouseWorker). Check the DTO before mirroring enum
  shapes in TypeScript.

### Validation and error handling

- FluentValidation validators are registered per module and invoked by controllers;
  failures become `ValidationProblem` responses.
- Domain exceptions cross a single middleware boundary
  (`ERP.API/Middleware/ExceptionHandlingMiddleware.cs`):
  `InsufficientStockException`, `InvalidOrderStatusTransitionException`,
  `DuplicateResourceException` and `OperationInProgressException` (a read-model rebuild
  is already running) → 409, `DeliveryApiException` (carrier rejection or transport
  failure) → 502 with a Ukrainian detail, `KeyNotFoundException` → 404,
  `InvalidOperationException` → 400, otherwise 500. `FiscalApiException` is deliberately
  internal only — `FiscalService` converts it into a `Failed` receipt row instead.
- New exception types need a switch arm in that middleware; otherwise they degrade to
  the generic 500 response.

### API versioning and correlation (Stage 31 Крок 6)

- Routes are versioned: controllers declare the canonical `/api/v1/...` and
  `ApiVersioningMiddleware` rewrites the compatibility alias `/api/...` onto it
  **before** endpoint routing (an explicit `UseRouting()` in `Program.cs` pins
  the match-point). The rewrite is segment-boundary safe (`/apiary` is
  untouched), preserves the query string, leaves non-`/api` paths
  (`/health`, `/metrics`, `/swagger`) alone, and passes any existing version
  segment (`^v\d+$`) through — a future `/api/v2` must never be folded into
  v1. The Angular app, the nginx proxy, `ERP.API.http` and the existing tests
  stay on the alias during the transition; the Stage 32+ gateway routes by the
  `/api/v1` prefix, and retiring the alias is deleting the rewrite layer. The
  «route → future service» map and the fixed error-code contract live in
  `Docs/Architecture/Api-Route-Ownership.md`.
- `CorrelationIdMiddleware` accepts a client/gateway-supplied
  `X-Correlation-Id` (allowlist `^[A-Za-z0-9._-]{1,128}$`; anything else — or
  absence — gets a fresh GUID), echoes it on the response, pushes it into the
  logging scope, and parks it in `CorrelationContext` (AsyncLocal, `ERP.Core`);
  `EventPublisher` stamps it onto `IntegrationEvent.CorrelationId` at the
  publish boundary (an explicit call-site value always wins; background
  publishes carry `null`). The dev CORS policy exposes the header for browser
  JS on `:4200`.

### Events and transaction boundaries

- `OrderCreatedEvent` and `OrderCancelledEvent` are published **inside** the Sales
  transaction. Inventory handlers mutate stock and the journal in the same logical
  operation; a handler failure rolls the Sales change back.
- `OrderCommittedEvent`, `OrderCancelledCommittedEvent` and
  `OrderStatusChangedCommittedEvent` are published **after** commit. Finance creates
  invoices from the first two; CRM projects orders, reserves/earns/restores points and
  recomputes LTV/RFM/tier from the first and third. Since Stage 31 Крок 3 Inventory also
  listens to the first two (fact cascade below); `OrderCancelledCommittedEvent` carries
  `WarehouseId`/`Items` for the stock return (additive — Finance ignores the new fields).
  A handler failure is logged and does not fail the order; invoice generation can be
  retried with the sync endpoint and CRM can repair its projection with `reconcile`.
- Stage 28 reuses the same post-commit events: Finance's fiscal handler filters
  `OrderStatusChangedCommittedEvent` to `NewStatus == Paid` and issues the ПРРО receipt
  (a provider failure stores a `Failed` row — the order is never blocked, and Admin
  reissue is the repair path), while Delivery's handler advances the order's shipment
  `Created → InTransit` on `Shipped`. Both rethrow unexpected failures so the outbox
  retries; the Admin outbox endpoints are the manual repair path for either.
- Stage 31 Крок 2 (ADR 0003) adds Finance's first publishes: marking an invoice
  `Paid`/`Void` journals `InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent`
  **after** the invoice commit (decision D1 — the Stage 23 journal is a separate
  `CoreDbContext`, not shareable with the invoice transaction), and the Sales
  consumers apply `Order.PaymentStatus` and republish
  `PaymentStatusChangedIntegrationEvent`. A journal failure is logged, never a 500 —
  the invoice state stays the source of truth. The order sync runs only in
  `Dual`/`Broker` modes (InProcess: journaled, not delivered).
- `PurchaseOrderReceivedEvent` is published **after** a receipt commits; Inventory posts
  the stock and journal idempotently on `Reference = "PO-{id}"`, and Admin `repost` is
  the repair path.
- Stage 31 Крок 3 (decision D3): Inventory journals stock facts **after** the change
  commits — `StockFactPublisher` (absolute `StockLevelChanged` quantity +
  `StockMovementRecorded` per movements row, from `InventoryService` adjust/transfer and
  `StockReceiptService` receipts) and `OrderStockFactsPublisher` (order deduction/return:
  looks up the `ORDER-{orderId}` / `ORD-{orderId}` movements rows and republishes them as
  facts, triggered post-commit by the `OrderCommitted`/`OrderCancelledCommitted` handlers
  and bus consumers; idempotent via the unique `(Reference, ItemId)` index). In `Dual`
  both halves publish — the facts are idempotent, the journal rows duplicate (documented).
  The `StockMovementRecorded` contract is activated by Крок 3 and gains a legacy
  counterpart (`StockMovementRecordedEvent`) through the bridge, so the InProcess/Dual
  MediatR halves feed the movements projection without a bus.
- Analytics projections are payload-only since Stage 31 Крок 3: handlers/consumers and
  the bounded queue project integration-event payloads, and the safety-net sweep replays
  `StockMovementRecorded` journal rows after the checkpoint watermark. A projection
  failure is logged and recorded on the checkpoint's `LastError`; the `read-models`
  status endpoint exposes it (plus the journal backlog) and `reconcile`/`rebuild` —
  which replay the Stage 23 journal through `IIntegrationEventJournal` — are the repair
  paths. No Analytics service reads a source schema.
- Stage 31 Крок 4: Delivery no longer writes to Sales directly — it journals
  `ShipmentSyncedIntegrationEvent`/`ShipmentDeliveredIntegrationEvent` **after** the
  shipment commit (publish failure → warning log, never a 500). Sales applies the order
  delivery mirror in **every** mode through bus consumers plus bridge counterparts
  (`ShipmentSyncedEvent`/`ShipmentDeliveredEvent` → MediatR handlers, precedent: Крок 3's
  `StockMovementRecorded`): InProcess/Dual run the bridge half, Dual additionally runs
  the bus consumers idempotently (absolute field write + same-status no-op), Broker runs
  consumers. The mirror lags the shipment commit by design; the `/sync` sweep republishes
  non-terminal shipments (self-heal), and `ShippedAt` stays stamped on Sales'
  `UpdateOrderStatusAsync` transition path. Error policy: unknown `DeliveryStatus`
  string → warn+skip (ADR 0004 §4); `KeyNotFoundException` → warn+skip;
  `InvalidOrderStatusTransition` → info+skip (expected for Pending orders); anything
  else propagates (retry → DLQ / journal retry). CRM `reconcile` replays the Stage 23
  journal via `IIntegrationEventJournal` instead of reading `sales."Orders"` — two
  disjoint passes (committed facts, then status transitions) with a status guard so a
  committed-only fold never rolls a live-applied `Paid`/`Shipped` back.
- MediatR notification handlers are discovered only from assemblies registered in
  `ERP.API/Extensions/MediatRExtension.cs`. A new module needs an `AssemblyMarker` and
  registration there.
- Audit behavior is provided by `LoggingBehavior<,>` plus
  `AuditNotificationPublisher` in `ERP.Core/Behaviors`.

### Integration event bus (Stage 30 — transitional)

Cross-context side effects are moving from direct MediatR handlers to a
RabbitMQ/MassTransit bus (`Docs/ADR/0001-rabbitmq-masstransit.md`). The
migration is deliberately transitional: **all 20 cross-context MediatR
handlers still run** (Stage 31 Крок 4 added the two Sales shipment-mirror
handlers with bridge counterparts) and the default `Messaging:Mode=InProcess`
(`ERP.API/appsettings.json`) keeps the legacy flow untouched.

- **Projects.** `ERP.Contracts` holds 18 integration-event contracts (Stage 31
  Крок 4: +`ShipmentSynced`/`ShipmentDelivered`) plus a base envelope and the
  three in-process read contracts (`ICatalogReader`/`IOrderReader`/
  `IInventoryReader`; HTTP swap Stage 32/34) — immutable records of primitives
  and own DTOs only, zero project/package references. `ERP.Messaging` is the
  bus composition root:
  `AddErpMessaging` registers MassTransit only when `Messaging:Mode !=
  InProcess` **and** `RabbitMq:Enabled`; the host's `MessagingExtension`
  feeds it the per-context EF outbox scaffolding and the module consumer
  assemblies (`AddConsumers`), alongside the Admin queue/DLQ service and the
  RabbitMQ health check.
- **Publish side (decision D1).** `IEventPublisher` (ERP.Core) journals every
  contract event into the Stage 23 journal (`core."OutboxMessages"`) **in
  every mode**; `OutboxProcessor` (5 s poll) dispatches through the mode-aware
  `IOutboxContractDispatcher` — `Bridge` (MediatR only, InProcess or the
  `RabbitMq:Enabled` kill switch), `Dual` (MediatR bridge + bus), `Bus` (bus
  only). Bus-level `UseBusOutbox` interception is deferred: MassTransit
  8.5.13 collapses it to one bus context.
- **Consume side.** 19 MassTransit consumers (`ERP.Modules.*/Consumers/`, one
  queue each: `erp-api-<module>-<event>`) mirror the legacy handlers' side
  effects through shared services (Stage 31 Крок 3: Analytics swapped its
  `PurchaseOrderReceived` consumer for `StockMovementRecorded` — 1:1 — and
  Inventory gained `InventoryOrderCommittedConsumer`; Крок 4: Sales gained
  `SalesShipmentSyncedConsumer`/`SalesShipmentDeliveredConsumer` — the bus
  half of the delivery mirror) — the two Sales invoice
  consumers (`SalesInvoicePaidConsumer`/`SalesInvoiceVoidedConsumer`, Stage 31 Крок 2)
  are the exception: they consume the bus-only `InvoicePaid`/`InvoiceVoided`
  facts with state-based idempotency (ADR 0003). Delivery is at-least-once;
  idempotency is business-level by natural keys (`Invoices.OrderId`
  check-first; `StockMovements.Reference = ORD-{orderId}`). MessageId-level
  inbox dedup is deferred to Stage 33+.
- **Retry and DLQ (Крок 7).** Unified schedule `RetryIntervalsMs =
  [100…16000]`, circuit breaker (tracking 10 s / active 10 / trip 50 / reset
  30 s), `ConsumerTimeoutSeconds=30`. Exhausted messages dead-letter to
  `<queue>_error`; Admin peek/replay/discard runs through
  `/api/core/messaging/*` and the `/admin/messaging` UI.
- **Health.** `/health/ready` includes a RabbitMQ check (broker stop → 503
  Unhealthy; live-verified: messages journaled during the outage were
  delivered exactly once after recovery).
- **Tests.** The shared integration suite (444 tests since Stage 31 Крок 6) is
  pinned to `InProcess` (`TestFixture`, bus disabled — facts flow through the
  journal → `IntegrationEventBridge` → MediatR handlers); bus-half consumer
  logic is pinned by in-memory MassTransit harness tests
  (`ConsumerHarnessSupport` pattern, no broker). 10 broker tests run against a
  Testcontainers RabbitMQ with per-class `ServiceName` queue isolation.
- **Architecture rules (Stage 31 Крок 5).** `ERP.ArchitectureTests` pins the
  boundaries with 96 metadata-only xUnit/NetArchTest tests over the 7 modules +
  kernel (no host, no Testcontainers, no database; ~1 s — CI runs them as a
  fail-fast step before the container-backed suite): no module↔module
  references at assembly or namespace level, module Services never touch a
  foreign DbContext, `ERP.Contracts` keeps zero project/package references
  (csproj parsing included), every `*IntegrationEvent` inherits the
  `IntegrationEvent` envelope, and controllers stay out of the module data
  layer (scoped — the host exceptions are documented in the test).

The full switchover to `Mode=Broker` — and the removal of the 15
cross-context handlers (keeping `OrderCreatedEventHandler`) — is deferred to
**Stage 33** (decision D5, `Docs/plans/2026-12-22-d5-broker-switchover.md`).
Note: that plan's removal list predates Крок 4 — recount at switchover time,
since the two new Sales shipment handlers join the cross-context set.
The in-transaction `OrderCreatedEvent` stock decrement stays on MediatR until
the Stage 33 reservation saga (see the D1 note above). Dev stabilization runs
in `Dual` via user-secrets; `InProcess` remains the emergency switch.

### API gateway and the extracted Inventory service (Stage 32)

- **Entry point.** `ERP.Gateway` (YARP, ADR 0005) is the single entry point —
  host dev `https://localhost:7001` / `http://localhost:5001`; compose public
  entry `127.0.0.1:5010` (`erp_api` internal-only behind it; nginx `:4300`
  proxies `/api/` to the gateway). The frontend is untouched (same `ApiService`
  base URL, same nginx mechanics). The gateway holds **no DbContext and no
  business logic** (`GatewayBoundaryTests`).
- **Route table** (explicit `Order`, specific routes before catch-alls):
  `orders-write` (`POST /api[/v1]/orders`, 10 req/10 s) → monolith;
  inventory `/api[/v1]/warehouses|stocks` → the Inventory service (the v1
  routes rewrite to the bare paths the service exposes) with role gates
  mirrored from the controllers (`Admin,Manager` warehouses;
  `Admin,Manager,WarehouseWorker` stocks); auth `/api[/v1]/auth` anonymous
  (20 req/60 s); catch-all `/api[/v1]/{**}` → monolith (`api` 50 req/1 s).
  All routes carry the `Frontend` CORS policy (`http://localhost:4200`).
- **Edge concerns.** JWT validation with the same secret/issuer/audience as
  `ERP.API` (default inbound claim mapping — `ERP.API` issues
  `ClaimTypes.Role`/`ClaimTypes.Name`; downstream re-validation is defense in
  depth); partitioned rate limiting (authenticated `ClaimTypes.NameIdentifier`,
  anonymous remote IP); `X-Correlation-Id` generate/forward/echo; Ukrainian
  `ProblemDetails` for 401/403/429/502 (dead downstream); anonymous
  `/health/live`, `/health/ready` (TCP cluster probe, 5 s cache) and
  `/metrics` (job `erp_gateway`). Forwarded-header trust is explicit
  (`ForwardedHeaders:Enabled` + `KnownProxies`/`KnownNetworks` allowlist,
  compose: `172.16.0.0/12`, `ForwardLimit=1`, fail-fast without an allowlist);
  known limitation: the direct published `:5010` path SNATs into the trusted
  range, so the anonymous rate-limit partition there is best-effort (the
  nginx `:4300` path is the protected one). TLS/HSTS deferred to Stage 35.
- **Rollback.** `Gateway:Routes:inventory:Enabled=false`
  (`InventoryRouteRollbackFilter`) re-points the inventory routes at the
  monolith — which reads the same `erp_inventory` database, so no rebuild and
  no data move. Host dev live-reloads `appsettings.json`; the compose env
  `GATEWAY_INVENTORY_ENABLED` applies on container recreate.
- **The first extracted service.** `ERP.Services.Inventory` (ADR 0006) owns
  the `inventory` HTTP surface and its reads (`StockReadService`, «—» catalog
  degradation parity), publishes integration facts through its **own MassTransit
  bus outbox on `InventoryDbContext`** (local `BusEventPublisher` flushes
  `SaveChangesAsync` after each publish — MT only tracks the rows), consumes
  `OrderCancelled`/`PurchaseOrderReceived` with `erp-inventory` queue prefixes
  (business-level idempotency via `ORD-`/`PO-` natural keys; no stock effect on
  `OrderCommitted` — the decrement stays in the monolith's in-transaction
  handler until Stage 33). The bus is mandatory (`Messaging:Mode != InProcess`
  + `RabbitMq:Enabled`, startup throw otherwise). References only
  `ERP.Modules.Inventory`/`ERP.Contracts`/`ERP.Messaging`
  (`InventoryServiceBoundaryTests`).
- **Dedicated database.** `erp_inventory` (Крок 3) is shared by the service and
  the monolith's `InventoryDbContext` during the transition (one database, one
  schema, no dual-write); the old `modulo_erp_db.inventory` schema stays frozen
  until Stage 33/38. Data moved per-table via `pg_dump --data-only` in FK
  order; parity verified with `scripts/verify-inventory-migration.sql`.
- **Cutover gate.** `InventoryServiceParityTests` (11 facts) +
  `CatalogApiStubServer` compare both hosts end-to-end (warehouses CRUD,
  stocks, movements, export, adjust, transfer, Ukrainian error texts).
  Accepted artifacts: the `Location` header prefix (`/api/v1/...` vs
  `/api/...`); insufficient stock on adjust/transfer = 400
  `InvalidOperationException` on both hosts (409 `InsufficientStockException`
  is the Sales order path); volatile `traceId`/`instance` in
  `ValidationProblemDetails`. Temporary cutover control:
  `scripts/reconcile-inventory-cutover.ps1` (stock parity vs the Analytics
  projection with a lag window, legacy-schema freeze check, outbox lag,
  queue depth/DLQ; exit 0/1 for alerting).

### Frontend composition

- Standalone Angular components, `OnPush`, signals, `inject()`, Ukrainian UI text.
- All HTTP goes through `ApiService`; `authInterceptor` attaches the bearer token.
  The API base URL comes from the runtime `config.js` global
  (`window.__ERP_API_URL__`, rewritten at container start from `ERP_API_URL`)
  with the `https://localhost:7001/api` dev fallback (Stage 29).
- Feature routes are lazy-loaded under the `authGuard`ed `AppLayout`; `/admin` also runs
  `adminGuard` (as does `/fiscal`) and its sidebar links («Користувачі», «Черга
  повідомлень», «Фіскалізація») render only for the Admin role; «Доставка» renders for
  Admin/Manager.
- Expected errors are rendered inline; unhandled errors flow through
  `GlobalErrorHandler` and the toast service.
- UI/design-system and HTML-`id` rules are documented in `erp-frontend/AGENTS.md`.

### Observability: health checks and metrics (Stage 29)

- `/health`, `/health/ready`, `/health/live` require Admin/Manager (endpoint
  policy) and answer JSON (`status` + per-check `entries`) through a custom
  response writer — the .NET 10 framework default is plain text. The EF check
  covers `CoreDbContext` only; since Stage 32 Крок 3 the `InventoryDbContext`
  uses its own connection string (`erp_inventory`), so the extracted service's
  anonymous `/health/ready` (db + RabbitMQ) and the gateway's `/health/ready`
  (TCP cluster probe, 5 s cache) cover the rest — the gateway does not proxy
  `/health*`.
- `/metrics` is anonymous by design — Prometheus does not authenticate. It is
  served by `prometheus-net.AspNetCore` 8.2.1; `app.UseHttpMetrics()` runs
  before `ExceptionHandlingMiddleware` so recorded statuses match what clients
  receive. (The plan's OpenTelemetry Prometheus exporter was rejected as
  beta-only.) The gateway and the Inventory service expose the same anonymous
  `/metrics` (Prometheus jobs `erp_gateway` / `erp_inventory`).
- The compose monitoring stack: Prometheus (:9090) scrapes `erp_api:8080`,
  `erp_gateway:8080` and `erp_inventory:8080` (Stage 32 Крок 5 added the
  latter two), RabbitMQ queue/DLQ metrics via `erp_rabbitmq:15692`
  (`rabbitmq_prometheus` plugin, wrapper image `docker/rabbitmq/Dockerfile`)
  and PostgreSQL via `postgres_exporter` (:9187, internal; still scrapes only
  `modulo_erp_db` — carry-over); Grafana (:3000, sign-up disabled)
  auto-provisions the datasource and the «ERP Monitoring» dashboard (HTTP
  traffic, .NET runtime, PostgreSQL).
- Temporary cutover control (Stage 32 Крок 5):
  `scripts/reconcile-inventory-cutover.ps1` compares the live stock in
  `erp_inventory` against the Analytics `StockLevelReadModels` projection (a
  mismatch inside the `-LagSeconds` grace window counts as expected projection
  lag), checks that the legacy `modulo_erp_db.inventory` schema receives no
  rows after `-CutoverAt`, and reports the service outbox lag and RabbitMQ
  queue depth/DLQ via the Management API; exit `0`/`1` for alerting. Removed
  with the stabilization period (Stage 38 scope).

## Deployment and CI (Stage 29)

- The dev stack is fully containerized: `docker compose up -d` brings up
  `erp_db` (healthcheck-gated with `pg_isready`), `erp_api` (multi-stage
  `sdk:10.0` → `aspnet:10.0`, published on the dedicated loopback port 5010 —
  no clash with a host-run API on 5001/7001), `erp_frontend`
  (`node:22-alpine` → `nginx:1.30-alpine`; SPA history fallback plus a
  same-origin reverse proxy `/api` → `erp_api:8080`, so CORS never applies),
  `erp_rabbitmq` (`rabbitmq:4-management-alpine`; AMQP :5672 and Management
  UI :15672 on loopback, named volume `rabbitmqdata`, healthcheck — Stage 30,
  inert under the default `Messaging:Mode=InProcess`) and the monitoring
  services. All published ports bind to 127.0.0.1 only.
- Configuration is 12-factor: secrets arrive as environment variables
  (`DatabaseSettings__Password` — a literal kept in sync with `erp_db`;
  `JwtSettings__Secret` via `JWT_SECRET`, `GRAFANA_ADMIN_PASSWORD` and
  `RABBITMQ_PASSWORD` — env-overridable dev fallbacks; the broker password
  feeds both `erp_rabbitmq` and the API container's `RabbitMq__Password`,
  while a host-run API reads the `RabbitMq:Password` user secret) — none of
  them are real secrets. Local overrides go through `.env` (git-ignored;
  template: `.env.example`). The frontend API base is injected at container
  start into `config.js` from `ERP_API_URL`.
- Migrations stay manual (repo convention): the containers expect an already
  migrated database and never auto-migrate. `*.sh` and `Dockerfile` are pinned
  to LF in `.gitattributes` — a Windows checkout would otherwise embed CRLF
  into the build context and break the container entrypoint.
- CI (`.github/workflows/ci.yml`, push + pull_request → `master`): `build`
  (dotnet + ng), `test` (fast metadata-only `ERP.ArchitectureTests` rules
  first — Stage 31 Крок 5 — then dotnet test on a Testcontainers PostgreSQL +
  ng test), `docker-build` (both images, no registry push). No GitHub secrets —
  the tests are self-contained. First real run green: PR #19, run
  #50802541332 (2026-12-21, ~4 min).

## Development constraints

- The solution file is `ModuloERP.slnx`, not a `.sln`.
- Migrations are per DbContext (eight contexts) and must be applied manually to the dev
  database; CRM must run before Sales (`ReplaceCustomerInfoWithCrm` backfills CRM from
  the legacy `CustomerInfo` column), and Analytics runs last. After the first Analytics
  migration, run `POST /api/analytics/read-models/rebuild` (Admin) or set
  `Analytics:AutoBackfill=true`; otherwise the read endpoints serve empty projections.
  The integration-test container migrates itself, so a missing dev migration is not
  caught by tests (symptom: HTTP 500 `42703: column ... does not exist`). Since
  Stage 32 Крок 3 the `InventoryDbContext` commands target the dedicated
  `erp_inventory` database (`--startup-project ERP.Services.Inventory`).
- The extracted Inventory service binds `5101` in host dev
  (`dotnet run --project ERP.Services.Inventory`), and the compose container
  `erp_inventory` publishes the same host port for direct probing — the two
  cannot run at the same time.
- The SPA reads its API base from the runtime `config.js` global
  (`window.__ERP_API_URL__`) with the `https://localhost:7001/api` fallback;
  for the host dev workflow CORS allows only `http://localhost:4200` — run the
  backend’s `https` launch profile. The containerized UI (`:4300`) talks
  same-origin `/api` through its nginx proxy, so CORS never applies there.
- Integration tests share one PostgreSQL container and one API factory. Isolate rows by
  unique email/prefix and assert deltas rather than absolute counts.

## Graph notes

- The base index (2026-12-07) reported 395 flows. An absent flow does **not** mean the code path does
  not exist: the analyzer skips callees at its branching budget and does not rank every
  candidate entry point. Many of the reported flows are Angular filter/pagination traces;
  the flows above are the business-critical subset. Step counts come from the graph,
  while MediatR handler behavior was confirmed in source because static process tracing
  stops at `IPublisher.Publish`.
- `ERP.Modules.Analytics` now has its own context and process entry points: query
  handlers for the dashboard/stock/movement GETs, projection notification handlers, and
  the Admin rebuild/reconcile/status operations. Static tracing stops at MediatR
  `Publish`/`Send`, so the handler wiring was confirmed in source.
- For the current index, GitNexus’s full-text search extension is unavailable on this
  Windows host (missing VC++/OpenSSL runtime); the resource documents and Cypher/context
  tools remain usable.
