# Context Map — ModuloERP

**Status:** Stage 32 Крок 5 + final docs block (2026-12-31). Living document —
update after each decoupling step (Крок 2–5) and as the Stage 32 service split
progresses.
**Related:** `Docs/ADR/0001-rabbitmq-masstransit.md`, `0002-database-per-service.md`,
`0003-eventual-consistency-payment-status.md`, `0004-contracts-versioning.md`,
`0005-yarp-gateway.md`, `0006-inventory-extraction.md`,
`Docs/Stages/Stage 31_Service-Boundaries-Decoupling-Plan.md`,
`Docs/Stages/Stage 32_Api-Gateway-Inventory-Extraction-Plan.md`, `ARCHITECTURE.md`.

Purpose: one context = one data owner; every cross-context interaction goes
through contracts + the event bus (or, after Stage 32/34, a read contract over
HTTP). This map is the baseline the Stage 31 decoupling steps work against and
the guard the Крок 5 architecture tests enforce.

---

## Contexts

| Context | Schema | Responsibility | Owned tables | Published events | Consumed events |
|---|---|---|---|---|---|
| **Core / Identity** | `core` | Users, JWT auth/roles, product catalog (exposed via the `ICatalogReader` read contract — in-process `CoreCatalogReader` since Stage 31 Крок 4), shared kernel (outbox journal, `IEventPublisher`, legacy MediatR events) | `Users`, `Items`, `OutboxMessages` | `ItemChanged` | — |
| **Inventory** | `inventory` | Warehouses, stock levels, stock movements (receipt, write-off, return); post-commit stock-fact cascade (Stage 31 Крок 3); since Stage 32 the context also owns the inventory HTTP surface and its read queries (`ERP.Services.Inventory`, ADR 0006) | `Warehouses`, `Stocks`, `StockMovements` | `WarehouseChanged`, `StockLevelChanged`, `StockMovementRecorded` | `OrderCommitted`, `OrderCancelled`, `PurchaseOrderReceived` (+ legacy in-tx `OrderCreatedEvent` via MediatR until Stage 33) |
| **Sales** | `sales` | Customer orders, order lines, order lifecycle, payment status | `Orders`, `OrderItems` | `OrderCommitted`, `OrderSubmitted`, `OrderCancelled`, `OrderStatusChanged`, `PaymentStatusChanged` (published since Крок 2 — no consumer yet) | `InvoicePaid`, `InvoiceVoided` (apply `Order.PaymentStatus` via `UpdateOrderPaymentStatusAsync`; Крок 2, ADR 0003); `ShipmentSynced`, `ShipmentDelivered` (order delivery mirror + `Shipped` transition; Крок 4 — bus consumers + bridge handlers) |
| **Finance** | `finance` | Invoices, financial transactions, currency rates, fiscal receipts (ПРРО), committed-order projection | `Invoices`, `InvoiceItems`, `FinancialTransactions`, `CurrencyRates`, `FiscalReceipts`, `CommittedOrders`, `CommittedOrderLines` (projection, Finance-owned) | `InvoicePaid`, `InvoiceVoided` (Крок 2) | `OrderCommitted` (invoice creation + committed-order projection, idempotent per order), `OrderStatusChanged` (fiscal receipt on `Paid`) |
| **Analytics** | `analytics` | Read-only KPI projections — payload-only, journal-driven (Stage 31 Крок 3: no foreign DbContexts; references ERP.Core + ERP.Contracts only) | `ItemReadModels`, `WarehouseReadModels`, `StockLevelReadModels`, `StockMovementReadModels`, `OrderReadModels`, `ProjectionCheckpoints` | — | `ItemChanged`, `WarehouseChanged`, `StockLevelChanged`, `StockMovementRecorded`, `OrderCommitted`, `OrderCancelled`, `OrderStatusChanged` |
| **Purchasing** | `purchasing` | Suppliers, supplier items, purchase orders, reorder rules | `Suppliers`, `SupplierItems`, `PurchaseOrders`, `PurchaseOrderItems`, `ReorderRules` | `PurchaseOrderReceived` | — |
| **CRM** | `crm` | Customers, interactions, customer-order projections, loyalty, discount rules; journal-driven reconcile (Крок 4 — no Sales reference; own `CustomerOrderStatus` enum) | `Customers`, `CustomerInteractions`, `CustomerOrders`, `LoyaltyAccounts`, `LoyaltyTransactions`, `DiscountRules` | — (`CustomerRegistered` dormant) | `OrderCommitted`, `OrderStatusChanged` (reconcile replays the same facts from the Stage 23 journal via `IIntegrationEventJournal`, Крок 4) |
| **Delivery** | `delivery` | Delivery providers, shipments, tracking | `DeliveryProviders`, `Shipments`, `ShipmentTrackings` | `ShipmentSynced`, `ShipmentDelivered` (order mirror facts, Крок 4 — post-commit) | `OrderStatusChanged` |

