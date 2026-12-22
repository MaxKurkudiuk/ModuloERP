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