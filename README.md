# ModuloERP

[English](README.md) | [Українська](README.ua.md)

Modular monolith ERP system built with **.NET + PostgreSQL** (backend) and **Angular + Tailwind CSS** (frontend).

> **Status:** Stages 1-31 from `Docs/Stages` are implemented (backend foundation, Core DB, JWT auth, Angular shell + shared UI layer, Inventory backend + frontend, Auth UI, Sales backend + frontend, MediatR events, testing/audit, inventory refactor, product catalog, stock movements journal, dashboard analytics, user profile + theme settings, profile editing + approval-based registration, Finance module with automatic invoicing, income/expense accounting, net profit, and multi-currency NBU rates, Purchasing module with suppliers, price lists, purchase orders, stock receipts and auto-reorder rules, CRM module with customers, interactions, loyalty tiers/points, discount rules, RFM metrics and Sales checkout integration, CQRS read models in an `analytics` schema with event-driven projections, rebuild/reconcile/status operations and documented eventual consistency, a transactional outbox in `core` with atomically committed messages, a polling MediatR publisher, idempotent consumers and Admin queue endpoints, theme-aware interactive charts (Chart.js + ng2-charts) on the dashboard, an Admin-only UI area for user management (`/admin/users`: activation, blocking, role changes), outbox monitoring (`/admin/outbox`: counters, payload viewer, retry/process-now/cleanup) and RabbitMQ queue/DLQ monitoring (`/admin/messaging`: queue depths via the Management API, DLQ peek/replay/discard), Sales order-create UX with product autocomplete and Local Storage drafts, PDF invoice generation (QuestPDF) and .xlsx/.csv stock-movement export (EPPlus) with frontend download buttons, Nova Poshta / Ukrposhta carrier integration (ТТН creation, tracking sync/sweep, order delivery mirror) and ПРРО fiscalization (Checkbox / Вчасно.Каса receipts issued on the committed `Paid` transition) with `/delivery` and `/fiscal` frontend pages; Stage 29 adds `/health*` endpoints (Admin/Manager), an anonymous `/metrics` (prometheus-net), containerized `erp_api` + `erp_frontend` (nginx same-origin proxy, runtime `config.js` injection), the Prometheus + Grafana + postgres_exporter monitoring stack with a provisioned «ERP Monitoring» dashboard, and the GitHub Actions CI workflow — backend defaults to the in-process mode (`Messaging:Mode=InProcess`); the Stage 30 RabbitMQ broker is already part of the dev stack and the Admin queue/DLQ endpoints talk to it, while the full event-flow switchover is planned across Stages 30–38; Stage 31 decoupled the module boundaries — no cross-module references (enforced by `ERP.ArchitectureTests`), cross-module reads through in-process read contracts and cross-module facts through integration events (ADRs 0003/0004), API versioned under `/api/v1/...` with `X-Correlation-Id` echoed on every response (Крок 6); Stage 32 (YARP gateway + extracted Inventory service on the dedicated `erp_inventory` database) is implemented up to Крок 5 (traffic cutover) on its stage branch — stage closure awaits the final docs block and the manual E2E checklist).

## Tech Stack

| Layer | Technology |
|---|---|
| Backend | .NET 10 Web API (`ERP.API`) |
| ORM / Migrations | EF Core 10 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10 |
| Database | PostgreSQL 17 (Docker, `postgres:17-alpine`) |
| Auth | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer` 10), BCrypt (`BCrypt.Net-Next` 4.2) |
| Validation | FluentValidation 12 (every module, registered per assembly) |
| API docs | Swagger (Swashbuckle, JWT Bearer support) |
| Frontend | Angular 21 (standalone components, routing, OnPush + signals, `inject()`), TypeScript 5.9 |
| Charts | Chart.js 4 + ng2-charts 10 behind the shared theme-aware `UiChart` (Stage 24) |
| File generation | QuestPDF (Community licence) for the PDF invoice; EPPlus (non-commercial licence) for .xlsx/.csv stock-movement export (Stage 27) |
| External integrations | Typed `HttpClient` clients for Nova Poshta / Ukrposhta (ТТН + tracking) and Checkbox / Вчасно.Каса (ПРРО receipts), stubbed with loopback `HttpListener` servers in tests (Stage 28) |
| Styling | Tailwind CSS v4 (CSS-first, `@import "tailwindcss"`, `@tailwindcss/postcss`) + class-based dark theme (`.dark` on `<html>`, persisted in Local Storage) |
| Frontend tests | Vitest via `ng test` (colocated `*.spec.ts`, 627 tests passing at Stage 28) |
| Backend tests | `ERP.IntegrationTests` - HTTP-level tests over shared Testcontainers PostgreSQL (344 tests passing at Stage 28) |

## Architecture

Modular monolith. `ERP.API` is the host; business logic lives in module class libraries that reference only `ERP.Core` and `ERP.Contracts` — since Stage 31 Крок 4 no module references another module (cross-module reads go through in-process read contracts, side effects through integration events). Since Stage 31 Крок 5 the boundaries are enforced by `ERP.ArchitectureTests` (fast metadata-only rules, a CI fail-fast step): a new cross-module call goes only through `ERP.Contracts` + the bus or an HTTP client, never through a `ProjectReference` to a sibling module:

```text
ModuloERP/
├── ERP.API/                 # Host: Program.cs, DI extensions, Controllers, Middleware
│   ├── Controllers/         # Auth, Warehouses, Stocks (adjust/transfer/movements + export, Stage 27), Orders (+ PATCH status), Items, Analytics, ReadModels (analytics rebuild/reconcile/status), Outboxes (Admin outbox list/status/retry/process-now/cleanup), Users (Admin list/activate/block/unblock/role, Stage 25), Profile, Finance (invoices/transactions/rates + invoice PDF), Fiscal (Admin receipts list/details/reissue, Stage 28), Delivery (shipments/sync/providers, Stage 28), Purchasing (suppliers/orders/reorder), CRM (customers/interactions/loyalty/discount-rules)
│   ├── Extensions/          # DbContextExtension, IdentityExtension, CoreExtension (outbox options/processor/admin), InventoryExtension, SalesExtension, CatalogExtension, AnalyticsExtension, FinanceExtension, DeliveryExtension (typed carrier clients + options, Stage 28), PurchasingExtension, CrmExtension, MediatR extension
│   └── Middleware/          # ExceptionHandlingMiddleware (InsufficientStockException → 409, InvalidOrderStatusTransitionException → 409, DuplicateResourceException → 409, OperationInProgressException → 409, DeliveryApiException → 502, KeyNotFoundException → 404, InvalidOperationException → 400), ApiVersioningMiddleware (/api/* → /api/v1/* rewrite before routing, Stage 31 Крок 6), CorrelationIdMiddleware (X-Correlation-Id accept/generate/echo, Stage 31 Крок 6)
├── ERP.Gateway/             # YARP reverse proxy (Stage 32 Крок 1): the frontend entry point — host dev 7001/5001, compose cutover entry 127.0.0.1:5010 (Крок 5) — routing/JWT/CORS/rate-limit/correlation/health/metrics; no DbContext/business logic (GatewayBoundaryTests)
├── ERP.Services.Inventory/  # Extracted Inventory service (Stage 32 Крок 2): bare /api/warehouses + /api/stocks, own StockReadService reads, HttpCatalogReader, MassTransit bus outbox on InventoryDbContext; host dev 5101, compose-internal 8080 + published 127.0.0.1:5101 for direct probing (Крок 5)
├── ERP.Core/                # CoreDbContext (schema: core), User (+ FirstName/LastName, Status), CoreItem, OutboxMessage + IOutbox/Outbox/OutboxProcessor, JWT service, Auth + Profile + admin user DTOs (PagedResult, UserAdminDtos), UserAdminService, CatalogService, CoreCatalogReader (in-process ICatalogReader, Stage 31 Крок 4), events (OrderCreated, OrderCommitted, OrderCancelled, OrderCancelledCommitted, OrderStatusChangedCommitted, PurchaseOrderReceived, ItemChanged, WarehouseChanged, StockLevelChanged, StockMovementRecorded, ShipmentSynced, ShipmentDelivered), domain exceptions
│   └── Data/Migrations/     # InitialCore + ItemName255 + AddUserNames + AddUserStatus + RemoveUserName + AddOutboxMessages migrations
├── ERP.Modules.Inventory/   # InventoryDbContext (schema: inventory), Warehouse, Stock, StockMovement (+ Reference), validators, service, InventoryReader (IInventoryReader impl — in-process read contract, Stage 31 Крок 4), stock-movement export (EPPlus, Stage 27), order + receipt event handlers
│   └── Data/Migrations/     # InitialInventory + AddStockMovements + AddStockMovementReference migrations
├── ERP.Modules.Sales/       # SalesDbContext (schema: sales), Order/OrderItem (+ nullable WarehouseId, RefundRequired, delivery mirror: TrackingNumber/ShippingProviderId/ShippedAt/DeliveryCost/DeliveryStatus), DTOs, SalesService (status transitions, cancel compensation, UpdateOrderDeliveryAsync — called by Sales' own shipment consumers/bridge handlers, Stage 31 Крок 4), SalesOrderReader (IOrderReader impl), ShipmentSynced/ShipmentDelivered consumers (bus half, Крок 4), validators
│   └── Data/Migrations/     # InitialSales + cancel-compensation + AddDeliveryFieldsToOrders migrations
├── ERP.Modules.Delivery/    # DeliveryDbContext (schema: delivery), DeliveryProvider, Shipment (unique OrderId), ShipmentTracking (append-only), Nova Poshta / Ukrposhta typed clients, DeliveryService (ТТН creation, tracking sync/sweep; no Sales reference since Stage 31 Крок 4 — reads via IOrderReader, mirror via post-commit ShipmentSynced/ShipmentDelivered facts), OrderStatusChangedCommitted listener (Stage 28)
│   └── Data/Migrations/     # InitialDelivery + AddDeliveryIntegrationFields migrations (seeds the two providers)
├── ERP.Modules.Finance/     # FinanceDbContext (schema: finance), Invoice/InvoiceItem, FinancialTransaction, CurrencyRate, FiscalReceipt (ПРРО), invoice sync + NBU rate services, PDF invoice service (QuestPDF, Stage 27), Checkbox / Вчасно.Каса typed clients + fiscal handler on the committed Paid transition (Stage 28), validators
│   └── Data/Migrations/     # InitialFinance + AddFiscalReceipts migrations
├── ERP.Modules.Purchasing/  # PurchasingDbContext (schema: purchasing), Supplier/SupplierItem, PurchaseOrder/PurchaseOrderItem, ReorderRule, receipt event publisher, ReorderService + background worker, validators
│   └── Data/Migrations/     # InitialPurchasing + AddSupplierTerms + AddPurchaseOrderDetails migrations
├── ERP.Modules.Analytics/   # AnalyticsDbContext (schema: analytics) + CQRS read models, journal-driven payload-only projections (no Inventory/Sales dependency), projection queue/handlers, rebuild/reconcile/status services, Admin operations (Stage 22 + Stage 31 Крок 3)
│   └── Data/Migrations/     # InitialAnalyticsReadModels migration
├── ERP.Modules.CRM/         # CrmDbContext (schema: crm), Customer/CustomerInteraction/CustomerOrder (+ own CustomerOrderStatus enum), LoyaltyAccount/LoyaltyTransaction, DiscountRule, post-commit event handlers, metrics/RFM + journal-driven reconcile services (Stage 31 Крок 4 — no Sales reference), validators (Stage 21)
│   └── Data/Migrations/     # InitialCrm migration
├── ERP.IntegrationTests/    # HTTP-level tests over shared Testcontainers PostgreSQL (TestFixture, delta-based assertions)
├── ERP.ArchitectureTests/   # Metadata-only architecture rules: module boundaries, contracts, thin controllers (fast, no Docker — Stage 31 Крок 5)
├── erp-frontend/            # Angular app (src/app: core/ [ApiService, auth/theme services, guards, interceptor, error handler], shared/ [ui-*, sort, format, password validators, download], features/auth + dashboard + inventory + sales + crm + catalog + movements + profile + finance + purchasing + delivery + fiscal + admin, layout/)
├── Dockerfile               # ERP.API container image: multi-stage SDK → aspnet:10.0 (Stage 29)
├── docker-compose.yml       # Containers: PostgreSQL (erp_postgres_db) + erp_api + erp_gateway (Stage 32 Крок 1) + erp_inventory (Stage 32 Крок 2) + erp_frontend + monitoring: erp_prometheus, erp_grafana, erp_postgres_exporter (Stage 29) + RabbitMQ broker erp_rabbitmq (Stage 30)
├── .github/workflows/ci.yml # CI: build / test / docker-build on push + PR to master (Stage 29)
├── prometheus/prometheus.yml # Prometheus scrape config: erp_api / erp_gateway / erp_inventory /metrics + erp_rabbitmq (rabbitmq_prometheus, internal 15692) + postgres_exporter (Stage 29 + 32)
├── grafana/provisioning/    # Auto-provisioned Grafana datasource + «ERP Monitoring» dashboard (Stage 29)
├── scripts/seed-test-users.ps1, scripts/seed-test-items.sql, scripts/verify-inventory-migration.sql (Stage 32 Крок 3), scripts/reconcile-inventory-cutover.ps1 (Stage 32 Крок 5)
├── docker/postgres/init/    # 01-databases.sql — idempotent erp_inventory creation (Stage 32 Крок 3)
├── docker/rabbitmq/         # Dockerfile — RabbitMQ wrapper image enabling rabbitmq_prometheus (Stage 32 Крок 5)
└── Docs/                    # ERP_Development_Plan.md + Stages/ step-by-step plans
```

### Request flow (Stage 32 — gateway + extracted Inventory service)

```text
Browser — Angular SPA (host dev :4200 / compose nginx :4300, same-origin /api proxy)
    │  HTTPS/JSON + Bearer JWT
    ▼