Notes:

- Event names above are shorthand for `…IntegrationEvent` in `ERP.Contracts`
  (folders `Core/`, `Inventory/`, `Sales/`, `Finance/`, `Purchasing/`,
  `Delivery/` — the last one added by Stage 31 Крок 4).
- Cross-cutting infrastructure: the Stage 23 publish journal is the single
  `core."OutboxMessages"` table used by every context; since Stage 31 Крок 3 it
  is also read through the `IIntegrationEventJournal` contract (Analytics
  replay/reconcile); the Stage 30 MassTransit bus-outbox tables (infrastructure,
  not domain data) exist in the five publishing contexts (core, sales,
  inventory, finance, purchasing). Since Stage 32 Крок 2 the `inventory` copy
  is the extracted service's ACTIVE bus outbox (`UseBusOutbox`), while the
  monolith's per-context scaffolding stays registered WITHOUT `UseBusOutbox`
  (Stage 30 Крок 6 deferral — the core journal remains the monolith's single
  durable outbox).
- 19 bus consumers exist today (Analytics 7, CRM 2, Finance 2, Inventory 3,
  Delivery 1, Sales 4 — `InvoicePaid`/`InvoiceVoided` (Крок 2) +
  `ShipmentSynced`/`ShipmentDelivered` (Крок 4)); every consumer mirrors a
  legacy MediatR handler through an extracted shared service (Stage 30 Крок 5)
  — except the two Sales invoice consumers, which close a bus-only fact with
  no legacy counterpart (ADR 0003); the Крок 4 Sales shipment consumers DO
  have bridge-delivered handler counterparts, so the delivery mirror works in
  every mode. Stage 31 Крок 3: Analytics swapped `PurchaseOrderReceived` →
  `StockMovementRecorded` (1:1) and Inventory gained
  `InventoryOrderCommittedConsumer`.
- Since Stage 32 Крок 2–3 the Inventory context runs on TWO hosts during the
  transition: the monolith (`ERP.API`) and the extracted `ERP.Services.Inventory`
  (own process). Both point at the dedicated `erp_inventory` database (Крок 3),
  same `inventory` schema — no dual-write. The monolith keeps the Stage 23 core
  journal (`core."OutboxMessages"`) for its contract publications; the service
  has no access to the core DB and publishes through its OWN MassTransit bus
  outbox on `InventoryDbContext` (`inventory."OutboxMessage"`/`"OutboxState"`,
  `AddEntityFrameworkOutbox` + `UseBusOutbox`, local `BusEventPublisher` that
  flushes the context after each publish).
- Both hosts register the module's three bus consumers (`InventoryOrderCancelled`,
  `InventoryPurchaseOrderReceived`, `InventoryOrderCommitted`) with distinct
  queue prefixes (`RabbitMq:ServiceName`: `erp-api` vs `erp-inventory`), so
  after the gateway cutover (Stage 32 Крок 5) the same event may be processed
  by both hosts against the same database — business-level natural-key
  idempotency (`ORD-{orderId}`/`PO-{id}` References + the unique
  (Reference, ItemId) index) makes the second processing a no-op.
  `InventoryOrderCommittedConsumer` publishes Analytics facts ONLY — it never
  touches stock (the decrement stays in the monolith's in-transaction
  `OrderCreatedEventHandler` until Stage 33).
- MessageId-level inbox dedup is NOT wired in either host (deferred to
  Stage 33+ per Stage 30 decision); idempotency is business-level by design.
- Since Stage 32 Крок 5 `ERP.Gateway` (YARP, ADR 0005) is the single entry
  point: `/api[/v1]/warehouses|stocks` routes to `ERP.Services.Inventory`
  (the v1 aliases are rewritten to the bare paths the service exposes),
  everything else to the monolith. The rollback flag
  `Gateway:Routes:inventory:Enabled=false` re-points the Inventory routes at
  the monolith — both hosts read the same `erp_inventory`, so no data move is
  needed. The cutover gate was `InventoryServiceParityTests` (11 facts, both
  hosts end-to-end); the temporary control is
  `scripts/reconcile-inventory-cutover.ps1` (ADR 0006).

