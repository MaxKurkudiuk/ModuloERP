# Architecture

ModuloERP is a modular-monolith ERP: a .NET 10/ASP.NET Core API backed by PostgreSQL 17,
with an Angular 21 SPA. Business capabilities are split into module class libraries that
share a small kernel but own their data, while a thin shared API host exposes them.

This document is generated from the GitNexus knowledge graph for **ModuloERP** (indexed
at commit `680842d`, 2026-11-16): 435 files, 3,672 symbols, 7,007 relationships, and 155
execution flows. Graph traces are supplemented with source inspection where static
analysis stops at an interface or a MediatR publication boundary.

## System at a glance

```text
Angular SPA (erp-frontend)
        │  HTTPS/JSON + Bearer JWT
        ▼
ERP.API  ── controllers, validation, auth, error mapping, DI composition
        │
        ├── ERP.Core           shared kernel: users, catalog, JWT, events, exceptions
        ├── ERP.Modules.Inventory   warehouses, stock, stock-movement journal
        ├── ERP.Modules.Sales       orders, prices, order lifecycle
        ├── ERP.Modules.Finance     invoices, transactions, NBU currency rates
        └── ERP.Modules.Analytics   read-only KPIs over the other contexts
        │
        ▼
PostgreSQL 17 — one database, four module schemas
```

## Functional areas

GitNexus reports 17 Leiden clusters. They mostly separate implementation layers and
individual Angular pages (`Services`, `Controllers`, `DTOs`, `Order-list`,
`Stock-management`, `Invoice-list`, `Transactions`, etc.), so the module/project
boundaries below are the reliable architectural unit.

| Area | Location | Owns / responsibility |
|---|---|---|
| API host | `ERP.API/` | HTTP endpoints, JWT authentication/authorization, FluentValidation dispatch, exception-to-HTTP mapping, DI composition, Swagger |
| Shared kernel | `ERP.Core/` | `CoreDbContext` (`core` schema: `Users`, catalog `Items`), JWT token service, shared MediatR events and behaviors, shared DTOs/exceptions |
| Inventory | `ERP.Modules.Inventory/` | `inventory` schema: `Warehouses`, `Stocks`, append-only `StockMovements`; stock adjustment/transfer; reacts to order events |
| Sales | `ERP.Modules.Sales/` | `sales` schema: `Orders`, `OrderItems`; order creation, status/payment transitions, cancellation compensation; publishes order events |
| Finance | `ERP.Modules.Finance/` | `finance` schema: `Invoices`, `InvoiceItems`, `FinancialTransactions`, `CurrencyRates`; invoice sync, payment-status propagation, NBU rates, profit summary |
| Analytics | `ERP.Modules.Analytics/` | No DbContext of its own; read-only cross-context KPIs and low-stock queries |
| Frontend | `erp-frontend/` | Angular 21 standalone SPA; lazy feature routes, auth/guest guards, JWT interceptor, global error/toast handling |
| Test harness | `ERP.IntegrationTests/` | HTTP-level tests through `WebApplicationFactory<Program>` and a shared Testcontainers PostgreSQL database |

### Project dependencies

```text
ERP.API       → ERP.Core, Inventory, Sales, Finance, Analytics
Finance       → ERP.Core, Sales
Analytics     → ERP.Core, Inventory, Sales
Inventory     → ERP.Core
Sales         → ERP.Core
```

`Finance` and `Analytics` are the intentional exceptions to event-only coupling:
`InvoiceService` reads Sales to sync invoices and calls `ISalesService` to update
`Order.PaymentStatus`; `AnalyticsService` reads Core/Inventory/Sales contexts directly.
Both are deliberately narrow cross-context integrations, not a license for arbitrary
joins.

## Data ownership

- One PostgreSQL database, four schemas: `core`, `inventory`, `sales`, `finance`.
- Inventory, Sales, Finance, and Core each own a `DbContext`, entity configurations, and
  migrations; Analytics intentionally has none.
- Cross-schema references (`ItemId`, `OrderId`, `InvoiceId`, …) are plain integers, not
  foreign keys. Referential integrity across modules is application-level.
- PostgreSQL identifiers are PascalCase and quoted (`core."Users"`); Npgsql folds
  unquoted identifiers to lowercase.
- Timestamps crossing the API are UTC (`timestamptz`); Npgsql rejects
  `DateTimeKind.Unspecified`.

## Key execution flows

The knowledge graph’s process list is dominated by Angular state transitions
(`OnTypeChange`, `NextPage`, filter handlers). The five flows below were selected for
business importance, with their graph traces and the event fan-out that static analysis
does not follow.

### 1. Create an order

**Graph trace:** `CreateOrder` (`OrdersController`) → `CreateOrderAsync` (`SalesService`)
→ `OrderCreatedEvent`.

1. `OrdersController.CreateOrder` validates `CreateOrderDto` and reads the user id from
   the JWT.
2. `SalesService.CreateOrderAsync` opens a Sales transaction, loads prices from
   `core.Items`, and snapshots each price into `OrderItem.PriceAtSale`.
