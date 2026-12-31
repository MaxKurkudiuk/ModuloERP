# ADR 0006: Inventory as the first extracted service (Stage 32)

**Status:** Accepted — 2026-12-31, Stage 32 (Крок 1–5 implemented
2026-12-30/31; data cutover executed on the dev stack).
**Related:** `Docs/ADR/0002-database-per-service.md` (database per service),
`Docs/ADR/0001-rabbitmq-masstransit.md` (bus, outbox, idempotency),
`Docs/ADR/0005-yarp-gateway.md` (entry point, rollback flag),
`Docs/Architecture/Context-Map.md`, `Docs/Architecture/Api-Route-Ownership.md`,
`Docs/Stages/Stage 32_Api-Gateway-Inventory-Extraction-Plan.md`.

## Context

ADR 0002 turns each module schema into a separate database owned by its
service; the Stage 32–38 roadmap needs a **first** extraction to validate the
pattern (own process, own database, own bus outbox, gateway routing, parity
with the monolith) before Sales/Finance/Analytics follow. The Inventory
context was the natural pilot: read-heavy endpoints, clean data (warehouses,
stock levels, an append-only movement journal), events already split between
in-transaction legacy handlers and bus consumers, and — since Stage 31
Крок 4 — no `CoreDbContext` dependency (catalog reads go through the
`ICatalogReader` contract).

## Decision

### Why Inventory first

Lowest coupling of all contexts, the smallest surface (`Warehouses`,
`Stocks`, `StockMovements` + adjust/transfer/export), and a **shared module
DI composition point**: `ERP.Modules.Inventory/InventoryServiceCollection
Extensions.AddInventoryModule()` — the monolith (`ERP.API/Extensions/
InventoryExtension`) and the service register services/validators from the
same place, so the two hosts cannot drift in business wiring.

### The service

`ERP.Services.Inventory` (`net10.0`) references only `ERP.Modules.Inventory`,
`ERP.Contracts`, `ERP.Messaging` — no `CoreDbContext`, no sibling modules
(enforced by `ERP.ArchitectureTests/InventoryServiceBoundaryTests`). Host dev
`http://localhost:5101`; compose-internal `:8080`, published on
`127.0.0.1:5101` for direct probing. **Conflict (documented):** the host-dev
run also binds `5101` — the compose container and a host run cannot run at
the same time. Fail-fast guards mirror `ERP.API`: JWT secret ≥ 32 bytes,
`DatabaseSettings:Password`, `ConnectionStrings:Inventory` (the
`NpgsqlConnectionStringBuilder` null trap). The integration bus is mandatory
(`Messaging:Mode != InProcess` + `RabbitMq:Enabled`, startup throw
otherwise); `RabbitMq:ServiceName=erp-inventory` keeps its queue names
distinct from the monolith's `erp-api`.

### Dedicated database `erp_inventory`

The service owns `ConnectionStrings:Inventory` → database `erp_inventory`,
schema `inventory` unchanged (migrations almost untouched — ADR 0002). The
monolith's `InventoryDbContext` points at the **same** database during the
transition (`DbContextExtension` reads the same key, fail-fast in both hosts)
because the legacy in-transaction handlers stay in the monolith until
Stage 33 — one database, one schema, no dual-write.

Data move (Крок 3, short write-freeze window): per-table
`pg_dump --data-only --column-inserts` in FK order `Warehouses` → `Stocks` →
`StockMovements` (7/11/46 rows on the dev DB); MassTransit outbox/inbox rows
deliberately **not** copied (they were empty); pg_dump `setval` calls advanced
the identity sequences (next = max+1) — no manual `RESTART` needed. Parity
verified with `scripts/verify-inventory-migration.sql` (counts, max Id,
quantity sums, movement aggregates, sequences) against **both** databases.
The old `modulo_erp_db.inventory` schema is frozen until Stage 33/38
(rollback safety) and must stop receiving writes; its stale rows in the
shared `__EFMigrationsHistory` are cleaned at Stage 38.

### The service owns its reads

`StockReadService` (service-local) answers `GET /api/stocks/{warehouseId}`
(404 for an unknown warehouse) and `GET /api/stocks/movements` (filters on
both transfer legs, `Page` ≥ 1, `PageSize` clamp 1..100, `EnsureUtc` bounds,
`CreatedAt DESC, Id DESC` ordering) — parity with the removed Analytics
queries, including the «—» fallback for missing catalog names. Catalog
names/codes come from `HttpCatalogReader` (`Catalog:BaseUrl`, timeout 2 s /
retry 2 / circuit breaker, forwards the caller's bearer token, degrades to
empty on failure → «—» fallback at the call sites). No dependency on
`ERP.Modules.Analytics` or `AnalyticsDbContext`.