### Contract status (18 events — 12 active / 2 published-no-consumer / 4 dormant)

| Status | Events |
|---|---|
| **Active** (published + consumed) | `ItemChanged`, `WarehouseChanged`, `StockLevelChanged`, `PurchaseOrderReceived`, `OrderCommitted`, `OrderCancelled`, `OrderStatusChanged`, `InvoicePaid`, `InvoiceVoided` (publisher Finance, consumer Sales — activated by Stage 31 Крок 2), `StockMovementRecorded` (publisher Inventory, consumer Analytics — activated by Stage 31 Крок 3), `ShipmentSynced`, `ShipmentDelivered` (publisher Delivery, consumer Sales — activated by Stage 31 Крок 4; bus consumers + bridge handlers) |
| **Published, no consumer yet** | `OrderSubmitted` (reserved fact; the bridge maps it to `null` — no legacy counterpart), `PaymentStatusChanged` (Sales — published since Крок 2; Analytics/CRM consume it per the roadmap) |
| **Dormant** (contract exists, no publisher/consumer) | `StockReserved`, `StockReservationFailed` (Inventory — Stage 33 saga), `InvoiceIssued` (Finance), `CustomerRegistered` (CRM domain, lives in `Contracts/Core`) |

---

## Relationship types

* **Customer / Supplier** — the calling context depends on another context's
  capability. Canonical example: **Sales → Inventory** (an order needs stock
  availability). Today the dependency is expressed as an in-transaction legacy
  event (`OrderCreatedEvent` → stock decrement) plus the bus `OrderCancelled`
  (restock); the target state is the Stage 33 reservation saga (reserve →
  confirm → release) with `StockReserved` / `StockReservationFailed`.
  **Purchasing → Inventory** is the supplier-side counterpart: receipts arrive
  as the published fact `PurchaseOrderReceived`; lookup reads (warehouse names,
  live stock for reorder suggestions) go through the `IInventoryReader` read
  contract (Stage 31 Крок 4).
* **Conformist** — every module → **ERP.Contracts**: downstream contexts
  conform to the upstream's published language without negotiation. Contracts
  are immutable records of primitives and own DTOs with zero project/package
  references; consumers accept events as-is and never demand changes from the
  publisher.
* **Published Language** — the integration events themselves are the shared
  language across contexts: one envelope (`MessageId`, `OccurredAt` as the
  single fact timestamp, `CorrelationId`, `CausationId`), versioning rules in
  ADR 0004.

Supplementary patterns present in the codebase:

* **Shared Kernel** — `ERP.Core` (users, catalog `Items`, journal, legacy
  events, `IEventPublisher`) is referenced by every module. It is a coupling
  point by design; Stage 31 Крок 4 shrank its runtime exposure — catalog reads
  moved behind `ICatalogReader` (in-process `CoreCatalogReader`), and no module
  injects `CoreDbContext` for catalog data.
* **Anti-Corruption Layer** — `IntegrationEventBridge` (ERP.Core) translates
  contracts into legacy MediatR events for the in-process half during the
  transition (`Dual` mode). Version drift is deliberately visible, never
  silent: an unknown contract *type* maps to `null` (no legacy counterpart —
  e.g. `OrderSubmitted`; the dispatcher logs and closes the journal row),
  while an unknown enum *value* throws a retryable `InvalidOperationException`
  (journal retry, Admin sees the error) — both pinned by
  `IntegrationEventBridgeTests`. The bridge is removed when the legacy
  handlers go (Stage 33, D5 Phase 2). Крок 4 extended it with the two
  delivery-fact mappings (`ShipmentSynced`/`ShipmentDelivered` → Sales
  handlers) — precedent: Крок 3's `StockMovementRecorded`.
* **In-process read contracts (ACL-like)** — Stage 31 Крок 4: `ICatalogReader`
  (Core catalog), `IOrderReader` (Sales orders) and `IInventoryReader`
  (Inventory warehouses/stock) replace the former direct `DbContext` reads
  between modules. They live in `ERP.Contracts`, are implemented in-process
  (`CoreCatalogReader`/`SalesOrderReader`/`InventoryReader`) while the
  monolith shares one database, and swap to HTTP clients at Stage 32/34 —
  consumer code never changes. Until then they are deliberate, narrow coupling
  points (no ids-list size limit yet — carry-over, security Low-1).

---

## Forbidden links