3. It saves the order and publishes `OrderCreatedEvent` **inside** the transaction.
4. Inventory’s `OrderCreatedEventHandler` checks stock for the warehouse, decrements it,
   and appends an Outbound `StockMovement`. Insufficient stock throws
   `InsufficientStockException` → HTTP 409, and the Sales transaction rolls back.
5. After commit, Sales publishes `OrderCommittedEvent`; Finance’s
   `OrderCommittedEventHandler` creates one invoice per order (idempotent). A failure is
   logged, not surfaced; missing invoices are recoverable with
   `POST /api/finance/invoices/sync`.

### 2. Adjust stock

**Graph trace:** `AdjustStock` (`StocksController`) → `AdjustStockAsync`
(`InventoryService`) → `StockMovement`.

1. The controller accepts `{ warehouseId, itemId, quantity }`.
2. `InventoryService.AdjustStockAsync` creates or updates the matching `Stock` row.
3. It appends an `Inbound`/`Outbound` `StockMovement` in the same `SaveChanges`, so the
   quantity and journal cannot diverge.
4. The resulting `StockDto` is returned. Stock transfer moves both stock legs in one
   transaction and appends a single `Transfer` journal row.

### 3. Mark an invoice paid/void

**Graph trace (6 steps):** `UpdateInvoiceStatus` (`InvoicesController`) →
`UpdateInvoiceStatusAsync` (`InvoiceService`) → `UpdateOrderPaymentStatusAsync`
(`SalesService`) → `GetOrderAsync` → `ToDetailsAsync` → `OrderDetailsDto`.

1. Finance validates the transition (`Issued → Paid | Void`).
2. It updates `Invoice.Status` (and `PaidAt` when paid).
3. It propagates the result into Sales: paid → `Order.PaymentStatus = Paid`; void →
   `Unpaid`.
4. Marking an invoice paid also writes an `Income`/`Sales` `FinancialTransaction` with a
   deterministic `SourceKey` (`invoice:{id}:income`), preventing duplicate accrual.
5. The refreshed `InvoiceDto` is returned. This is the clearest Finance → Sales write
   path in the system.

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
   activates them.
3. `JwtTokenService` issues an HMAC-SHA256 token with `sub`, email, display name, and
   role claims.
4. The SPA stores the token and attaches it through `authInterceptor`; `authGuard` and
   `guestGuard` control route access.

Related graph-visible flows: `UpdateStatus` (`OrdersController`) →
`UpdateOrderStatusAsync` → `GetOrderAsync` → `ToDetailsAsync` → `OrderDetailsDto` covers
the order lifecycle; `GetSummary → AnalyticsSummaryDto` and
`GetLowStock → LowStockItemDto` cover the read-only dashboard. Cancelling a paid order
restores stock inside the Sales transaction and publishes the post-commit cancellation
event for Finance; Finance does **not** auto-void the invoice.

## Architecture diagram

```mermaid
flowchart TB
  subgraph Browser["Angular 21 SPA — erp-frontend"]
    UI["Lazy feature pages<br/>auth · dashboard · inventory · sales · catalog · movements · finance · profile"]
    API_SVC["ApiService + authInterceptor<br/>Bearer JWT"]
    UI --> API_SVC
  end

  subgraph Host["ERP.API — .NET 10 host"]
    MW["ExceptionHandlingMiddleware<br/>domain exception to HTTP status"]
    CTRL["Controllers<br/>Auth · Warehouses · Stocks · Orders · Items · Analytics · Finance · Profile"]
    MED["MediatR<br/>integration events + audit behavior"]
    MW --> CTRL
    CTRL --> MED
  end

  subgraph Core["ERP.Core — shared kernel"]
    CORE_DB[("CoreDbContext<br/>core schema<br/>Users · Items")]
    JWT["JWT token service"]
  end

  subgraph Inventory["ERP.Modules.Inventory"]
    INV_SVC["InventoryService<br/>warehouses · stocks · transfers · journal"]
    INV_H["Order event handlers<br/>decrement / restore stock"]
    INV_DB[("InventoryDbContext<br/>inventory schema<br/>Warehouses · Stocks · StockMovements")]
    INV_SVC --> INV_DB
    INV_H --> INV_DB
  end

  subgraph Sales["ERP.Modules.Sales"]
    SALES_SVC["SalesService<br/>orders · status transitions · cancellation"]
    SALES_DB[("SalesDbContext<br/>sales schema<br/>Orders · OrderItems")]
    SALES_SVC --> SALES_DB
  end

  subgraph Finance["ERP.Modules.Finance"]
    FIN_SVC["InvoiceService<br/>invoices · transactions · summaries"]
    FIN_H["Order committed handlers<br/>create invoice / observe cancellation"]
    RATE["CurrencyRateService<br/>+ NbuRateService"]
    FIN_DB[("FinanceDbContext<br/>finance schema<br/>Invoices · InvoiceItems<br/>FinancialTransactions · CurrencyRates")]
    FIN_SVC --> FIN_DB
    FIN_H --> FIN_DB
    RATE --> FIN_DB
  end

  subgraph Analytics["ERP.Modules.Analytics"]
    AN_SVC["AnalyticsService<br/>read-only KPIs + low stock"]
  end

  subgraph Data["PostgreSQL 17"]
    PG[("modulo_erp_db<br/>one database · four module schemas")]
  end

  NBU["NBU public API<br/>currency rates"]

  API_SVC -->|"HTTPS JSON"| MW
  CTRL -->|"DI interfaces"| INV_SVC
  CTRL --> SALES_SVC
  CTRL --> FIN_SVC
  CTRL --> AN_SVC
  CTRL --> JWT
  CTRL -.->|"users, catalog"| CORE_DB

  SALES_SVC -.->|"read catalog prices"| CORE_DB
  SALES_SVC -->|"OrderCreatedEvent / OrderCancelledEvent<br/>inside transaction"| MED
  SALES_SVC -->|"OrderCommittedEvent / OrderCancelledCommittedEvent<br/>after commit"| MED
  MED --> INV_H
  MED --> FIN_H

  INV_SVC -.->|"catalog joins<br/>logical ItemId"| CORE_DB
  FIN_SVC -->|"ISalesService<br/>payment status"| SALES_SVC
  FIN_SVC -.->|"invoice sync read"| SALES_DB
  AN_SVC -.->|"read-only"| CORE_DB
  AN_SVC -.->|"read-only"| INV_DB
  AN_SVC -.->|"read-only"| SALES_DB
  RATE -->|"HTTP"| NBU

  CORE_DB --> PG
  INV_DB --> PG
  SALES_DB --> PG
  FIN_DB --> PG
```