### Events: the service's own outbox, no core journal

The service publishes integration facts through the **MassTransit bus outbox
on `InventoryDbContext`** (`AddEntityFrameworkOutbox<InventoryDbContext>` +
`UseBusOutbox`; `inventory."OutboxMessage"`/`"OutboxState"` from the
`AddMassTransitOutbox` migration) — the core journal (`core."OutboxMessages"`)
is unreachable without the core DB. The local `BusEventPublisher`
(`IEventPublisher`) stamps correlation, publishes, then **flushes
`InventoryDbContext.SaveChangesAsync`**: MassTransit only tracks the outbox
rows, and every module publish happens after its business commit, so without
the flush a post-commit fact is silently dropped when the scope disposes
(review fix C1). Publish failures keep the warn-not-500 pattern. MassTransit
stays pinned to 8.5.x (last Apache-2.0 line — ADR 0001).

Consumers: the module's three consumers are kept (`InventoryOrderCancelled`
→ `IStockReturnService`, `Reference="ORD-{orderId}"`;
`InventoryPurchaseOrderReceived` → `IStockReceiptService`,
`Reference="PO-{id}"`; `InventoryOrderCommitted` publishes Analytics facts
**only**). Both hosts register them with distinct queue prefixes, and after
the cutover the same event may reach both hosts against the same database —
business-level natural-key idempotency (`ORD-`/`PO-` + the unique
`(Reference, ItemId)` index) makes the second processing a no-op.
**No inventory consumer on `OrderCommitted` as a stock effect** — the current
semantics decrement at order creation (in-transaction
`OrderCreatedEventHandler` stays in the monolith until Stage 33); a
committed-fact consumer would double-decrement. `StockReserved`/
`StockReservationFailed` stay dormant (Stage 33 saga); MessageId-level inbox
dedup stays deferred (Stage 30 decision).

### Cutover gate: the parity suite

`InventoryServiceParityTests` (11 facts) + `CatalogApiStubServer` (an
`api/v1/items` stub serving real `core."Items"` rows) compare **both hosts**
end-to-end — warehouses CRUD, `stocks/{id}`, movements, export (csv/xlsx),
adjust, transfer, including Ukrainian error texts and enum-numeric `Type`.
The suite is the cutover gate: the gateway flips the inventory routes only
after it is green. **Accepted artifacts (not divergences):** the `Location`
header prefix (`/api/v1/Warehouses/{id}` monolith vs `/api/Warehouses/{id}`
service); insufficient stock on adjust/transfer is 400 `InvalidOperationException`
on **both** hosts (409 `InsufficientStockException` is the Sales order path,
not a service endpoint); volatile `traceId`/`instance` inside
`ValidationProblemDetails`.

### Rollback criteria

1. **First line — the gateway flag** (ADR 0005):
   `Gateway:Routes:inventory:Enabled=false` re-points the inventory routes at
   the monolith, which already reads `erp_inventory` — same data, no rebuild,
   no data move (E2E-verified on the live compose stack; the only visible
   difference is the `Location` prefix).
2. **Code-level revert** (monolith back to `modulo_erp_db.inventory`) would
   require a reverse data copy (`erp_inventory` → `modulo_erp_db.inventory`,
   the same pg_dump data-only pass in reverse FK order) — which is exactly
   why the old schema is kept frozen until Stage 33/38 instead of being
   dropped at cutover.

## Consequences

- Inventory becomes the template for the Stage 33/34 extractions: shared DI
  point, own database, own bus outbox + flushing publisher, HTTP catalog
  reader, parity suite as the cutover gate.
- Two processes share one database during the transition — safe only because
  both write the same `inventory` schema with the same natural-key
  idempotency; the split of responsibilities (monolith: in-transaction order
  handlers; service: HTTP surface + consumers) is documented in
  `Docs/Architecture/Context-Map.md`.
- The service cannot run without RabbitMQ — a hard dependency the monolith
  does not have (its `InProcess` default survives).
- `erp_inventory` adds an operational surface: second database in backups/
  monitoring; `postgres_exporter` still scrapes only `modulo_erp_db`
  (carry-over).
- Temporary cutover control: `scripts/reconcile-inventory-cutover.ps1`
  compares live stock in `erp_inventory` against the Analytics
  `StockLevelReadModels` projection (grace window for projection lag), checks
  the legacy-schema freeze after `-CutoverAt`, reports the service outbox lag
  and RabbitMQ queue depth/DLQ; exit 0/1 for alerting. It is removed with the
  stabilization period (Stage 38 scope).