Target rules for the decoupled system — every debt-table row is closed as of
Stage 31 Крок 4 (2026-12-23): no module references another module; enforcement
moved from convention to build at Крок 5 (`ERP.ArchitectureTests` — 96
metadata-only tests, CI fail-fast step).

1. **No shared-database access across contexts.** A module reads/writes only
   its own schema. Cross-context identifiers are plain integers (`ItemId`,
   `OrderId`, …) — never cross-schema FKs, never another module's
   `DbContext` injection. Enforced from Крок 5 by architecture tests
   (Services must not reference foreign DbContexts).
2. **No `ModuleA → ModuleB` project references.** Allowed references:
   `Module → ERP.Core`, `Module → ERP.Contracts`, `Module → ERP.Messaging`
   (`ERP.API` references all modules as the composition host — that is not a
   module-to-module link).
3. **No synchronous cross-module service calls.** No `ISalesService`-style
   injection across boundaries; cross-context effects are contract events on
   the bus (at-least-once + business idempotency) or, after Stage 32/34, read
   contracts over HTTP (`ICatalogReader` HTTP implementation).

---

## Current coupling debt (to remove in Stage 31)

Verified against the code on 2026-12-22 (branch point `99cda2c`); the three
Finance → Sales rows were closed by Крок 2, the Analytics row by Крок 3 (both
2026-12-22) and the remaining four rows by Крок 4 (2026-12-23) — all ✅ below:

