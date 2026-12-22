# ADR 0003: Eventual consistency of the order payment status (Finance ⇢ Sales)

**Status:** Accepted — 2026-12-22, Stage 31 Крок 1 (implementation: Крок 2).
**Related:** `Docs/Architecture/Context-Map.md`, ADR 0001 (at-least-once +
business idempotency), ADR 0002, ADR 0004, Stage 30 decisions D1/D5,
`Docs/Stages/Stage 31_Service-Boundaries-Decoupling-Plan.md` (Крок 2).

## Context

Today Finance **writes into Sales**: `InvoiceService` injects
`SalesDbContext` + `ISalesService` and synchronously updates
`sales."Orders"."PaymentStatus"` when an invoice is paid or voided;
`FiscalService` also injects `ISalesService`; even the bus consumer
(`FinanceOrderStatusChangedConsumer`) parses the contract status string into
the Sales `OrderStatus` enum.

Consequences: compile-time coupling (`Finance → Sales` project reference),
runtime coupling (a cross-context write inside one request), rollback
coupling (a Sales failure breaks a Finance operation), and a hard blocker for
database-per-service (ADR 0002).

Stage 30 already proved the alternative path: post-commit facts travel the
Stage 23 journal → bus → consumers with business-level idempotency, and the
D5 Phase 1 stabilization verified exactly-once effects for invoices, stock
movements and CRM projections in `Dual` mode.

## Decision

1. **Finance never writes to Sales.** Paying or voiding an invoice publishes
   `InvoicePaidIntegrationEvent` / `InvoiceVoidedIntegrationEvent` **in the
   same transaction** as the invoice change (journal, every mode — decision
   D1).
2. **Sales consumers apply the effect:** `InvoicePaidConsumer` →
   `Order.PaymentStatus = Paid`; `InvoiceVoidedConsumer` → `Unpaid` (the
   `PaymentStatus` enum has no `Refunded`; a refunded invoice maps to
   `Unpaid`). Idempotency by `(OrderId, InvoiceId, EventType)` — a redelivered
   event never double-applies.
3. **The API stays honest:** `PATCH /api/finance/invoices/{id}/status` returns
   `200` with the updated invoice but does **not** guarantee the synchronous
   order update; the DTO carries a `paymentSyncPending` flag and the UI shows
   «Синхронізація…» while re-reading.
4. **Contracts own their vocabulary:** the events carry their own status
   values; consumers never parse into another context's enums (published
   language — context map).
5. **The legacy synchronous path is removed** in Крок 2: no
   `UpdateOrderPaymentStatusAsync` call from `InvoiceService`; the method
   stays available for Sales-internal use if needed.

## Consequences

- A short inconsistency window (seconds) exists between the invoice state and
  the order's `PaymentStatus` — accepted: the business does not require
  synchronous consistency here, and the UI tolerates it via
  `paymentSyncPending`.
- Tests must wait for consumer processing (broker harness / redelivery)
  instead of asserting synchronously.
- Idempotency is mandatory: check-first by natural keys, the same pattern as
  invoice creation (`Invoices.OrderId`) and stock movements
  (`StockMovements.Reference`).
- The same pattern extends to the remaining cross-context writes flagged in
  the context map debt table (CRM, Delivery, Purchasing couplings).

## Implementation notes (Stage 31 Крок 2, 2026-12-22)

Facts as built (working tree; commits 31.2.x pending). The decision text
above is the historical record — these notes capture where the
implementation deviated and what the operational boundaries are.

1. **§1 same-transaction publish → post-commit journal (decision D1).**
   `InvoiceService.UpdateInvoiceStatusAsync` journals
   `InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent` through
   `IEventPublisher` **after** the invoice change committed, not inside the
   invoice transaction. Reasons: the Stage 23 journal lives in a separate
   `CoreDbContext` that is not shareable with the invoice transaction, and
   bus-outbox interception (`UseBusOutbox`) is deferred — MassTransit 8.5.13
   collapses `IScopedBusContextProvider` to one bus context (see the comment
   in `ERP.API/Extensions/MessagingExtension.cs`). `PaidAt`/`VoidedAt` are
   not duplicated — `IntegrationEvent.OccurredAt` carries the fact moment
   (ADR 0004). **Loss window:** a crash between the invoice commit and the
   journal enqueue leaves the fact unjournaled (the enqueue failure itself is
   logged as a warning, never a 500); `/sync` does not re-publish payment
   facts. **Manual recovery:** reconcile `Paid` invoices against
   `Order.PaymentStatus` and re-publish the missing events (Admin outbox
   retry covers journaled-but-undelivered rows).
2. **§2 idempotency key → state-based.** The Sales consumers
   (`SalesInvoicePaidConsumer`/`SalesInvoiceVoidedConsumer`, module-prefixed
   per the Stage 30 queue-naming convention) rely on the order's state:
   `UpdateOrderPaymentStatusAsync` early-returns on a same-status write
   (which also skips the republish), and an invoice transitions
   `Issued → Paid`/`Void` exactly once, so sequential redeliveries cannot
   double-apply — this covers the planned `(OrderId, InvoiceId, EventType)`
   key for every sequence the Finance transition rules allow. **Known gap:**
   concurrent duplicate deliveries (two readers seeing `Unpaid` at once) are
   not covered; RabbitMQ prefetch serialises per-channel delivery, and
   MessageId-level inbox dedup is deferred to Stage 33+. **Terminal-state
   policy:** a missing order is data (log + ack); a transition-rule rejection
   (e.g. terminal `Cancelled` — unreachable through the application flow,
   since cancelling resets `PaymentStatus` to `Unpaid`) propagates → bounded
   retry → DLQ, so the anomaly stays visible for ops instead of being
   silently acked (pinned by
   `InvoicePaid_TerminalCancelledOrder_PropagatesWithoutStateChange`).
3. **«Refunded → Unpaid» is a vacuous condition.** The `PaymentStatus` enum
   has no `Refunded`, and the API accepts only `Paid`/`Void` (validator +
   transition rules), so no event path can ever produce a refunded invoice.
   If `Refunded` ever appears on the roadmap, it needs an explicit mapping
   and its own event per ADR 0004 — not an implicit enum coercion.
4. **InProcess limitation.** The payment sync works only in `Dual`/`Broker`
   modes: consumers register only when the bus is enabled, and the
   `IntegrationEventBridge` maps `InvoicePaid`/`InvoiceVoided`/
   `PaymentStatusChanged` to `null` (bus-only facts) — under the default
   `InProcess` the fact is journaled and the row closed without delivery.
   The feature requires the bus modes (`docker compose up`; the containerized
   stack runs `Dual`).
5. **Legacy orders without a projection row.** The Finance projection
   (`finance."CommittedOrders"` + `"CommittedOrderLines"`, migration
   `20261222163123_AddCommittedOrderProjections`) is filled from the
   `OrderCommitted` fact only; **no backfill** was done on purpose (cross-
   schema SQL inside a Finance migration would violate ADR 0003
   database-per-service). It covers orders committed after the migration.
   A legacy order whose invoice creation failed (the error is swallowed) is
   therefore **not** repairable through `/sync` — the projection has no row
   to iterate. Manual procedure: re-publish the `OrderCommitted` events or
   INSERT the projection rows by hand. (`FiscalService.FindOrderDataAsync`
   still falls back to the invoice snapshot for pre-migration orders.)