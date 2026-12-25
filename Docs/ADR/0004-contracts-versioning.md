# ADR 0004: Integration-event contract versioning and evolution

**Status:** Accepted — 2026-12-22, Stage 31 Крок 1. Formalizes the rule
already documented in the `ERP.Contracts` XML docs; this ADR is the
authoritative statement.
**Related:** `Docs/Architecture/Context-Map.md`, ADR 0001,
`ERP.Contracts/Common/IntegrationEvent.cs`, Stage 31 Крок 5 (architecture
tests).

## Context

`ERP.Contracts` carries 18 integration events + the `IntegrationEvent`
envelope (`MessageId`, `OccurredAt`, `CorrelationId`, `CausationId`) +
the snapshot DTOs (`OrderLineSnapshot`; `CatalogItemSnapshot`,
`OrderSnapshot`, `WarehouseSnapshot`, `StockSnapshot`) + three
in-process read contracts (`ICatalogReader`, `IOrderReader`,
`IInventoryReader` — the HTTP swap lands in Stage 32/34; Stage 31
Крок 4). Delivery is **at-least-once**: during
the Stage 32+ migration, publisher and consumer services run different code
versions simultaneously, and old messages can be redelivered long after a
schema change. The bridge (`IntegrationEventBridge`) treats version drift as
a visible failure, never silent data loss: an unknown contract type maps to
`null` (no legacy counterpart; the dispatcher logs and closes the row),
while an unknown enum value throws a retryable `InvalidOperationException`
(journal retry, Admin sees the error) — both pinned by
`IntegrationEventBridgeTests`.

## Decision

1. **Additive-only evolution within a version.** Backward-compatible changes
   add optional fields with defaults and may add enum values. Old consumers
   ignore unknown fields; new consumers must tolerate events without the new
   fields.
2. **Breaking change → new type.** Removing/renaming fields, changing a type
   or semantic, or adding a required field introduces a
   `...V2IntegrationEvent`. Publisher and consumer run both versions in
   parallel (dual-publish window) until the old version is retired.
3. **Envelope invariants.** `MessageId` is the dedup key (MassTransit inbox
   dedup — Stage 33+); `OccurredAt` is the single fact timestamp (every
   event-specific moment — `CancelledAt`, `PaidAt`, `IssuedAt`, … — maps onto
   it); `CorrelationId` / `CausationId` carry tracing across contexts.
   `CorrelationId` is the envelope's one settable field (Stage 31 Крок 6):
   `EventPublisher` stamps it from the ambient request context at the publish
   boundary — transport metadata, not business payload, so every other field
   stays init-only and the immutable-record principle holds for business
   fields.
4. **Consumer rules.** Consumers are idempotent by natural business keys
   until inbox dedup lands. Version drift must never be silent: the bridge
   (MediatR half) fails loudly on unknown enum values — a retryable
   `InvalidOperationException` surfaces in the journal and Admin (pinned by
   `IntegrationEventBridgeTests`) — and future bus-only consumers follow the
   same principle: log and skip an unknown value with a warning, or fail
   visibly; never map it silently onto a wrong legacy value.
5. **Snapshots are historical facts.** `OrderLineSnapshot` (and the future
   `CatalogItemSnapshot`) carry point-in-time values (price at order time);
   they are never re-joined against live catalog data.
6. **Zero references.** Contracts reference only primitives and their own
   DTOs — no EF types, no MediatR/MassTransit types, no foreign-module types.
   Enforced by the Крок 5 architecture tests (`ERP.Contracts` must not depend
   on EF Core, MediatR, MassTransit; every event must inherit
   `IntegrationEvent`).

## Consequences

- Version drift is handled by rules 1–2, not by queue versioning: one queue
  per event type; a V2 is a new type (and eventually a new queue).
- Parallel-running windows cost extra queues and publishes — deliberate and
  time-boxed by the retirement rule.
- Rule 4 keeps version drift out of the DLQ/Admin replay flow, so operators
  see only real failures.
- The architecture tests (Крок 5) guard rules 2 and 6 structurally; the
  bridge's fail-loud version-drift behaviour is pinned by
  `IntegrationEventBridgeTests`.