## Cross-cutting concerns

### Authentication and authorization

- JWT Bearer authentication is configured in `ERP.API/Extensions/IdentityExtension.cs`;
  the token is issued by `ERP.Core/Services/JwtTokenService`.
- Role checks use `[Authorize(Roles = "Admin,Manager")]` on controllers/actions; the SPA
  mirrors route protection with `authGuard`/`guestGuard`.
- Registration creates a `PendingApproval` user and does not return a token. Login is
  blocked with 403 until the account is activated.
- There is no global `JsonStringEnumConverter`; registration uses numeric roles
  (`0` Admin, `1` Manager, `2` WarehouseWorker). Check the DTO before mirroring enum
  shapes in TypeScript.

### Validation and error handling

- FluentValidation validators are registered per module and invoked by controllers;
  failures become `ValidationProblem` responses.
- Domain exceptions cross a single middleware boundary
  (`ERP.API/Middleware/ExceptionHandlingMiddleware.cs`):
  `InsufficientStockException` and `InvalidOrderStatusTransitionException` → 409,
  `KeyNotFoundException` → 404, `InvalidOperationException` → 400, otherwise 500.
- New exception types need a switch arm in that middleware; otherwise they degrade to
  the generic 500 response.

### Events and transaction boundaries

- `OrderCreatedEvent` and `OrderCancelledEvent` are published **inside** the Sales
  transaction. Inventory handlers mutate stock and the journal in the same logical
  operation; a handler failure rolls the Sales change back.
- `OrderCommittedEvent` and `OrderCancelledCommittedEvent` are published **after**
  commit for Finance. Finance failures are logged and do not fail the order; invoice
  generation can be retried with the sync endpoint.
- MediatR notification handlers are discovered only from assemblies registered in
  `ERP.API/Extensions/MediatRExtension.cs`. A new module needs an `AssemblyMarker` and
  registration there.
- Audit behavior is provided by `LoggingBehavior<,>` plus
  `AuditNotificationPublisher` in `ERP.Core/Behaviors`.

### Frontend composition

- Standalone Angular components, `OnPush`, signals, `inject()`, Ukrainian UI text.
- All HTTP goes through `ApiService`; `authInterceptor` attaches the bearer token.
- Feature routes are lazy-loaded under the `authGuard`ed `AppLayout`.
- Expected errors are rendered inline; unhandled errors flow through
  `GlobalErrorHandler` and the toast service.
- UI/design-system and HTML-`id` rules are documented in `erp-frontend/AGENTS.md`.

## Development constraints

- The solution file is `ModuloERP.slnx`, not a `.sln`.
- Migrations are per DbContext and must be applied manually to the dev database. The
  integration-test container migrates itself, so a missing dev migration is not caught
  by tests (symptom: HTTP 500 `42703: column ... does not exist`).
- The SPA hard-codes `https://localhost:7001/api`, and CORS allows only
  `http://localhost:4200`; run the backend’s `https` launch profile.
- Integration tests share one PostgreSQL container and one API factory. Isolate rows by
  unique email/prefix and assert deltas rather than absolute counts.

## Graph notes

- The index’s process list contains 155 flows, but many are Angular filter/pagination
  traces. The five flows above are the business-critical subset; step counts come from
  the graph, while MediatR handler behavior was confirmed in source because static
  process tracing stops at `IPublisher.Publish`.
- `ERP.Modules.Analytics` has no process entry points of its own beyond
  `GetSummary`/`GetLowStock`; it is intentionally a read-only consumer of the other
  contexts.
- For the current index, GitNexus’s full-text search extension is unavailable on this
  Windows host; the resource documents and Cypher/context tools remain usable.