| Coupling | Where | Covered by |
|---|---|---|
| ~~Finance → Sales **write** (`Order.PaymentStatus`)~~ ✅ closed | `InvoiceService` used to inject `SalesDbContext` + `ISalesService` and call `UpdateOrderPaymentStatusAsync` | **Крок 2 (ADR 0003), 2026-12-22:** payment facts travel as `InvoicePaid`/`InvoiceVoided` (post-commit journal, decision D1) applied by `SalesInvoicePaidConsumer`/`SalesInvoiceVoidedConsumer`; `/sync` reads Finance's own `CommittedOrders` projection instead of `sales."Orders"` |
| ~~Finance → Sales **enum**~~ ✅ closed | `FinanceOrderStatusChangedConsumer` and `OrderStatusChangedCommittedEventHandler` used to parse the contract status string into `ERP.Modules.Sales.Entities.OrderStatus` | **Крок 2, 2026-12-22:** contract-owned status string compared as `"Paid"` (OrdinalIgnoreCase) — no Sales enum across the boundary |
| ~~Finance → Sales (fiscal)~~ ✅ closed | `FiscalService` used to inject `ISalesService` (`GetOrderAsync`) | **Крок 2, 2026-12-22:** `FindOrderDataAsync` reads the `CommittedOrders` projection (invoice snapshot as fallback for pre-migration orders) |
| ~~Analytics → Core/Inventory/Sales DbContexts~~ ✅ closed | `ReadModelProjector`, `ReadModelRebuildService`, `ReadModelReconciliationService` (Core+Inventory+Sales) and `ReadModelStatusService` (Core+Inventory) used to inject foreign DbContexts; queries/consumers/entities also imported Inventory/Sales types | **Крок 3, 2026-12-22:** rebuild/reconcile/status replay the Stage 23 journal through the `IIntegrationEventJournal` read contract; projections are payload-only (`ContractProjectionMapper`/`JournalPayloadReader`, own enum mirrors — no migration); csproj keeps only ERP.Core + ERP.Contracts; mirror DTOs + `StocksController` aliases keep the API JSON identical |
| ~~Inventory/Sales/Purchasing → `core."Items"` direct reads~~ ✅ closed | `InventoryService` (`AdjustStockAsync`, `TransferStockAsync`), `StockMovementExportService`, `SalesService.CreateOrderAsync`; `SupplierService`, `PurchaseOrderService`, `ReorderService` (Purchasing) | **Крок 4, 2026-12-23:** catalog reads moved to the `ICatalogReader` read contract (in-process `CoreCatalogReader`; HTTP — Stage 32/34); `CoreDbContext` dropped from these services; name/code degrade to «—», price stays a historical fact (ADR 0004 §5) |
| ~~CRM → Sales~~ ✅ closed | `OrderEventService`, `CustomerMetricsService`, `CustomerReconciliationService` (incl. `Sales.Data`), `CustomerOrder`, `CustomerOrderProjection` used `ERP.Modules.Sales.Entities` | **Крок 4, 2026-12-23:** CRM-owned `CustomerOrderStatus` enum (member names identical to Sales statuses, stored as string — byte-identical, no migration); reconcile replays the Stage 23 journal via `IIntegrationEventJournal` instead of reading `sales."Orders"` (status guard: an existing row's status is rewritten only when the journal carried a transition fact); csproj reference dropped |
| ~~Delivery → Sales~~ ✅ closed | `ShipmentStatusService`, `DeliveryService` used `ERP.Modules.Sales.Entities` + `.Services` (`ISalesService`) | **Крок 4, 2026-12-23:** order reads via `IOrderReader`; writes via post-commit `ShipmentSynced`/`ShipmentDelivered` facts (bus consumers + bridge handlers — every mode); status compared as a string (Крок 2 precedent); csproj reference dropped |
| ~~Purchasing → Inventory~~ ✅ closed | `ReorderService`, `PurchaseOrderService` used `ERP.Modules.Inventory.Data` | **Крок 4, 2026-12-23:** `IInventoryReader` read contract (deviation D5' from the plan's projection-first — lookup reads need live quantities/existence answers; the plan allowed a read contract); csproj reference dropped |

> **Plan refinement (2026-12-22):** the Stage 31 plan's Крок 4 was extended to
> cover the residual couplings — CRM → Sales, Delivery → Sales and
> Purchasing → Inventory — plus the direct `CoreDbContext` catalog reads in
> Purchasing; `FiscalService → ISalesService` is now an explicit Крок 2
> checkbox. The Крок 5 architecture tests guard all zero-`ModuleA → ModuleB`
> references at once.

---

## Словник термінів домену (Ukrainian)

Єдине джерело термінології для документів, коментарів та UI. У разі розбіжностей
цей словник має пріоритет.

* **Замовлення** — два різні документи, які не слід плутати:
  * **Замовлення клієнта** (`sales."Orders"` + `OrderItems`) — замовлення
    клієнта в контексті Sales. Життєвий цикл `OrderStatus`:
    `Pending` (очікує оплати) → `Paid` (оплачено) → `Shipped`
    (відвантажено/доставлено), або `Cancelled` (скасовано). Окреме поле
    `PaymentStatus`: `Unpaid` / `Paid` / `Cancelled` — синхронізується з
    Finance подіями (Крок 2, ADR 0003).
  * **Замовлення постачальнику** (`purchasing."PurchaseOrders"`) — замовлення
    на поповнення запасів у постачальника (контекст Purchasing), власний
    життєвий цикл (Draft → Ordered → Received, або Cancelled; Received і
    Cancelled — термінальні).
* **Резерв (reservation)** — попереднє утримання залишків під замовлення:
  гарантує доступність товару від моменту резервування до відвантаження або
  скасування. Нині сток списується в тій самій транзакції, що й створення
  замовлення (legacy `OrderCreatedEvent` → рух складу); повна saga
  (резерв → підтвердження → звільнення за таймаутом) з подіями `StockReserved`
  / `StockReservationFailed` — Stage 33 (контракти вже зарезервовані).
* **Інвойс (invoice)** — фінансовий документ контексту Finance
  (`finance."Invoices"` + `InvoiceItems`), створений з проведеного замовлення
  ідемпотентно за `OrderId`. Життєвий цикл `InvoiceStatus`: `Issued` →
  `Paid` / `Void` / `Refunded`. Стан оплати інвойсу передається в Sales
  подіями `InvoicePaidIntegrationEvent` / `InvoiceVoidedIntegrationEvent`
  (Крок 2); остаточна узгодженість — за секунди, не синхронно.
* **Проведення (commit)** — момент зафіксування замовлення в обліку: після
  комміту транзакції створення публікується `OrderCommittedIntegrationEvent`
  (інвойс, проєкції CRM/Analytics); списання стоку відбувається у транзакції
  створення (in-tx MediatR `OrderCreatedEvent` — до Stage 33). В обліковому
  сенсі «проведення» — внесення документа в регістри без можливості відкату.
* **Рух складу (stock movement)** — незмінний запис зміни залишків у
  `inventory."StockMovements"` (прихід, списання, повернення, корекція):
  `ItemId`, `SourceWarehouseId`/`TargetWarehouseId` (залежно від напрямку
  руху), `Quantity`, `Reference`. `Reference` — природний
  ключ ідемпотентності (напр. `ORD-81` — замовлення, `PO-6` — замовлення
  постачальнику): повторна доставка тієї самої події не створює дублікатного
  руху. Агрегація рухів — основа `Stocks` (залишків) та аудиту.