ERP.Gateway (YARP) — host dev https://localhost:7001 / http://localhost:5001 · compose public entry 127.0.0.1:5010
    │  JWT · CORS · rate limit · X-Correlation-Id · rollback flag Gateway:Routes:inventory:Enabled
    │
    ├── /api/warehouses|stocks (+ /api/v1/... rewritten to the bare paths)
    │       ▼
    │   ERP.Services.Inventory — host dev http://localhost:5101 · compose erp_inventory:8080 (probing 127.0.0.1:5101)
    │       └── DB erp_inventory (schema inventory — shared with the monolith until Stage 33/38)
    │
    └── everything else (/api/orders, /api/auth, catch-all /api/{**})
            ▼
    ERP.API (monolith) — host dev http://localhost:5100 · compose erp_api:8080 (internal-only)
            └── DB modulo_erp_db (core, sales, …; InventoryDbContext → erp_inventory during the transition)

RabbitMQ — integration bus: erp-api-* / erp-inventory-* queues + <queue>_error DLQs (Messaging:Mode)
```

The gateway is the single entry point since Stage 32 Крок 5; the frontend is untouched (same `ApiService` base URL, same nginx mechanics). Details: `ARCHITECTURE.md` («API gateway and the extracted Inventory service»), ADRs 0005/0006.

### Database schemas (PostgreSQL, db `modulo_erp_db`)

Identifiers are **PascalCase and quoted** (`core."Users"`), by design — Npgsql folds unquoted names to lowercase, so every query quotes them. Do not "fix" the casing.

| Schema | Tables | Owner |
|---|---|---|
| `core` | `"Users"` (unique email, role/status stored as strings), `"Items"` (universal catalog: SKU `Code` unique, `Name` ≤ 255, `BasePrice` precision 10,2), `"OutboxMessages"` (transactional outbox: `Type` = full CLR event name, `Payload` JSON, `ProcessedAt?`, `Retries`/`MaxRetries`, `Error?`, `OccurredAt`; `ProcessedAt` DESC + `OccurredAt` indexes, no cross-schema FK) | `CoreDbContext` |
| `inventory` | `"Warehouses"`, `"Stocks"` (`WarehouseId`, logical `ItemId` → `core."Items"`, `Quantity`), `"StockMovements"` (append-only journal: item, qty delta, type Inbound/Outbound/Transfer, from/to warehouse, `CreatedBy`, nullable `Reference` such as `PO-{id}` for purchase receipts; warehouse links `Restrict` so history outlives warehouses) | `InventoryDbContext` |
| `sales` | `"Orders"` (string `Status`: Pending/Paid/Shipped/Cancelled, `CustomerId?` logical reference to `crm."Customers"`, `CustomerName`/`CustomerPhone` snapshots, `Subtotal`/`DiscountPercent`/`DiscountAmount`/`PointsRedeemed`/`PointsDiscountAmount`/`TotalAmount` numeric(10,2), `UserId`, nullable `WarehouseId`, `RefundRequired`, delivery mirror: `TrackingNumber?` (≤100, unique filtered index), `ShippingProviderId?` (plain int → `delivery."DeliveryProviders"`, no FK), `ShippedAt?`, `DeliveryCost` numeric(14,2), string `DeliveryStatus` (None/Created/InTransit/Delivered/Exception/Cancelled)), `"OrderItems"` (historical `BasePrice` snapshot, cascade delete) | `SalesDbContext` |
| `finance` | `"Invoices"` (`Number` `INV-{yyyy}-{orderId:D6}`, `OrderId`, `CustomerName`, `CustomerInfo` jsonb, `Currency`, `ExchangeRate`, `Subtotal`/`TotalAmount` numeric(14,2), `Status` Issued/Paid/Void/Refunded, `IssuedAt`/`DueAt`/`PaidAt`/`CreatedAt`), `"InvoiceItems"` (ItemId, ItemCode/ItemName, Quantity, UnitPrice/LineTotal, cascade from Invoices), `"FinancialTransactions"` (`Type` Income/Expense, `Category` Sales/Rent/Salary/Purchase/Refund/Other, `Amount`/`AmountBase` numeric(14,2), `Currency`/`ExchangeRate`, `OccurredAt`, `Description`, `InvoiceId?`, `SourceKey?` unique, `CreatedBy`), `"CurrencyRates"` (`CurrencyCode`, `Rate` numeric(18,6), `EffectiveDate` date unique with CurrencyCode, `Source`, `FetchedAt`), `"FiscalReceipts"` (unique `OrderId` logical reference to `sales."Orders"`, string `Provider` Checkbox/VchasnoCasa + `Status` Sent/Failed/Acknowledged, `ReceiptNumber?` (null while Failed), `FiscalSign?`, `Amount` numeric(14,2), `ErrorMessage?` ≤2000, `SentAt`/`UpdatedAt`) | `FinanceDbContext` |
| `purchasing` | `"Suppliers"` (`Code` upper-case unique, contact/terms fields, `Currency`, `IsActive` soft-delete flag), `"SupplierItems"` (price list per supplier/item: `UnitCost` numeric(14,2), `MinOrderQuantity`, inherited `Currency`, `IsActive`), `"PurchaseOrders"` (`Number` `PO-{yyyy}-{id:D6}`, `Status` Draft/Ordered/Received/Cancelled, `Source` Manual/AutoReorder, supplier/warehouse ids, `ExpectedDeliveryDate` date, totals numeric(14,2), `ReceivedAt`), `"PurchaseOrderItems"` (ItemId + code/name snapshot, `Quantity`, `UnitCost`, `LineTotal`, cascade from orders), `"ReorderRules"` (unique `WarehouseId`+`ItemId`, `MinQuantity` threshold, `TargetQuantity`, `IsActive`) | `PurchasingDbContext` |
| `delivery` | `"DeliveryProviders"` (`Code` unique NovaPoshta/UkrPoshta, `Name`, `ApiUrl` (config can override), `ApiKey?` (config is the source of truth; per-row override), `IsActive`; seeded with the two carriers), `"Shipments"` (unique `OrderId` — one ТТН per order, `ProviderId` FK Restrict within schema, `ProviderShipmentId?`, `TrackingNumber?` (≤100, unique filtered index), string `Status` Created/InTransit/Delivered/Exception/Cancelled, `Cost` numeric(14,2), `Currency` default UAH, `LastSyncedAt?`; `(Status, LastSyncedAt)` index for the sweep), `"ShipmentTracking"` (append-only carrier history: string `Status`, `StatusDescription?`/`City?`/`Warehouse?`, `OccurredAt`; cascade from Shipments) | `DeliveryDbContext` |
| `crm` | `"Customers"` (`Code` `CUS-{sequence:D6}` from `crm."CustomerCodeSeq"`, name/phone/email/address, `Status` Active/Inactive/Blocked, LTV/RFM metrics), `"CustomerInteractions"` (append-only timeline), `"CustomerOrders"` (per-order projection: amount, `Status` mirroring Sales, revenue date — unique `OrderId`), `"LoyaltyAccounts"` (1:1 customer, points balance, tier, `xmin` concurrency), `"LoyaltyTransactions"` (append-only ledger, unique `(OrderId, Type)`), `"DiscountRules"` (tier/segment targeting, percent or fixed value) | `CrmDbContext` |
| `analytics` | `"ItemReadModels"` (catalog snapshot: code/name/price), `"WarehouseReadModels"` (name/location), `"StockLevelReadModels"` (unique `(WarehouseId, ItemId)`, current quantity + snapshot names), `"StockMovementReadModels"` (`MovementId` = source journal id, append-only, type/from/to/date), `"OrderReadModels"` (status/totals/customer snapshot), `"ProjectionCheckpoints"` (per projection: `LastSourceId`/`LastSourceAt`/`LastSuccessAt`/`LastError`/`IsInitialized`; for the movements projection `LastSourceAt` doubles as the safety-net sweep watermark — the newest replayed journal moment — and `LastSourceId` is the highest movement id, informational) | `AnalyticsDbContext` |

Cross-module references are logical (e.g. `Stock.ItemId` / `StockMovement.ItemId` → `core."Items".Id`, `PurchaseOrder.SupplierId` → `purchasing."Suppliers".Id`), not FK constraints — modules stay loosely coupled. Since Stage 31 Крок 4 the former cross-module LINQ read-joins (`InventoryService` catalog joins, `PurchaseOrderService` item/warehouse/stock checks) go through the in-process read contracts `ICatalogReader`/`IInventoryReader` (immutable snapshot DTOs — `CatalogItemSnapshot`, `WarehouseSnapshot`/`StockSnapshot`, `OrderSnapshot`/`OrderLineSnapshot`; Sales' order lookup uses `IOrderReader` on the Delivery side); the analytics dashboard queries stay within the `analytics` read models.

### CQRS read models (`analytics`, Stage 22)

The write side is unchanged: Inventory/Sales/CRM/Finance/Purchasing own their source tables and
transactions. The read side for the dashboard, low-stock, warehouse-stock and
stock-movement GETs is served by `AnalyticsDbContext` from the `analytics` schema:

- **Queries** (`GET /api/analytics/*`, `GET /api/stocks/{id}`, `GET /api/stocks/movements`)
  are MediatR `IRequest` handlers over the read models — no cross-context joins in the
  request path. Since Stage 31 Крок 3 no Analytics service reads a source table at all:
  the Admin status reports the read models' own counts, checkpoints and the journal
  delivery backlog (via the `IIntegrationEventJournal` contract).
- **Projection events** are published after the source write commits:
  `ItemChangedEvent` (core catalog), `WarehouseChangedEvent` (create/update/delete),
  `StockLevelChangedEvent` (adjust/transfer; since Stage 31 Крок 3 it carries the absolute
  quantity — a `null` quantity marks a pre-Крок-3 journal row, which is skipped),
  `StockMovementRecordedEvent` (activated by Крок 3 — every movements-journal row:
  adjust/transfer, receipts, and the Inventory post-commit cascade republishing the
  `ORDER-{orderId}`/`ORD-{orderId}` order movements), plus
  `OrderCommittedEvent`/`OrderCancelledCommittedEvent`/`OrderStatusChangedCommittedEvent`.
  `PurchaseOrderReceivedEvent` is no longer an Analytics trigger — the receipt effect
  arrives as `StockLevelChanged`/`StockMovementRecorded` facts. Handlers are idempotent
  (`(WarehouseId, ItemId)`, `MovementId`, `OrderId` unique).
- **`Analytics:ProjectionMode`** is `Background` in production (bounded in-process queue +
  hosted worker, with `Analytics:MovementPollSeconds` as a safety-net sweep replaying the
  `StockMovementRecorded` journal rows after the movements checkpoint watermark)
  and `Inline` in integration tests so POST→GET assertions are deterministic.
  `Analytics:AutoBackfill=true` rebuilds uninitialized projections at startup; large
  databases should keep it `false`.
- **Eventual consistency** is intentional: a read immediately after a write may briefly
  return the previous projection. The stock adjust/transfer POST returns the committed
  `StockDto`, so `StockManagement` updates the affected row locally instead of reloading.
  `/api/orders` stays on Sales (read-your-writes).
- **Repair** is Admin-only under `/api/analytics/read-models`. Since Stage 31 Крок 3 all
  three operations work off the Stage 23 journal (read through `IIntegrationEventJournal`),
  never a source schema: `GET /status` (read-model counts, `IsInitialized`, `LastSuccessAt`,
  `LastError`, journal backlog), `POST /rebuild` (journal replay in dependency order —
  orders run two disjoint passes, commits before transitions) and `POST /reconcile`
  (compares the latest journal fact per key against the read models, repairs drift, and
  leaves unverifiable rows alone). A full rebuild is idempotent; rebuild and reconcile
  share the same 409 gate.
- **Snapshots**: item updates refresh the current stock-level item names; a warehouse rename updates
  `WarehouseReadModels` only, so existing stock-level and movement rows keep the name captured
  when they were projected (a later stock projection may pick up the new name). Movement and
  order rows are never rewritten.

### Transactional outbox (`core`, Stage 23)

Post-commit side effects are delivered through `core."OutboxMessages"` instead of an inline
`mediator.Publish`:

- **Atomic write**: `IOutbox.EnqueueAsync` serializes the event (`OutboxJson`, camelCase) and
  saves it on the same `CoreDbContext` transaction as the business change. A rolled-back sale
  leaves no row; a committed sale always leaves one.
- **Delivery**: `OutboxProcessor` (a `BackgroundService`; the `Outbox` section configures
  `Enabled`, `PollIntervalSeconds`, `BatchSize`, `MaxRetries`) polls pending rows, resolves the
  CLR type from `Type`, deserializes the payload and publishes it through MediatR in a fresh DI
  scope. Success sets `ProcessedAt`; failure increments `Retries` and records `Error` until
  `MaxRetries`. Delivery is at-least-once and survives an API restart because pending rows stay
  in the table.
- **What moves through it**: `OrderCommittedEvent`, `OrderCancelledCommittedEvent`,
  `OrderStatusChangedCommittedEvent`, `WarehouseChangedEvent`, `StockLevelChangedEvent`,
  `ItemChangedEvent`, `PurchaseOrderReceivedEvent`. The stock-critical `OrderCreatedEvent` /
  `OrderCancelledEvent` stay transactional, because their failure must roll the order back.
- **Consumer contract**: every handler is idempotent (unique `Invoices.OrderId`,
  `CustomerOrders.OrderId`, `LoyaltyTransactions (OrderId, Type)`, read-model upsert keys,
  `StockMovement.Reference = "PO-{id}"`), so a duplicate delivery is a no-op. The Finance
  invoice header and its lines are written in one transaction.
- **Admin** (`/api/core/outbox`, Admin only): `GET /` (paged, `processed` filter),
  `GET /status` (pending/failed/processed + last publish), `POST /{id}/retry`,
  `POST /process-now` and `DELETE /processed?olderThanDays=7`. The read-model status endpoint
  (`GET /api/analytics/read-models/status`) also reports the outbox backlog.
- **No broker**: this stage is PostgreSQL outbox + polling + MediatR. MassTransit/RabbitMQ
  belongs to the Stage 30–38 microservices migration; delivery is at-least-once, not
  exactly-once.

### Interactive charts (Stage 24)

The dashboard renders two charts from read-model aggregates; no business rules are added and
nothing is written on the read path:

- **Endpoints** (`[Authorize]`): `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day|month`
  (order count + revenue per UTC day/month bucket, cancelled orders excluded, defaults to the
  current UTC month; a date-only `to` covers the whole day; `to < from` → 400) and
  `GET /api/analytics/orders-by-warehouse?from=&to=` (order count + revenue per warehouse,
  ordered by count descending; warehouses without orders are omitted).
- **Queries** read only `OrderReadModels` in `AnalyticsDbContext` — no cross-schema joins on the
  request path, so Stage 24 depends on the Stage 22 read models and the Stage 23 delivery
  guarantees but owns no projection of its own.
- **Frontend**: `chart.js` + `ng2-charts` are loaded with the lazy `/dashboard` chunk (initial
  bundle budget unaffected). The shared `UiChart` owns the theme-aware defaults (line/bar/pie
  palettes, axis/grid/legend/tooltip colours from `core/utils/chart-colors.ts`), plus the
  loading skeleton, empty state and inline error. `SalesDynamicsChart` is a revenue line chart
  with a `day`/`month` toggle; `OrdersByWarehouseChart` is a doughnut of order counts with
  revenue in the tooltip. A range selector (current month / 3 / 6 / 12 months) computes an
  inclusive UTC window, and each chart loads independently so one failing endpoint never blanks
  the other chart or the KPI cards. Chart height is a CSS custom property capped at 240px below
  640px, and flipping the theme recolours charts without a reload.

### Admin UI (`/admin`, Stage 25)

`/admin` is a lazy Angular area behind `adminGuard`: anonymous visitors go to
`/login?returnUrl=...`, `Manager`/`WarehouseWorker` to `/dashboard`, and only `Admin` reaches
the pages. The API is the hard boundary — every endpoint used here is
`[Authorize(Roles = "Admin")]`, so non-admins get 401/403 even if they bypass the UI.

- **`/admin/users`** — paged account table (search over email/first/last name, status and role
  filters, 20 per page). Pending accounts can be activated, active/pending accounts blocked
  after confirmation, blocked accounts unblocked; roles change in a modal. The current
  administrator's own row is read-only («Ваш акаунт»), and the API rejects self-block and
  self-role-change with 400. Users are never deleted — blocking is the soft alternative, and a
  blocked account receives a Ukrainian 403 at login.
- **`/admin/outbox`** — backlog counters (pending/failed/processed, last delivery, checked at),
  a processed filter, paged rows with the derived status, retry count and error text. The
  payload opens in a read-only monospace modal; retry (with a redelivery/idempotency warning for
  already-processed rows), «Обробити зараз» and «Очистити оброблені» (N days, `0` = all) reuse
  the Stage 23 endpoints. There is no auto-refresh — the page reloads on demand and after every
  action.
- **`/admin/messaging`** — RabbitMQ queue monitor (Stage 30): queue depths (ready/unacked/
  consumers) and a DLQ/working badge from the Management API; the DLQ message panel opens for
  `_error` queues only — peeking a working queue over AMQP would compete with its consumers.
  The payload opens in a pretty-printed modal, replay runs as a direct action with a toast
  carrying the backend's Ukrainian text, and discard goes through a confirmation modal. Broker
  failures surface verbatim (Ukrainian 503/404 texts). No auto-refresh — the page reloads on
  demand and after every action.

### Sales order create UX (`/sales/create`, Stage 26)

The order form keeps its layout but replaces the product `<select>` with an inline search and
persists work in progress:

- **Product autocomplete** — the shared `UiAutocomplete` filters the already-loaded catalog
  locally, case-insensitively by SKU or name. It supports ↑/↓/Enter/Esc, closes on outside
  click, and renders each option as `code · name — price` with a per-warehouse stock hint;
  products with no stock at the selected warehouse stay visible but disabled. Products already
  added to another row are excluded — increase the quantity instead. The selected row keeps the
  price and stock hint, so no extra HTTP requests are made.
- **Local Storage drafts** — every form change is written to
  `moduloerp:order-create-draft` after a 300 ms debounce (warehouse, customer, redeemed points,
  item ids/quantities and a `savedAt` timestamp; the CRM picker owns the customer, so no free
  text is stored). Opening `/sales/create` restores the draft automatically, reloads stocks and
  the quote, and shows a «Відновлено незбережену чернетку від …» notice plus an «Очистити
  чернетку» header action. A successful save clears the draft before redirecting to `/sales`,
  an empty form removes the key, and corrupted or foreign JSON is ignored and deleted. Storage
  failures (quota, private mode) are swallowed so the form keeps working.
- **Scope** — the draft is browser-local only: no backend `Draft` order status, no cross-device
  sync, and no draft for other pages.

### File generation (Stage 27)

Generated documents are produced in memory from the stored data and downloaded
straight from the browser:

- **Invoice PDF** — `GET /api/finance/invoices/{id}/pdf` (Admin/Manager) renders a Ukrainian
  A4 invoice with QuestPDF from the immutable invoice snapshot (header, customer, meta block,
  item table, totals and footer; `uk-UA` money/date formatting), so a later catalog change
  cannot rewrite an issued document. An unknown invoice is 404. The invoice detail page adds
  a «Завантажити PDF накладну» button.
- **Stock-movement export** — `GET /api/stocks/movements/export?format=xlsx|csv`
  (Admin/Manager/WarehouseWorker) builds the journal with EPPlus (.xlsx: styled frozen header
  row, auto-filter, date format) or CSV (UTF-8 BOM, `;` separator) using the same
  warehouse/type/date filters and newest-first ordering as the journal; paging is ignored
  because an export always contains every matching row. Unknown or missing `format` → 400.
  The `/movements` page adds «Експорт у Excel»/«Експорт у CSV» buttons next to the filters.
- **Licences** — the PDF service sets the QuestPDF Community licence and the EPPlus
  non-commercial licence is declared for the organisation «ModuloERP»; commercial use
  requires paid keys. `Microsoft.Bcl.Cryptography` is pinned to 10.0.16 to clear the NU1903
  advisory pulled in by the new packages.

### Delivery & fiscalization (Stage 28)

Carrier and ПРРО integrations live behind typed `HttpClient`s; every wire contract is
stubbed in tests with loopback `HttpListener` servers, never the real services:

- **Carriers (Nova Poshta / Ukrposhta)** — `ERP.Modules.Delivery` owns the `delivery`
  schema (`DeliveryProviders` seeded by migration, `Shipments` with a unique `OrderId`,
  append-only `ShipmentTracking`). Since Stage 31 Крок 4 Delivery has no Sales reference:
  the order recipient is resolved through `IOrderReader` (missing → 404), and the
  tracking mirror is applied on the Sales side through post-commit facts.
  `POST /api/delivery/shipments` (Admin/Manager) creates the ТТН at the carrier and,
  after the commit, publishes `ShipmentSynced` — Sales applies the
  `TrackingNumber`/`ShippingProviderId`/`DeliveryCost`/`DeliveryStatus = Created`
  mirror (eventual consistency; a failed publish is a warning, never a 500; the `/sync`
  sweep republishes non-terminal shipments — self-heal); a repeat is 409, a carrier
  failure is 502 (`DeliveryApiException`) and stores nothing. `.../sync` and `sync-all`
  poll carrier statuses, append tracking rows and publish the mirror fact; terminal
  statuses never regress. When the carrier reports `Delivered`, the sync publishes
  `ShipmentDelivered` (best-effort) and Sales applies the `Shipped` transition
  (stamping `ShippedAt`); the committed `Shipped` transition is delivered back to
  Delivery through the outbox, which advances the shipment `Created → InTransit` locally
  (no carrier call, no tracking rows).
  **Known limitation:** the NP v2.0 JSON envelope and the entire Ukrposhta contract are
  best-effort placeholders (no keys available to verify); the mapping is isolated per
  carrier for later replacement.
- **ПРРО (Checkbox / Вчасно.Каса)** — `finance."FiscalReceipts"` (unique `OrderId`). The
  Finance outbox handler filters `OrderStatusChangedCommittedEvent` to `NewStatus == Paid`
  and issues a receipt with the configured `Fiscal:ActiveProvider`; a provider failure
  stores a `Failed` row with the error message and never blocks the order. Admin
  `POST /api/fiscal/receipts/{id}/reissue` retries through the receipt's own provider: a
  repeated refusal answers 200 with the refreshed `Failed` row (the outcome is data),
  reissuing `Sent`/`Acknowledged` is 400. **Known limitation:** both provider wire
  contracts are unconfirmed placeholders isolated in their files.
- **Configuration** — keys never live in the repo: `Delivery:<Carrier>:BaseUrl/ApiKey/
  TimeoutSeconds` and `Fiscal:<Provider>:BaseUrl/ApiKey/TimeoutSeconds` + `Fiscal:
  ActiveProvider` via `appsettings.json` placeholders + User Secrets. `GET
  /api/delivery/providers` never exposes keys (only `hasApiKey` readiness).
- **Frontend** — `/delivery` (Admin/Manager sidebar link «📬 Доставка»): shipment list
  with carrier/status filters, the «Створити ТТН» modal (Paid orders only, recipient
  snapshot prefill), sync-all, and a details page with the tracking history; `/fiscal`
  (Admin-only, behind `adminGuard`, sidebar «💳 Фіскалізація»): receipt list with
  provider/status filters and «Перевідправити» for `Failed` rows. The Sales order list
  shows the delivery column (tracking number + status badge) with «Створити ТТН» for Paid
  orders, and the order-create form accepts an optional carrier + shipping cost (both may
  be overwritten later by the ТТН).
- **Dependencies** — Stage 28 builds on Stage 19 (invoices/order statuses), Stage 21
  (`OrderStatusChangedCommittedEvent`) and Stage 23 (the outbox that reliably delivers the
  fiscalization/tracking events); it introduces no payment business rules of its own.

## Implemented so far (Stages 1–31)

| Stage | What was built |
|---|---|
| 1. Backend init | Solution + 4 projects, NuGet packages, `docker-compose.yml`, connection string, per-module `DbContext` with `HasDefaultSchema(...)`, DI registration, Swagger boot |
| 2. Core DB | `User` (+ `UserRole`: Admin, Manager, WarehouseWorker), `CoreItem` entities, Fluent API config (length limits, unique indexes, `HasConversion<string>()`, price precision), `InitialCore` migration |
| 3. Auth | `JwtSettings` config, `IJwtTokenService`/`JwtTokenService` (claims: sub, email, name, role; HMAC-SHA256), `AddAuthentication().AddJwtBearer()` + `UseAuthentication()/UseAuthorization()`, `RegisterRequestDto`/`LoginRequestDto`/`AuthResponseDto`, `AuthController` (`register`/`login` with BCrypt), RBAC test endpoints (`/user-test`, `/admin-only`) |
| 4. Angular + Tailwind shell | `erp-frontend` (standalone + routing), Tailwind v4, folder structure (`core/`, `shared/`, `features/`, `layout/`), `sidebar` / `header` / `app-layout` components, routing via `AppLayout` + `dashboard` |
| 5. Shared frontend layer | `ApiService` (`http://localhost:5001/api` + get/post/put/delete), functional `authInterceptor` (adds `Authorization: Bearer <token>`), standalone `ui-button` (variants, loading spinner), `ui-table` (configurable columns), `ui-modal` (`isOpen`/`isOpenChange`), `ui-input` (Reactive Forms, validation errors) |
| 6. Inventory backend | `Warehouse` / `Stock` entities, FluentValidation (`CreateWarehouseValidator`, `UpdateStockValidator`), `WarehouseDto` / `StockDto` / `AdjustStockDto`, `InitialInventory` migration, `IInventoryService`/`InventoryService` (`GetStocksByWarehouseAsync`, `AdjustStockAsync` with read-join to Core for item names), `WarehousesController` + `StocksController` with role guards |
| 7. Inventory frontend | `InventoryService` (via `ApiService`), `INVENTORY_ROUTES` lazy chunk, `WarehouseList` + `StockManagement` pages (manual ItemId entry — no catalog endpoint), sidebar `📦 Складський облік`, route titles via `withComponentInputBinding()`; manual E2E passed (201 warehouse, stock adjust + list) |
| 8. Auth UI | `auth.models`, `AuthService` (raw JWT in `erp_auth_token` + user JSON, `redirectAfterAuth()`), `authGuard`/`guestGuard`, `isHttpError` util, `AuthCard` wrapper, login/register pages, live header (display name + logout); 19 spec files / 38 tests green; manual E2E passed (register → role redirect → logout clears session) |
| 9. Sales backend | `Order`/`OrderItem`/`OrderStatus`, `CreateOrderDto` (+ `Dictionary<string,string> CustomerInfo`, `WarehouseId`) / `OrderDetailsDto`, `SalesDbContext` + `InitialSales` (`jsonb`, string status, `numeric(10,2)`, cascade), `ISalesService`/`SalesService` (transaction, historical `BasePrice`, deduped totals, publishes `OrderCreatedEvent`), `OrdersController` (`[Authorize]`, `ValidationProblem`, paged list + details), `CreateOrderValidator` (phone key required case-insensitive, warehouse required); closeout E2E proved historical pricing (catalog 1500→9999, stored order total stays 4500) |
| 10. MediatR events | MediatR 14.2.0 across Core/API/Sales/Inventory, `ConfigureMediatR` assembly scanning, immutable `OrderCreatedEvent` record in `ERP.Core/Events`, publish inside the sales transaction (handler failure ⇒ rollback), `OrderCreatedEventHandler` in Inventory (decrement or throw `InsufficientStockException` → 409); live E2E: stock 10→7 on sale, 100-unit order → 409 with stock unchanged and zero new order rows |
| 11. Sales frontend | `CatalogItemDto`/`CatalogService` + `GET /api/items` (read-only catalog for price lookups), `SalesService` (via `ApiService`: `getOrders()`/`getOrder()`/`createOrder()`/`getCatalogItems()`), `SALES_ROUTES` lazy chunk (`/sales` → `OrderList`, `/sales/create` → `OrderCreate`), `OrderCreate` (typed `FormBuilder` form: warehouse picker, customer name/phone, `FormArray` item rows with catalog dropdown + per-warehouse availability hints + zero-stock options disabled, live total via `valueChanges`, Ukrainian 409 message; rows `track $index` per NG0956), `OrderList` (`UiTable`: number/date/phone/sum/status-label columns, "+ Нове замовлення" → `/sales/create`), sidebar `💰 Продажі`; 22 spec files / 46 tests green; manual E2E passed (3-row order → redirect → history shows new row) |
| 12. Testing/audit | `ERP.IntegrationTests` over shared Testcontainers PostgreSQL (`TestFixture`, delta-based assertions), audit logging of MediatR events (`[Audit]` lines), refactor pass |
| 13. Inventory refactor | Warehouse CRUD end-to-end (PUT/DELETE + table + accordion + transfer dialog), order status flow (`PATCH /api/orders/{id}/status`, Admin/Manager only, `InvalidOrderStatusTransitionException` → 409), cancel compensation (nullable `Order.WarehouseId` + `RefundRequired` + `OrderCancelledEvent` in one Sales transaction: Paid→Cancelled returns stock + refund flag, Shipped→Cancelled forbidden), order list with expandable rows, cancelled-visible-by-default + filter, hand-rolled phone mask, shared `formatMoney`/`formatPhone`/`sort`, `UiTable` `align`, header page title from route `title` |
| 14. Product catalog | `POST /api/items` (plain `[Authorize]` so warehouse workers can quick-create; `ItemName255` migration) + `/catalog` page with sortable `UiTable` + quick-create mini-form in the stock operation modal (create-and-receive in one flow) |
| 15. Stock movements | `StockMovement` journal entity (`AddStockMovements` migration) + logging in adjust/transfer/order-created/order-cancelled handlers (`CreatedBy` from `User.Identity.Name`; order-driven rows use `"Замовлення #id"`) + `GET /api/stocks/movements` (paged, warehouse/type/date filters, newest-first, transfer matches either leg) + `/movements` journal page (filters + pager + In/Out/Transfer badges) |
| 16. Dashboard analytics | `ERP.Modules.Analytics` read-only module + `GET /api/analytics/summary` (items/warehouses/active-orders-this-month KPIs) + `GET /api/analytics/low-stock?threshold=5` (thinnest-first, Core/Inventory read-joins) + dashboard wired to live data (KPI cards with skeleton loaders + inline errors, warnings table with red `bg-red-50` zero-stock rows via additive `UiTable.rowClass`, quantity right-aligned like catalog prices); 43 backend / 160 frontend tests green |
| 17. User profile & settings | `GET /api/profile/me` (id from JWT; `Email`/`FirstName`/`LastName`/`Role`/`CreatedAt`; names added to `User` via `AddUserNames`) + `POST /api/profile/change-password` (FluentValidation: ≥ 8 chars, digit, special char, matching confirmation; old password verified with BCrypt; `CurrentPassword` validation error on mismatch) + header account dropdown (CDK overlay: «Мій профіль» / «Вийти») + lazy `/profile` page (read-only personal card with Ukrainian role badge, password form with mirrored client validation and success toast, light/dark theme via `ThemeService` persisted in `localStorage`); 53 backend / 192 frontend tests green |
| 18. Profile enhancements & registration approval | Theme switcher moved into the header account menu; password form collapsed into an accordion; profile page edits first/last name and email via `PUT /api/profile/update-info` (names required, save disabled until a real change, header full name synced); changing email requires the current password, verified with BCrypt **before** the uniqueness check; registration requires first/last name and stores new accounts as `PendingApproval` (`AddUserStatus` migration keeps existing users `Active`), returns `202` without a token and blocks login with `403` until an administrator activates the account; `Username` removed entirely (`RemoveUserName` backfills `FirstName`, JWT name claim/display name now use `FirstName LastName`, legacy sessions migrate on load); 71 backend / 209 frontend tests green |
| 19. Finance & accounting | `ERP.Modules.Finance` (`finance` schema) + `InitialFinance`: invoices auto-created from committed sales via `OrderCommittedEvent`/`OrderCancelledCommittedEvent` (published **after** commit, so a Finance failure is logged, not returned; `/api/finance/invoices/sync` regenerates missing ones, idempotent per order), manual income/expense transactions with base-currency conversion, period summary (income/expenses/net profit), NBU currency rates with refresh + effective-date lookup; `/finance` lazy frontend (invoice list + detail, transactions, summary, rates); 401/403 auth matrix (`FinanceAuthTests`) |
| 20. Purchasing & suppliers | `ERP.Modules.Purchasing` (`purchasing` schema): suppliers with terms + soft delete, per-supplier price lists (`SupplierItem`, currency inherited from the supplier), purchase orders (`Draft → Ordered → Received`/`Cancelled`, `PO-{yyyy}-{id:D6}` numbers, price-list or manual costs, duplicate-line grouping), receipts that post Inbound stock through `PurchaseOrderReceivedEvent` with document-level idempotency (`StockMovement.Reference = "PO-{id}"`, Admin-only `/repost` repair path), reorder rules (unique warehouse+item pair) with per-rule suggestions and auto-generated `Draft` orders grouped by supplier+warehouse, plus an opt-in background worker (`Purchasing:AutoReorderEnabled`); `/purchasing` lazy frontend (suppliers, supplier details/price list, order list with receive/repost, create/edit, reorder rules + suggestions); 140 backend / 320 frontend tests green |
| 21. CRM & loyalty | `ERP.Modules.CRM` (`crm` schema): customers (`CUS-{sequence:D6}`, Ukrainian phone normalization, duplicate phone/email → 409, Active/Inactive/Blocked), append-only interaction timeline, loyalty accounts + ledger (Bronze/Silver/Gold/Platinum tiers with 0/3/5/7 % base discounts, 1 point = 1 UAH, redemption capped at 20 % of subtotal and the balance), discount rules (percent/fixed, tier/segment/min-amount/validity targeting, priority, soft delete), RFM scoring + LTV metrics recomputed from the `CustomerOrders` projection, Admin reconcile/metrics endpoints and an opt-in segment-refresh worker; Sales checkout now takes `customerId` + `redeemPoints`, persists the customer snapshot and price breakdown, and the read-only quote endpoint prices the order; post-commit handlers reserve/earn/restore points and sync statuses; `/crm` lazy frontend (customer list/card, discount rules, shared `CustomerPicker`) plus Sales order create/list integration; 222 backend / 416 frontend tests green |
| 22. CQRS read models | `ERP.Modules.Analytics` gained `AnalyticsDbContext` (`analytics` schema: item, warehouse, stock-level, stock-movement and order read models + projection checkpoints). Dashboard/low-stock/stock/movement GETs moved to MediatR queries over the read models (no cross-context joins in the request path). `ItemChangedEvent`/`WarehouseChangedEvent`/`StockLevelChangedEvent` and the post-commit order/purchase events feed idempotent projection handlers with a bounded queue and a stock-journal safety-net sweep (`Analytics:ProjectionMode=Background`; `Inline` in tests). Admin `/api/analytics/read-models/status\|rebuild\|reconcile` report and repair drift; rebuild is dependency-ordered and idempotent. Reads are eventually consistent, command responses carry the committed row, and `StockManagement` updates locally instead of reloading; 252 backend / 420 frontend tests green |
| 23. Transactional outbox | `core."OutboxMessages"` + `IOutbox`/`Outbox` (the row is written on the business transaction) + `OutboxProcessor` polling publisher (fresh DI scope per message, `ProcessedAt`/`Retries`/`Error`, retry limit). Sales/Inventory/Catalog/Purchasing queue their post-commit events through it, while stock-critical order events stay transactional. Every consumer is idempotent and the Finance invoice header + lines are atomic. Admin `/api/core/outbox` (list/status/retry/process-now/cleanup) plus an outbox backlog in the read-model status. Delivery is at-least-once; no broker until the Stage 30–38 migration; 273 backend / 420 frontend tests green |
| 24. Interactive charts & dashboards | `GET /api/analytics/sales-dynamics?from=&to=&groupBy=day\|month` (order count + revenue per UTC bucket, cancelled excluded, whole-day `to`, 400 on a reversed range) and `GET /api/analytics/orders-by-warehouse` (per-warehouse count + revenue, count-descending) over the Stage 22 `OrderReadModels`. Frontend `chart.js` 4 + `ng2-charts` 10 behind the theme-aware `UiChart` (line/bar/pie palettes, axis/grid/legend/tooltip colours, skeleton/empty/error states), loaded with the lazy `/dashboard` chunk; revenue line chart with a `day`/`month` toggle, orders-by-warehouse doughnut, range selector (current month/3/6/12) on an inclusive UTC window, independent loading per chart and a 240px height cap below 640px; the dark-theme switch recolours charts live; 284 backend / 447 frontend tests green |
| 25. Admin UI (users + outbox) | `UserStatus.Blocked` + blocked-login 403 and `UserAdminService` in Core, Admin-only `UsersController` (`GET /api/users` paged with search/status/role filters, `GET /api/users/{id}`, `PATCH .../activate\|block\|unblock\|role` plus a unified `.../status`; self-block/self-role-change → 400, unknown id → 404). Lazy `/admin` area behind `adminGuard` (anonymous → login with `returnUrl`, other roles → dashboard) with the Admin-only «Користувачі»/«Черга повідомлень» sidebar links. `/admin/users` supports activation, blocking/unblocking, role changes in a modal, a read-only self row, filters and paging; `/admin/outbox` shows counters, a processed filter, payload viewer and retry/process-now/cleanup over the Stage 23 endpoints. Tests: 10 `UserAdminTests`, 4 guard tests, 12 `UserList` + 11 `OutboxList` specs; 295 backend / 480 frontend tests green |
| 26. Sales OrderCreate UX | Shared `UiAutocomplete` (local case-insensitive name/SKU filtering, ↑/↓/Enter/Esc, outside-click close, disabled out-of-stock options) replaces the product `<select>` on `/sales/create`; each row shows the code/name/price and a per-warehouse stock hint, and already-added products are excluded. The form is persisted to Local Storage (`moduloerp:order-create-draft`, 300 ms debounce: warehouse, customer id, redeemed points, item ids/quantities, `savedAt`) and restored on open with a Ukrainian notice, reloaded stocks/quote and an «Очистити чернетку» action; corrupted JSON is discarded, an empty form removes the key, and a successful save clears it before redirecting. Tests: 11 `UiAutocomplete` + 6 `order-draft` + new `OrderCreate` cases; 508 frontend tests green, backend unchanged, manual browser E2E passed 2026-12-15 |
| 27. File generation | QuestPDF renders the Ukrainian A4 invoice PDF (`GET /api/finance/invoices/{id}/pdf`; 404 unknown) from the immutable invoice snapshot, and EPPlus exports the stock-movement journal as .xlsx (styled frozen header, auto-filter, date format) or CSV (UTF-8 BOM, `;` separator) with the journal's warehouse/type/date filters and newest-first order (`GET /api/stocks/movements/export?format=xlsx\|csv`; unknown format → 400). Frontend: `ApiService.download` + shared `saveBlob`, a «Завантажити PDF накладну» button on the invoice detail and «Експорт у Excel»/«Експорт у CSV» on the movements journal. QuestPDF Community / EPPlus non-commercial licences; 304 backend / 520 frontend tests green |
| 28. Delivery & fiscalization | `ERP.Modules.Delivery` (`delivery` schema: `DeliveryProviders` seeded, `Shipments` unique `OrderId`, append-only `ShipmentTracking`) with Nova Poshta / Ukrposhta typed clients: ТТН creation (409 duplicate, 502 carrier failure via `DeliveryApiException`), tracking sync/sweep, best-effort `Delivered → Shipped` order shipping and an outbox listener advancing `Created → InTransit`; orders gain the delivery mirror (`TrackingNumber`/`ShippingProviderId`/`ShippedAt`/`DeliveryCost`/`DeliveryStatus`). Finance gains `FiscalReceipts` + Checkbox / Вчасно.Каса typed clients: the outbox handler fiscalizes the committed `Paid` transition (provider failure → `Failed` row, order never blocked) and Admin reissue retries through the receipt's provider (repeat refusal = 200). `/api/delivery/*` (Admin/Manager) and `/api/fiscal/*` (Admin); keys via `Delivery:*`/`Fiscal:*` configuration, never the repo. Frontend: `/delivery` (list + filters, create-TTN modal, sync-all, details with tracking history), `/fiscal` (Admin-only receipt list + «Перевідправити»), Sales order list delivery column + «Створити ТТН», order-create carrier/cost prefill (draft-persisted); 344 backend / 627 frontend tests green; carrier/ПРРО wire contracts are documented placeholders until provider keys arrive |
| 29. Containerized dev stack & monitoring | Full `docker compose` dev stack — containerized `erp_api` (:5010) / `erp_frontend` (:4300, nginx same-origin `/api` proxy + runtime `config.js` from `ERP_API_URL`) alongside `erp_db`, Prometheus + Grafana + postgres_exporter monitoring (9090/3000), `/health*` endpoints (Admin/Manager) and an anonymous `/metrics` (prometheus-net), GitHub Actions CI (build/test/docker-build on push/PR) |
| 30. RabbitMQ & integration contracts | `ERP.Messaging` composition root (MassTransit pinned to the last Apache-2.0 line 8.5.x; the bus registers only when `Messaging:Mode != InProcess` and `RabbitMq:Enabled`) + `ERP.Contracts` — immutable integration-event records with zero package/project references; the broker (`erp_rabbitmq`, AMQP 5672 / Management 15672) joins the dev stack and the Admin queue/DLQ endpoints talk to it |
| 31. Service-boundaries decoupling | No module references another module (CRM/Delivery/Purchasing dropped their Sales/Inventory references); cross-module reads go through `ERP.Contracts` read contracts (`ICatalogReader`/`IOrderReader`/`IInventoryReader` + snapshot DTOs) and side effects through integration events (Finance↛Sales via `InvoicePaid`/`InvoiceVoided`, ADR 0003; Delivery mirrors shipments through post-commit facts; CRM reconcile replays the Stage 23 journal); `ERP.ArchitectureTests` (96 metadata-only rules, a CI fail-fast step); canonical `/api/v1` routes + the `/api` alias, `X-Correlation-Id` end-to-end, and the route→service ownership map (`Docs/Architecture/Api-Route-Ownership.md`) |

## Getting Started

### Prerequisites

- .NET 10 SDK (includes `dotnet-ef` global tool: `dotnet tool install --global dotnet-ef`)
- Node.js + Angular CLI 21 (`npm i -g @angular/cli`)
- Docker Compose (PostgreSQL + the containerized API/frontend/monitoring stack + RabbitMQ broker)

### 1. Start the database

```bash
docker compose up -d
```

Container `erp_postgres_db`, db `modulo_erp_db`, user `erp_admin`, host port `5432`.
Since Stage 29 Крок 4 the same command brings up the full dev stack (since Stage 32
Крок 5 the public entry is the gateway on `5010`, frontend on `4300`, monitoring —
see §7); for the database alone use `docker compose up -d erp_db`.

Since Stage 32 Крок 3 the stack also uses a dedicated `erp_inventory` database
(the extracted Inventory service and, transitively, the monolith's
`InventoryDbContext`). A fresh volume gets it automatically from
`docker/postgres/init/01-databases.sql` (mounted read-only; postgres runs init
scripts only on an **empty** `pgdata`). For an existing dev volume, create it
manually:

```bash
docker exec erp_postgres_db psql -U erp_admin -d postgres -c "CREATE DATABASE erp_inventory;"
```

### 2. Configure secrets (required)

`appsettings.json` ships a `ConnectionStrings:DefaultConnection` template with an **empty** password and an empty `JwtSettings:Secret`. Do not commit real values — use User Secrets (secret id is already in `ERP.API.csproj`). The host requires `DatabaseSettings:Password` and throws at startup without it; it overwrites the template's password.

```bash
dotnet user-secrets set "DatabaseSettings:Password" "erp_secure_password123" --project ERP.API
dotnet user-secrets set "JwtSettings:Secret" "<long_random_secret_min_32_chars>" --project ERP.API
# Optional: override the whole template (host/port/db/user) instead of only the password.
# dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=modulo_erp_db;Username=erp_admin;Password=..." --project ERP.API
```

`JwtSettings:Issuer` (`ModuloERP.API`), `Audience` (`ModuloERP.Angular`), `ExpiryInMinutes` (60) already have defaults in `appsettings.json`.

Carrier and ПРРО keys (Stage 28) are **optional for startup** — the API boots without them — but ТТН creation/sync answer 502 and fiscal receipts land as `Failed` rows until you set them via User Secrets:

```bash
dotnet user-secrets set "Delivery:NovaPoshta:ApiKey" "<np key>" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:ApiKey" "<ukr key>" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:ApiKey" "<checkbox key>" --project ERP.API
dotnet user-secrets set "Fiscal:ActiveProvider" "Checkbox" --project ERP.API
```

**No real keys yet — local stubs.** For development and manual E2E runs the carrier/ПРРО APIs can be replaced by a dependency-free Node stub (`scripts/e2e-stub-server.mjs`, loopback-only): NP `9901`, UP `9902`, Checkbox ПРРО `9903`, plus an unauthenticated control plane on `9900`.

```bash
# terminal 1 — start the stubs
node scripts/e2e-stub-server.mjs
# terminal 2 — point the configuration at them (the stub ignores the key value), then restart the API
dotnet user-secrets set "Delivery:NovaPoshta:BaseUrl" "http://127.0.0.1:9901/" --project ERP.API
dotnet user-secrets set "Delivery:NovaPoshta:ApiKey" "e2e-stub-key" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:BaseUrl" "http://127.0.0.1:9902/" --project ERP.API
dotnet user-secrets set "Delivery:Ukrposhta:ApiKey" "e2e-stub-key" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:BaseUrl" "http://127.0.0.1:9903/" --project ERP.API
dotnet user-secrets set "Fiscal:Checkbox:ApiKey" "e2e-stub-key" --project ERP.API
```

`POST http://127.0.0.1:9900/__control` patches the stubs live (`npStatusText`, `ukStatusText`, `rejectCreates`, `rejectStatusPolls`, `rejectIssues`, counters — e.g. `{"npStatusText":"delivered"}` makes the next poll report Delivered); `GET /__state` shows the current values.

**Removing the stubs** — delete the six settings above (the API falls back to the `appsettings.json` placeholders) and stop the stub terminal:

```bash
dotnet user-secrets remove "Delivery:NovaPoshta:BaseUrl" --project ERP.API
dotnet user-secrets remove "Delivery:NovaPoshta:ApiKey" --project ERP.API
dotnet user-secrets remove "Delivery:Ukrposhta:BaseUrl" --project ERP.API
dotnet user-secrets remove "Delivery:Ukrposhta:ApiKey" --project ERP.API
dotnet user-secrets remove "Fiscal:Checkbox:BaseUrl" --project ERP.API
dotnet user-secrets remove "Fiscal:Checkbox:ApiKey" --project ERP.API
```

Never point real provider keys at the stubs — the control plane has no authentication.

### 3. Apply migrations

```bash
dotnet ef database update --context CoreDbContext       --project ERP.Core               --startup-project ERP.API
dotnet ef database update --context InventoryDbContext  --project ERP.Modules.Inventory  --startup-project ERP.API
# CRM before Sales: ReplaceCustomerInfoWithCrm backfills crm."Customers"/"CustomerOrders".
dotnet ef database update --context CrmDbContext        --project ERP.Modules.CRM        --startup-project ERP.API
dotnet ef database update --context SalesDbContext      --project ERP.Modules.Sales      --startup-project ERP.API
dotnet ef database update --context FinanceDbContext    --project ERP.Modules.Finance    --startup-project ERP.API
dotnet ef database update --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API
dotnet ef database update --context DeliveryDbContext   --project ERP.Modules.Delivery   --startup-project ERP.API
dotnet ef database update --context AnalyticsDbContext  --project ERP.Modules.Analytics  --startup-project ERP.API
```

Verify in pgAdmin/DBeaver: schemas `core` (`"Users"`, `"Items"`), `inventory` — in the dedicated `erp_inventory` database (`"Warehouses"`, `"Stocks"`, `"StockMovements"`; see below), `sales` (`"Orders"`, `"OrderItems"`), `finance` (`"Invoices"`, `"InvoiceItems"`, `"FinancialTransactions"`, `"CurrencyRates"`, `"FiscalReceipts"`), `purchasing` (`"Suppliers"`, `"SupplierItems"`, `"PurchaseOrders"`, `"PurchaseOrderItems"`, `"ReorderRules"`), `crm` (`"Customers"`, `"CustomerInteractions"`, `"CustomerOrders"`, `"LoyaltyAccounts"`, `"LoyaltyTransactions"`, `"DiscountRules"`), `delivery` (`"DeliveryProviders"`, `"Shipments"`, `"ShipmentTracking"`), and `analytics` (`"ItemReadModels"`, `"WarehouseReadModels"`, `"StockLevelReadModels"`, `"StockMovementReadModels"`, `"OrderReadModels"`, `"ProjectionCheckpoints"`) plus `__EFMigrationsHistory`. `AnalyticsDbContext` is migrated last, after every source schema. The `AddDeliveryIntegrationFields` migration seeds the Nova Poshta / Ukrposhta provider rows (ids 1 and 2).

After the first `AnalyticsDbContext` migration on an existing database, populate the read
side once: `POST /api/analytics/read-models/rebuild` with an Admin token, or set
`Analytics:AutoBackfill=true` before starting the API (large databases should use the
manual rebuild). Without it the read endpoints serve empty/incomplete projections even
though the source schemas are intact.

**Inventory database `erp_inventory` (Stage 32 Крок 3).** The `InventoryDbContext`
command above now targets the dedicated `erp_inventory` database (the
`ConnectionStrings:Inventory` template in `ERP.API/appsettings.json`;
`ERP.Services.Inventory` shares it). The dev-database split was executed and
verified as follows:

1. Apply the four Inventory migrations to the new database:
   `dotnet ef database update --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.Services.Inventory`
2. Move the data: `pg_dump --data-only` per table in FK order
   (`Warehouses` → `Stocks` → `StockMovements`) from `modulo_erp_db.inventory`
   into `erp_inventory`; the MassTransit outbox/inbox rows were left behind (empty).
3. Advance the identity sequences beyond the copied `max(Id)` (pg_dump `setval`;
   next value = max + 1 — no manual `RESTART` needed).
4. Verify with `scripts/verify-inventory-migration.sql` — run the same script
   against both databases and compare the outputs (counts, max Id, Quantity sums,
   movement aggregates, sequences):
   `Get-Content scripts/verify-inventory-migration.sql -Raw | docker exec -i erp_postgres_db psql -U erp_admin -d <db> -tA`
   for `modulo_erp_db` and `erp_inventory`.

Both processes (monolith + `ERP.Services.Inventory`) share this one database;
the old `modulo_erp_db.inventory` schema stays in place until Stage 33/38
(rollback safety) and must stop receiving writes. Day-to-day rollback is the
gateway flag (`Gateway:Routes:inventory:Enabled=false`; compose env
`GATEWAY_INVENTORY_ENABLED`, applied on container recreate — host dev
live-reloads `appsettings.json`); a code-level revert of
the monolith to `modulo_erp_db.inventory` would require reversing the data copy
(`erp_inventory` → `modulo_erp_db.inventory`).

### 4. Run the backend

Run the monolith, the extracted Inventory service, and the YARP gateway (Stage 32 Крок 1–2). The gateway is the frontend entry point on `7001/5001`; it proxies most APIs to the monolith on `http://localhost:5100` and, since Stage 32 Крок 2, the Inventory routes (`/api/warehouses`, `/api/stocks`) to `ERP.Services.Inventory` on `http://localhost:5101`.

```bash
dotnet run --project ERP.API --launch-profile https       # http://localhost:5100 (+ https://localhost:7100)
dotnet run --project ERP.Gateway --launch-profile https   # https://localhost:7001, http://localhost:5001
dotnet run --project ERP.Services.Inventory               # http://localhost:5101 — extracted Inventory service (Stage 32 Крок 2; needs RabbitMQ + bus)
```

Since Stage 32 Крок 2 the gateway's `appsettings.Development.json` points the `inventory` cluster at `http://localhost:5101/`. The service requires the integration bus (`Messaging:Mode` ≠ `InProcess` and RabbitMQ running — it fails fast otherwise). Since Stage 32 Крок 3 the monolith and the service share the dedicated `erp_inventory` database (steps 1/3 above); both processes still consume the inventory integration events — different queues via `RabbitMq:ServiceName` (`erp-api` vs `erp-inventory`), idempotency via `Reference` natural keys.

- Gateway (http profile): `http://localhost:5001` (health: `/health/live`, `/health/ready`; metrics: `/metrics`)
- Monolith API: `http://localhost:5100`
- Inventory service: `http://localhost:5101` (health: `/health/live`, `/health/ready`, `/health`; metrics: `/metrics`; Swagger: `http://localhost:5101/swagger`)
- Swagger: `http://localhost:5100/swagger` (paste JWT via the Authorize button; `Bearer ` prefix is added automatically)

### 5. Run the frontend

```bash
cd erp-frontend
npm install
npm start   # ng serve → http://localhost:4200
```

Login/register pages (behind `guestGuard`) + inventory pages (behind `authGuard`); the header shows the live user with logout. `ApiService` reads the runtime API base from `window.__ERP_API_URL__` (`public/config.js`) and falls back to `https://localhost:7001/api`; `authInterceptor` attaches the token automatically. `scripts/seed-test-users.ps1` seeds test accounts (`admin/manager/worker@erp.local`); new accounts are created as `PendingApproval` and must be activated before login — an administrator approves them from `/admin/users` (`PATCH /api/users/{id}/activate`) or directly in the database (`UPDATE core."Users" SET "Status" = 'Active' WHERE "Email" = ...`).

### 6. Run the tests

```bash
# Backend (stop a running ERP.API first — it locks DLLs and breaks the build)
dotnet test ERP.ArchitectureTests   # fast metadata-only architecture rules — no Docker needed (Stage 31 Крок 5; since Stage 32 Крок 2 also the Inventory-service boundary rules)
dotnet test ERP.Gateway.Tests       # gateway routing/auth/health — in-process, no Docker (Stage 32 Крок 1)
dotnet test ERP.IntegrationTests
# Frontend
cd erp-frontend && npx ng test --watch=false && npx ng build
```

### 7. Containerized stack & monitoring (Stage 29 + 30 + 32)

```bash
docker compose up -d   # erp_db + erp_rabbitmq + erp_api + erp_gateway + erp_inventory + erp_frontend + erp_prometheus + erp_grafana + erp_postgres_exporter
```

- **erp_api** — the API container (root `Dockerfile`, multi-stage SDK → `aspnet:10.0`). **Internal-only since Stage 32 Крок 5 (cutover):** the published `5010` moved to `erp_gateway`; external traffic enters via the gateway (or the nginx proxy on `:4300`). Secrets come from compose env: `DatabaseSettings__Password` (a literal kept in sync with `erp_db`) and `JwtSettings__Secret` via `JWT_SECRET` (dev fallback included). The database must already be migrated (step 3) — the container expects an existing schema and never auto-migrates. Since Stage 32 Крок 3 the monolith's `InventoryDbContext` also reads the dedicated `erp_inventory` database (`ConnectionStrings__Inventory` env).
- **erp_gateway** (Stage 32 Крок 1; cutover Крок 5) — `http://localhost:5010` (published on `127.0.0.1:5010` — the port `erp_api` used before the cutover): the public entry point of the containerized stack. The `inventory` cluster points at `erp_inventory:8080` (Stage 32 Крок 2), the `monolith` cluster at `erp_api:8080`; `erp_frontend`'s nginx proxies `/api/` here. It trusts `X-Forwarded-For/Proto` only from the Docker network (`ForwardedHeaders__Enabled=true`, `KnownNetworks 172.16.0.0/12`, `ForwardLimit=1` — host dev keeps forwarding disabled); note that the direct published path `:5010` bypasses nginx, so the anonymous rate-limit partition is best-effort there (the `:4300` nginx path is the protected one). Rollback flag `GATEWAY_INVENTORY_ENABLED=false` → recreate the container (host dev live-reloads `appsettings.json`). Prometheus scrapes its `/metrics` as job `erp_gateway`.
- **erp_inventory** (Stage 32 Крок 2; cutover Крок 5) — the extracted Inventory service; published on `127.0.0.1:5101` for direct probing (cutover traffic still enters via `erp_gateway`). **Conflict:** the host-dev instance (`dotnet run --project ERP.Services.Inventory`) also binds `5101` — the compose container and a host run cannot run at the same time. Runs with `Messaging__Mode=Broker` and `Catalog__BaseUrl=http://erp_api:8080`; since Stage 32 Крок 3 it owns the dedicated `erp_inventory` database (step 1's init script / manual creation for existing volumes). Prometheus scrapes its `/metrics` as job `erp_inventory`.
- **erp_frontend** — `http://localhost:4300`: nginx serving the built SPA (Angular history fallback) with a same-origin reverse proxy `/api` → `erp_gateway:8080` (Stage 32 Крок 5 cutover — the gateway routes warehouses/stocks to the Inventory service, everything else to the monolith), so CORS is never involved. The runtime API base is injected into `config.js` from `ERP_API_URL=/api` at container start; the host-run `npm start` keeps `4200`.
- **Prometheus** — `http://localhost:9090`: scrapes `erp_api:8080/metrics`, `erp_gateway:8080/metrics`, `erp_inventory:8080/metrics` (anonymous endpoints) and RabbitMQ queue/DLQ metrics via `erp_rabbitmq:15692` (`rabbitmq_prometheus` plugin, enabled by the wrapper image `docker/rabbitmq/Dockerfile`; internal only) over the compose network, and PostgreSQL via `postgres_exporter` (internal port `9187`, not published to the host). Scrape config: `prometheus/prometheus.yml`, 15 s interval.
- **Grafana** — `http://localhost:3000`: sign in as `admin` / `erp_grafana_dev` (dev fallback — override via the `GRAFANA_ADMIN_PASSWORD` environment variable or a `.env` file; sign-up is disabled). The Prometheus datasource and the «ERP Monitoring» dashboard (HTTP traffic, .NET runtime, PostgreSQL) provision automatically from `grafana/provisioning/`.
- **RabbitMQ** (Stage 30 Крок 1) — `http://localhost:15672` (Management UI): sign in as `erp` / `erp_dev_password` (dev fallback — override via the `RABBITMQ_PASSWORD` environment variable or a `.env` file; see `.env.example`). AMQP on host port `5672`. The MassTransit wiring has landed (Stage 30 Крок 3–6): `ERP.Messaging` runs the bus per `Messaging:Mode` — the default `InProcess` (and the `RabbitMq:Enabled` kill switch) keeps the MediatR-only flow untouched, while `Dual`/`Broker` add RabbitMQ publishing/consuming on top of the Stage 23 outbox journal. Queue/DLQ monitoring and dead-letter recovery are Admin-only (`/api/core/messaging/*`, Крок 7). Note (Stage 31 Крок 2): the invoice → order payment-status sync requires `Dual`/`Broker` — under the default `InProcess` the `InvoicePaid`/`InvoiceVoided` facts are journaled in the outbox but not delivered to the Sales consumers (the containerized stack runs `Dual`). Broker-only data reset: `docker compose down rabbitmq`, `docker volume rm modularerp_rabbitmqdata`, `docker compose up -d rabbitmq`; `docker compose down -v` resets every volume (PostgreSQL, RabbitMQ, Grafana and Prometheus included).
- The API health endpoints (`/health`, `/health/ready`, `/health/live` — Admin/Manager) and `/metrics` (anonymous) are documented with examples in `ERP.API.http`.
- **Cutover reconciliation (Stage 32 Крок 5, temporary)** — `scripts/reconcile-inventory-cutover.ps1` compares the live stock in `erp_inventory` against the Analytics `StockLevelReadModels` projection (a mismatch on a pair with inventory activity inside the `-LagSeconds` grace window counts as expected projection lag, settled mismatches are reported as divergences), checks that the legacy `modulo_erp_db.inventory` schema receives no rows after `-CutoverAt`, reports the service outbox lag and RabbitMQ queue depth/DLQ via the Management API (`-SkipRabbit` skips the broker checks). Exit code `0` = healthy, `1` = divergence — wire it to an alert/Task Scheduler run during the stabilization period. Example: `./scripts/reconcile-inventory-cutover.ps1 -CutoverAt "2026-12-31T00:00:00Z"`. The file must keep its UTF-8 BOM (Windows PowerShell 5.1).

### 8. CI: GitHub Actions (Stage 29 Крок 4)

`.github/workflows/ci.yml` runs on pushes and pull requests to `master` (the repo's default branch): `build` (`dotnet build` + `ng build`), `test` (the fast metadata-only `ERP.ArchitectureTests` rules run first — Stage 31 Крок 5 — then `dotnet test`, where the integration tests spin up their own PostgreSQL via Testcontainers — plus `ng test`), and `docker-build` (API, gateway, inventory service, and frontend images, build only — no registry push). No GitHub secrets are required: the tests are self-contained and the compose dev fallbacks (DB password, `JWT_SECRET`, Grafana admin) are deliberate non-secrets.

## API Reference

Base URL: `http://localhost:5001`

Since Stage 31 Крок 6 the routes are versioned: the canonical prefix is `/api/v1/...`, and the compatibility alias `/api/...` (used by the table below, `ERP.API.http`, the Angular app and the nginx proxy) is rewritten onto it before routing — a transition-period alias until the Stage 32+ gateway routes by prefix. Requests may also carry an `X-Correlation-Id` header (client/gateway-supplied, otherwise generated); it is echoed on the response and propagated into logs and integration events. The route → future-service map lives in `Docs/Architecture/Api-Route-Ownership.md`.

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/api/auth/register` | — | `{ firstName, lastName, email, password, role }` (names required; `role`: 0=Admin, 1=Manager, 2=WarehouseWorker) → `202 { firstName, lastName, email, role, status }` **without a token**; creates a `PendingApproval` user (BCrypt hash), email must be unique |
| POST | `/api/auth/login` | — | `{ email, password }` → `{ token, firstName, lastName, email, role }`; `403` while the account is `PendingApproval` or `Blocked` (Ukrainian message) |
| GET | `/api/warehouses` | Admin, Manager | List warehouses |
| GET | `/api/warehouses/{id}` | Admin, Manager | Warehouse by id |
| POST | `/api/warehouses` | Admin, Manager | Create warehouse (validated: name 3–100 chars) |
| PUT | `/api/warehouses/{id}` | Admin, Manager | Update warehouse |
| DELETE | `/api/warehouses/{id}` | Admin, Manager | Delete warehouse (blocked while stock rows reference it) |
| GET | `/api/stocks/{warehouseId}` | Admin, Manager, WarehouseWorker | Stock rows from `analytics."StockLevelReadModels"` (snapshot item names/codes); 404 for an unknown warehouse |
| POST | `/api/stocks/adjust` | Admin, Manager, WarehouseWorker | `{ warehouseId, itemId, quantity }` — creates row or adjusts quantity (quantity ≥ 0); writes an Inbound/Outbound journal row |
| POST | `/api/stocks/transfer` | Admin, Manager | Move quantity between warehouses; writes a Transfer journal row |
| GET | `/api/stocks/movements` | any authenticated | Stock journal from `analytics` read models (paged; `warehouseId`/`type`/`fromDate`/`toDate` filters, newest-first; transfers match either leg) |
| GET | `/api/stocks/movements/export?format=xlsx\|csv` | Admin, Manager, WarehouseWorker | Export the journal as .xlsx (EPPlus) or CSV (UTF-8 BOM, `;` separator) with the same `warehouseId`/`type`/`fromDate`/`toDate` filters (paging ignored, newest-first); unknown or missing `format` → 400 |
| POST | `/api/orders` | any authenticated | `{ warehouseId, customerId, redeemPoints, items: [{ itemId, quantity }], shippingProviderId?, deliveryCost? }` → 201 with totals; the customer must exist and be Active (404 unknown, 400 blocked/inactive); name/phone snapshot and price breakdown come from `ICustomerDirectory`, prices snapshotted historically, stock decremented via event (409 on insufficient stock, order rolled back). The optional delivery prefill (Stage 28) is validated only when sent (`shippingProviderId > 0`, `deliveryCost ≥ 0`) and may be overwritten later by the ТТН |
| GET | `/api/orders` | any authenticated | Order history (cancelled visible by default + status filter; includes items); optional `?customerId=` filter for the customer card |
| GET | `/api/orders/{id}` | any authenticated | Order details by id |
| PATCH | `/api/orders/{id}/status` | Admin, Manager | Status transition (Paid→Cancelled returns stock + sets refund flag, Shipped→Cancelled forbidden → 409) |
| GET | `/api/items` | any authenticated | Catalog for the order builder (id, code, name, basePrice) |
| POST | `/api/items` | any authenticated | Create catalog item (quick-create from the stock modal) |
| GET | `/api/analytics/summary` | any authenticated | Dashboard KPIs from `analytics` read models: items count, warehouses count, active orders this month |
| GET | `/api/analytics/low-stock?threshold=5` | any authenticated | Positions with `quantity <= threshold` (default 5), thinnest-first, from `analytics` read models |
| GET | `/api/analytics/sales-dynamics?from=&to=&groupBy=day` | any authenticated | Order count + revenue per UTC day (`groupBy=day`, default) or month bucket; cancelled orders excluded; defaults to the current month; date-only `to` covers the whole day; reversed range → 400 |
| GET | `/api/analytics/orders-by-warehouse?from=&to=` | any authenticated | Order count + revenue per warehouse from `analytics` read models, count-descending; warehouses without orders are omitted |
| GET | `/api/analytics/read-models/status` | Admin | Per-projection counts, `IsInitialized`, `LastSuccessAt`, `LastError`, movement lag and `IsHealthy` |
| POST | `/api/analytics/read-models/rebuild` | Admin | Rebuild all projections (`null` body) or `{ "projections": ["StockLevels", "StockMovements"] }`; dependency-ordered, idempotent, 409 while a rebuild is running |
| POST | `/api/analytics/read-models/reconcile` | Admin | Compare every projection with its source, repair missing/stale rows and delete orphaned read rows without writing source schemas |
| GET | `/api/core/outbox?processed=&page=&pageSize=` | Admin | Paged outbox rows, newest first (`processed=true/false` filter; `pageSize` ≤ 100): type, derived status, timestamps, retries, error and payload |
| GET | `/api/core/outbox/status` | Admin | `pending` / `failed` / `processed` counters and `lastProcessedAt` |
| POST | `/api/core/outbox/{id}/retry` | Admin | Requeue one row (clears `ProcessedAt`/`Error`/`Retries`); replaying a processed row is safe because consumers are idempotent; 404 for an unknown id |
| POST | `/api/core/outbox/process-now` | Admin | Run one `OutboxProcessor` cycle immediately; returns `attempted` |
| DELETE | `/api/core/outbox/processed?olderThanDays=7` | Admin | Delete processed rows older than N days (`0` = all; negative → 400) |
| GET | `/api/core/messaging/queues` | Admin | Every queue in the vhost with `ready`/`unacked` depth, consumer count and an `isErrorQueue` flag (RabbitMQ Management API); broker unreachable → 503 |
| GET | `/api/core/messaging/dlq?queue=` | Admin | Non-destructive peek of one queue (typically an `_error` DLQ; held messages are requeued); missing `queue` → 400, unknown queue → 404 |
| POST | `/api/core/messaging/dlq/{id}/replay` | Admin | Re-publish the dead-lettered message (envelope `MessageId`) to its original consumer queue, preserving its properties; 404 when no `_error` queue holds it |
| POST | `/api/core/messaging/dlq/{id}/discard` | Admin | Drop the message from the dead-letter queues without replaying; 404 when not found |
| GET | `/api/users?search=&status=&role=&page=&pageSize=` | Admin | Paged accounts, newest first (`{ items, totalCount, page, pageSize }`); `search` matches email/first/last name; numeric `status` (0 Active, 1 PendingApproval, 2 Blocked) and `role` (0 Admin, 1 Manager, 2 WarehouseWorker) filters |
| GET | `/api/users/{id}` | Admin | Account details; 404 when the id does not exist |
| PATCH | `/api/users/{id}/activate` | Admin | Approve a pending account (`PendingApproval → Active`) |
| PATCH | `/api/users/{id}/block` | Admin | Block an active or pending account; blocking yourself → 400 |
| PATCH | `/api/users/{id}/unblock` | Admin | Restore a blocked account (`Blocked → Active`) |
| PATCH | `/api/users/{id}/role` | Admin | `{ role }`; changing your own role → 400 |
| PATCH | `/api/users/{id}/status` | Admin | `{ status }` — unified setter used by the admin table (`Active` activates or unblocks, `Blocked` blocks) |
| GET | `/api/finance/invoices` | Admin,Manager | List invoices (filters: status, from, to, page, pageSize) |
| GET | `/api/finance/invoices/{id}` | Admin,Manager | Invoice details |
| GET | `/api/finance/invoices/{id}/items` | Admin,Manager | Invoice line items |
| GET | `/api/finance/invoices/{id}/pdf` | Admin,Manager | Download the invoice as a PDF (QuestPDF, Ukrainian A4); 404 for an unknown invoice |
| PATCH | `/api/finance/invoices/{id}/status` | Admin,Manager | Change status (Issued → Paid \| Void); the response carries `paymentSyncPending: true` on a real transition — the order's payment status syncs asynchronously through `InvoicePaid`/`InvoiceVoided` integration events (ADR 0003), so the synchronous order update is never guaranteed; the sync runs only in `Dual`/`Broker` modes (InProcess journals the fact but does not deliver it). Sales applies the fact and republishes `PaymentStatusChangedIntegrationEvent` (a published fact — no consumer yet) |
| POST | `/api/finance/invoices/sync` | Admin,Manager | Generate missing invoices from Finance's own `CommittedOrders` projection (Stage 31 Крок 2 — no longer reads `sales."Orders"`) |
| GET | `/api/finance/transactions` | Admin,Manager | List financial transactions (filters: type, category, from, to, page, pageSize) |
| POST | `/api/finance/transactions` | Admin,Manager | Manual income/expense transaction |
| GET | `/api/finance/transactions/{id}` | Admin,Manager | Transaction details |
| GET | `/api/finance/summary` | Admin,Manager | Period summary: income, expenses, net profit, invoices issued/paid/unpaid |
| GET | `/api/finance/rates` | Admin,Manager | Currency rates list (currency, rate, effective date) |
| GET | `/api/finance/rates/{currencyCode}` | Admin,Manager | Rate for currency on date |
| POST | `/api/finance/rates/refresh` | Admin,Manager | Refresh rates from NBU |
| GET | `/api/purchasing/suppliers` | Admin,Manager | Suppliers (filters: `query`, `active`, `page`, `pageSize`); inactive rows are soft-deleted, never removed |
| GET | `/api/purchasing/suppliers/{id}` | Admin,Manager | Supplier details joined with the catalog (includes inactive price rows, active first) |
| POST | `/api/purchasing/suppliers` | Admin,Manager | Create supplier (`code` stored upper-case, unique case-insensitively; `currency` from the supported list) |
| PUT | `/api/purchasing/suppliers/{id}` | Admin,Manager | Update supplier terms; a currency change cascades to its price rows |
| DELETE | `/api/purchasing/suppliers/{id}` | Admin,Manager | Soft delete: `IsActive=false` (also deactivates price rows), history kept |
| GET | `/api/purchasing/suppliers/{id}/items` | Admin,Manager | Price list for the supplier (inactive rows included) |
| PUT | `/api/purchasing/suppliers/{id}/items/{itemId}` | Admin,Manager | Upsert a price row `{ unitCost, minOrderQuantity, leadTimeDays? }` (currency inherited) |
| DELETE | `/api/purchasing/suppliers/{id}/items/{itemId}` | Admin,Manager | Deactivate a price row |
| GET | `/api/purchasing/orders` | Admin,Manager | Purchase orders (filters: `status`, `supplierId`, `warehouseId`, `fromDate`, `toDate`, `page`, `pageSize`) |
| GET | `/api/purchasing/orders/{id}` | Admin,Manager | Order details with snapshotted line items and timestamps |
| POST | `/api/purchasing/orders` | Admin,Manager | Create a `Draft` order `{ supplierId, warehouseId, expectedDeliveryDate?, notes, items: [{ itemId, quantity, unitCost? }] }`; omitted `unitCost` uses the active price (400 when none) |
| PUT | `/api/purchasing/orders/{id}` | Admin,Manager | Update a `Draft` order (same payload; non-Draft → 409) |
| POST | `/api/purchasing/orders/{id}/order` | Admin,Manager | `Draft → Ordered` |
| POST | `/api/purchasing/orders/{id}/cancel` | Admin,Manager | `Draft`/`Ordered → Cancelled` (Received cannot be cancelled) |
| POST | `/api/purchasing/orders/{id}/receive` | Admin,Manager | `Ordered → Received`, then publishes `PurchaseOrderReceivedEvent` (Inventory posts Inbound movements; repeated calls are no-ops) |
| POST | `/api/purchasing/orders/{id}/repost` | Admin | Re-publish the receipt event for a `Received` order; the Inventory handler skips already-posted documents (`PO-{id}`) |
| GET | `/api/purchasing/reorder-rules` | Admin,Manager | Reorder rules (unpaged; filters: `active`, `warehouseId`, `supplierId`) |
| POST | `/api/purchasing/reorder-rules` | Admin,Manager | Create a rule `{ warehouseId, itemId, supplierId, minQuantity, targetQuantity, isActive }` (unique warehouse+item; `targetQuantity` must exceed `minQuantity`) |
| PUT | `/api/purchasing/reorder-rules/{id}` | Admin,Manager | Update a rule; `isActive: true` reactivates a soft-deleted rule |
| DELETE | `/api/purchasing/reorder-rules/{id}` | Admin,Manager | Deactivate a rule (row kept for the unique pair) |
| GET | `/api/purchasing/reorder/suggestions` | Admin,Manager | Per-rule evaluation: current stock, threshold, suggested quantity, price, and `skipReason` when it cannot be generated |
| POST | `/api/purchasing/reorder/generate` | Admin,Manager | Create `Draft` orders for every triggered rule, grouped by supplier+warehouse (idempotent while an order is open) |
| POST | `/api/delivery/shipments` | Admin,Manager | Create a ТТН for a Paid order `{ orderId, providerId, senderCity, recipientCity, recipientAddress, recipientName?, recipientPhone, weightKg, cost, comment? }`; one shipment per order (repeat → 409), carrier failure → 502, unknown order/provider → 404/400; after commit publishes the `ShipmentSynced` fact — the Sales side applies the tracking mirror (eventual consistency, Stage 31 Крок 4) |
| GET | `/api/delivery/shipments?orderId=&providerId=&status=&page=&pageSize=` | Admin,Manager | Paged shipments, newest first (`ShipmentStatus`: 0 Created, 1 InTransit, 2 Delivered, 3 Exception, 4 Cancelled) |
| GET | `/api/delivery/shipments/{id}` | Admin,Manager | Shipment details with the append-only tracking history; 404 unknown |
| POST | `/api/delivery/shipments/{id}/sync` | Admin,Manager | Poll the carrier, append a tracking row and publish the `ShipmentSynced` mirror fact; on Delivered publishes `ShipmentDelivered` — Sales applies the `Shipped` transition (publish failures never fail the sync, best-effort; Stage 31 Крок 4) |
| POST | `/api/delivery/sync-all` | Admin,Manager | Sweep every shipment still waiting for a carrier answer → `{ syncedCount }`; per-shipment failures are skipped |
| GET | `/api/delivery/providers` | Admin,Manager | Carrier registry (id, code, name, apiUrl, isActive, hasApiKey — keys never exposed) |
| GET | `/api/fiscal/receipts?orderId=&provider=&status=&page=&pageSize=` | Admin | Paged ПРРО receipts (`FiscalReceiptStatus`: 0 Sent, 1 Failed, 2 Acknowledged; `FiscalProvider`: 0 Checkbox, 1 Вчасно.Каса) |
| GET | `/api/fiscal/receipts/{id}` | Admin | Receipt details; 404 unknown |
| POST | `/api/fiscal/receipts/{id}/reissue` | Admin | Retry a `Failed` receipt through its recorded provider; a repeated provider refusal answers 200 with the refreshed `Failed` row, reissuing `Sent`/`Acknowledged` → 400 |
| GET | `/api/crm/customers` | any authenticated | Customer search (`query`, `status`, `tier`, `rfmSegment`, `sortBy`=`name\|ltv\|lastOrder\|created`, `desc`, paging) — open to every authenticated user for the Sales picker |
| GET | `/api/crm/customers/{id}` | any authenticated | Customer card: metrics, RFM, loyalty balance/tier |
| POST | `/api/crm/customers` | Admin,Manager | Create a customer (phone normalized to `+380XXXXXXXXX`, email lower-cased; duplicate phone/email → 409); creates the Bronze loyalty account |
| PUT | `/api/crm/customers/{id}` | Admin,Manager | Update contact data (same duplicate guard) |
| PATCH | `/api/crm/customers/{id}/status` | Admin,Manager | `Active`/`Inactive`/`Blocked`; blocked/inactive customers cannot order, history is kept |
| GET | `/api/crm/customers/{id}/interactions` | any authenticated | Interaction timeline, newest first |
| POST | `/api/crm/customers/{id}/interactions` | Admin,Manager | Append an interaction (author taken from the JWT; future dates rejected) |
| GET | `/api/crm/customers/{id}/loyalty` | any authenticated | Loyalty account + append-only ledger (newest first) |
| POST | `/api/crm/customers/{id}/quote` | any authenticated | `{ subtotal, redeemPoints }` → discount + points breakdown; **read-only** live preview for the order form |
| POST | `/api/crm/customers/{id}/points/adjust` | Admin | `{ points, reason }` (signed) → new balance + ledger row; a debit below zero is 400 |
| POST | `/api/crm/customers/recalculate-metrics` | Admin | Recompute LTV/RFM/tier for every customer; returns `{ customersUpdated }` |
| POST | `/api/crm/customers/{id}/recalculate-metrics` | Admin | Recompute one customer's metrics; 204, or 404 for an unknown id |
| POST | `/api/crm/customers/reconcile` | Admin | Repair `crm."CustomerOrders"` by replaying the Stage 23 journal (no `sales."Orders"` read since Stage 31 Крок 4), recompute metrics, report ledger discrepancies without rewriting them |
| GET | `/api/crm/discount-rules` | Admin,Manager | All discount rules, highest priority first |
| POST | `/api/crm/discount-rules` | Admin | Create a rule (`Percent`/`Fixed`, optional tier/segment/min amount/validity window, priority) |
| PUT | `/api/crm/discount-rules/{id}` | Admin | Update a rule (including reactivation) |
| DELETE | `/api/crm/discount-rules/{id}` | Admin | Soft delete (`IsActive=false`); orders keep their snapshotted rule |
| GET | `/api/crm/loyalty/tiers` | any authenticated | Tier catalog: key, Ukrainian name, LTV threshold, base discount |
| GET | `/api/profile/me` | any authenticated | Current user profile (`email`, `firstName`, `lastName`, numeric `role`, `createdAt`) |
| PUT | `/api/profile/update-info` | any authenticated | `{ firstName, lastName, email, currentPassword? }` → updated profile; names are required; `currentPassword` is required only when the email changes (verified before the uniqueness check) |
| POST | `/api/profile/change-password` | any authenticated | `{ currentPassword, newPassword, confirmNewPassword }` → 200; validation error with `CurrentPassword` key when the old password is wrong; new password ≥ 8 chars with a digit and a special character |

Typical smoke flow in Swagger: `register` → activate the `PendingApproval` account in the database → `login` (copy token) → Authorize → `POST /api/warehouses` → `POST /api/stocks/adjust` → `GET /api/stocks/{warehouseId}` → `POST /api/orders` → `GET /api/orders`. `scripts/seed-test-items.sql` can seed test catalog items. For purchasing, continue with `POST /api/purchasing/suppliers` → `PUT /api/purchasing/suppliers/{id}/items/{itemId}` → `POST /api/purchasing/orders` → `.../order` → `.../receive` → `GET /api/stocks/movements`. For CRM, continue with `POST /api/crm/customers` → `POST /api/crm/customers/{id}/quote` → `POST /api/orders` with `customerId`/`redeemPoints` → `GET /api/orders?customerId=` → `POST /api/crm/customers/{id}/points/adjust` (Admin) → `POST /api/crm/discount-rules` (Admin). For the read side, finish with `GET /api/analytics/summary` → `GET /api/analytics/sales-dynamics?groupBy=month` → `GET /api/analytics/orders-by-warehouse` → `GET /api/analytics/read-models/status` (Admin) → `POST /api/analytics/read-models/reconcile` (Admin) if `IsHealthy` is false. For the Admin UI, approve a pending account with `PATCH /api/users/{id}/activate`, browse `GET /api/users?status=1&page=1&pageSize=20`, then open `/admin/users` and `/admin/outbox` (`POST /api/core/outbox/process-now` runs a publish cycle immediately). For file generation, finish with `GET /api/finance/invoices/{id}/pdf` (Admin) and `GET /api/stocks/movements/export?format=xlsx`. For delivery and fiscalization, continue with `PATCH /api/orders/{id}/status` (→ Paid) → `POST /api/delivery/shipments` → `POST /api/delivery/shipments/{id}/sync` → `GET /api/delivery/shipments/{id}` (Admin/Manager), and check the auto-issued receipt with `GET /api/fiscal/receipts` → `POST /api/fiscal/receipts/{id}/reissue` for a `Failed` one (Admin).

## Configuration Notes

- Backend ports: gateway (`ERP.Gateway/Properties/launchSettings.json`) http `5001`, https `7001`; monolith (`ERP.API/Properties/launchSettings.json`) http `5100` (https profile also `https://localhost:7100`); extracted Inventory service (`ERP.Services.Inventory/Properties/launchSettings.json`) `5101` (Stage 32 Крок 2). Frontend `ApiService` targets the gateway (`https://localhost:7001/api`). Compose (Stage 32 Крок 5 cutover): `erp_gateway` published on `127.0.0.1:5010` (public entry), `erp_api` internal-only, `erp_inventory` published on `127.0.0.1:5101` for direct probing — the host-dev Inventory run on `5101` and the compose container cannot run at the same time.
- Extracted Inventory service (Stage 32 Крок 2): shares the `ERP.API` user-secrets store (`JwtSettings:Secret` ≥ 32 bytes, `DatabaseSettings:Password` — fail-fast at startup), needs `ConnectionStrings:Inventory`, `Catalog:BaseUrl` (the monolith, for item names/codes) and the integration bus — `Messaging:Mode` ≠ `InProcess` + `RabbitMq:Enabled` (startup throw otherwise; `RabbitMq:ServiceName=erp-inventory` keeps its queues distinct from the monolith's `erp-api`). Since Stage 32 Крок 3 the monolith and the service share the dedicated `erp_inventory` database (`ConnectionStrings:Inventory`, fail-fast in `DbContextExtension`); the old `modulo_erp_db.inventory` schema stays until Stage 33/38 (rollback safety) and must stop receiving writes.
- DI is organized via extension methods (`ConfigureDbContext`, `ConfigureSwagger`, `ConfigureIdentity`, `ConfigureInventory`, `ConfigureSales`, `ConfigureCatalog`, `ConfigureAnalytics`, `ConfigureFinance`, `ConfigureDelivery`, `ConfigurePurchasing`, `ConfigureCrm`, `ConfigureMediatR`) + global `ExceptionHandlingMiddleware` (maps `InsufficientStockException` → 409, `InvalidOrderStatusTransitionException` → 409, `DuplicateResourceException` → 409, `OperationInProgressException` → 409, `DeliveryApiException` → 502, `KeyNotFoundException` → 404, `InvalidOperationException` → 400).
- Analytics read side (Stage 22): `Analytics:ProjectionMode` is `Background` (bounded queue + `ReadModelProjectionWorker` + `MovementPollSeconds` journal sweep) or `Inline` (project on the request path; used by tests). `Analytics:AutoBackfill` rebuilds uninitialized projections at startup and is `false` by default. `Analytics:RebuildBatchSize` (500) pages rebuilds. A rebuild holds a singleton gate and returns 409 while another is running.
- Purchasing event flow: `PurchaseOrderReceivedEvent` is published **after** the receipt commits, so an Inventory failure is logged, not returned — `POST /api/purchasing/orders/{id}/repost` (Admin) is the repair path, and `StockMovement.Reference = "PO-{id}"` plus a filtered unique index `(Reference, ItemId)` keep reposts idempotent. The background auto-reorder worker is registered but no-ops unless `Purchasing:AutoReorderEnabled` is `true`.
- CRM event flow: `OrderCreatedEvent` is consumed by Inventory inside the Sales transaction (stock); CRM listens to the **post-commit** `OrderCommittedEvent` (project the order, reserve the quoted points, earn `floor(total/100) × PointsPerHundred`, recompute LTV/RFM/tier) and `OrderStatusChangedCommittedEvent` (`→ Paid/Shipped` stamps revenue and earns once, `→ Cancelled` restores/reverses points). Handler failures are logged, never returned to Sales; `POST /api/crm/customers/reconcile` repairs the projection by replaying the Stage 23 journal (Stage 31 Крок 4 — no `sales."Orders"` read), and `CrmMetricsBackgroundService` refreshes ageing RFM segments every `Crm:SegmentRefreshHours` (24) when `Crm:SegmentRefreshEnabled` is `true` (the tests keep it off). The quote endpoint (`POST /api/crm/customers/{id}/quote`) is read-only: it clamps points to `min(balance, 20 % of subtotal, subtotal − discount)` and writes nothing.
- Carrier/ПРРО integrations (Stage 28): `Delivery:<Carrier>:BaseUrl/ApiKey/TimeoutSeconds` (Carrier = `NovaPoshta`/`Ukrposhta`) and `Fiscal:<Provider>:BaseUrl/ApiKey/TimeoutSeconds` + `Fiscal:ActiveProvider` (`Checkbox`/`VchasnoCasa`) come from configuration — set the keys with `dotnet user-secrets`, never commit them; `appsettings.json` ships empty placeholders. The provider rows in the DB may override `ApiUrl`/`ApiKey` per carrier, but configuration is the source of truth. Carrier failures map to `DeliveryApiException` → 502; `FiscalApiException` stays internal (the receipt becomes a `Failed` row). Tests run against loopback `HttpListener` stubs, so no real carrier/ПРРО call is ever made. For a manual run without real keys, `scripts/e2e-stub-server.mjs` stands in for both APIs — see step 2 above.
- Tailwind v4: no `tailwind.config.js`; detection is automatic, styles via `@import "tailwindcss"` in `src/styles.css` and `@tailwindcss/postcss` in `.postcssrc.json`.
- DateTimes crossing the API boundary must be UTC (`timestamptz`): backend normalizes with `EnsureUtc`, frontend sends UTC ISO with `Z` (Npgsql rejects `Unspecified`-kind values with HTTP 500).
- New migrations must be applied to the dev database manually (`dotnet ef database update ...`); `AnalyticsDbContext` runs last, after every source schema. Integration tests migrate their own throwaway container, so they will **not** catch a missing dev-DB migration (symptom: HTTP 500 `42703: column ... does not exist`).
- Test env quirks: stop a stale `ERP.API` process before `dotnet test` (it locks DLLs and breaks the build); stale 401s or stale lazy chunks are fixed by backend restart + hard refresh. Integration tests share one Testcontainers PostgreSQL container — isolate rows by unique prefixes and assert on deltas; `TestFixture` sets `Analytics:ProjectionMode=Inline` so a GET after a POST sees the projection.
- Frontend conventions: OnPush + signals + `inject()`, `ApiService` over raw `HttpClient`, camelCase TS mirroring C# DTOs, Ukrainian UI/messages, `withComponentInputBinding()`, specs colocated with new files.

## Adding a new module (developer guide)

Example: adding `ERP.Modules.Crm` for customers and loyalty (Stage 21 in `Docs/Stages`).

### Backend

1. **Scaffold the project** (same packages as the other modules: EF Core 10.0.12, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3, MediatR 14.2.0):
   ```bash
   dotnet new classlib -o ERP.Modules.Crm
   dotnet sln add ERP.Modules.Crm/ERP.Modules.Crm.csproj
   dotnet add ERP.Modules.Crm/ERP.Modules.Crm.csproj reference ERP.Core/ERP.Core.csproj
   ```
2. **DbContext + entities.** Create `CrmDbContext : DbContext` with `HasDefaultSchema("crm")`, entities + Fluent API configurations (length limits, unique indexes, `numeric(10,2)` for money — mirror `OrderConfiguration`). Keep **PascalCase quoted identifiers** (`crm."Customers"`), like the other schemas. Cross-module references stay **logical** (plain `ItemId`/`OrderId` ints, no FK constraints) — modules communicate via events, not joins.
3. **Register the context** in `ERP.API/Extensions/DbContextExtension.cs` (same connection-string + `DatabaseSettings:Password` pattern) and add a `CrmExtension.ConfigureCrm()` for services, called from `Program.cs`.
4. **Migrate** (per-module migrations, same as Core/Inventory/Sales/Finance/Purchasing):
   ```bash
   dotnet ef migrations add InitialCrm --context CrmDbContext --project ERP.Modules.Crm --startup-project ERP.API --output-dir Data/Migrations
   dotnet ef database update --context CrmDbContext --project ERP.Modules.Crm --startup-project ERP.API
   ```
5. **Subscribe to existing events.** To accrue loyalty points on every committed sale, add `EventHandlers/CustomerLoyaltyHandler.cs` implementing `INotificationHandler<OrderCommittedEvent>` (MediatR) — post-commit events are the right hook for side effects that must not roll the sale back. Add an `AssemblyMarker` class in the project root and include its assembly in `ConfigureMediatR()` — the handler is discovered automatically, no Sales code changes. To publish your own events, add an immutable record in `ERP.Core/Events` and `Publish` it inside your transaction (handler failure rolls the publisher back, same as Sales) or after commit if the side effect is best-effort (same as Finance/Purchasing). Every event is audit-logged automatically (`[Audit]` lines, Stage 12.1).
6. **Controller + validation.** Add e.g. `CustomersController` (`[Authorize(Roles = "Admin,Manager")]`), FluentValidation validators registered via `AddValidatorsFromAssemblyContaining`, domain errors as exceptions mapped in `ExceptionHandlingMiddleware` (add a `switch` arm if you introduce a new exception type — see `InsufficientStockException` → 409).
7. **Test.** Add HTTP-level tests in `ERP.IntegrationTests` (same collection shares the throwaway PostgreSQL container): seed → act → assert rows, with a unique `CUS-{tag}` prefix. Run `dotnet test ERP.IntegrationTests`.

### Frontend

1. **Scaffold** (flat naming, standalone):
   ```bash
   cd erp-frontend
   npx ng g c features/crm/pages/customer-list --standalone
   npx ng g s features/crm/services/crm
   ```
2. **Models + service.** `features/crm/models/crm.models.ts` mirroring the backend DTOs (camelCase, numeric enums — check for `JsonStringEnumConverter` first). Service via `inject(ApiService)`, never raw `HttpClient`.
3. **Lazy route.** `features/crm/crm.routes.ts` with Ukrainian `title`s, wired in `app.routes.ts` under the `authGuard`ed `AppLayout` via `loadChildren`. Confirm the lazy chunk appears in `npx ng build` output.
4. **Menu.** Add the link + emoji in `layout/sidebar/sidebar.html` (see `💰 Продажі`).
5. **Forms.** Typed `FormBuilder` forms, `UiInput`/`UiButton`, `FormArray` rows tracked by `$index` (never by object identity — see the 11.x NG0956 fix). Unhandled errors surface as toasts automatically via `GlobalErrorHandler`; add inline `saveError`/`loadError` signals for expected failures.
6. **Test.** Colocated `*.spec.ts` stubs (services stubbed with `of(...)`), `npx ng test` stays green.

## Roadmap (not implemented yet)

- **Microservices migration (Stage 30–38):** see `Docs/Stages/Microservices-Migration-Roadmap.md` — RabbitMQ + MassTransit, database-per-service, API gateway, order saga, Docker Compose, Kubernetes, observability/security, cutover and monolith decommissioning
- Extension ideas (CRM, HR, additional Finance features) — `Docs/Як можна розширити цей проєкт надалі.txt`

## Docs

- `Docs/ERP_Development_Plan.md` — high-level 12-stage plan (Ukrainian)
- `Docs/Stages/` — detailed per-stage checklists (Stages 1–31 implemented, Stages 32–38 microservices migration; Stage 23 is the transactional Outbox, so Stage 22 does not promise guaranteed delivery)
- `Docs/Architecture/Context-Map.md` — context map: contexts, schemas, published/consumed events, contract status, coupling-debt closure (Stage 31)
- `Docs/Architecture/Api-Route-Ownership.md` — «route → future service» map, API versioning rules and the fixed error-code contract (Stage 31 Крок 6)
- `Docs/ADR/` — architecture decision records: 0001 RabbitMQ + MassTransit, 0002 database per service, 0003 order payment-status eventual consistency, 0004 contract versioning
- `Docs/Stages/Microservices-Migration-Roadmap.md` — index and strategy for the Stage 30–38 migration
- `Docs/Як можна розширити цей проєкт надалі.txt` — future extension ideas
