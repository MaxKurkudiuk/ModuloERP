# ADR 0001: RabbitMQ + MassTransit as the integration event bus

**Status:** Accepted (2026-12-22, Stage 30)
**Deciders:** ERP maintainers
**Related:** `Docs/Stages/Stage 30_RabbitMQ-Event-Bus-Plan.md`, `Docs/Stages/Stage 29-38_Microservices-Migration-Roadmap.md`, `Docs/plans/2026-12-22-d5-broker-switchover.md` (decision D5), Stage 23 outbox plan.

## Context

The system is a modular monolith (.NET 10 API + PostgreSQL 17, Angular 21 UI).
Cross-context side effects (order → stock decrement, order → invoice, order →
CRM/Analytics projections, purchase receipt → stock) ran as synchronous
in-process MediatR handlers: 16 cross-context `INotificationHandler`
implementations inside `ERP.Modules.*/EventHandlers/`. A failing handler
rolled back the publisher's transaction; there was no persistence, retry,
dead-lettering, or independent observability of the event flow.

The Stage 32–38 roadmap splits the monolith into services (database per
service, API gateway, order saga). That migration requires durable,
asynchronous, observable eventing with at-least-once delivery and consumer
side idempotency. Stage 23 had already introduced a transactional journal
(`core."OutboxMessages"` + polling `OutboxProcessor` + Admin endpoints),
which this stage reuses as the publish journal.

## Decision

### Broker: RabbitMQ 4

`docker-compose.yml` service `rabbitmq` (`rabbitmq:4-management-alpine`):
loopback-only bindings 5672 (AMQP) / 15672 (Management UI), healthcheck,
named volume `rabbitmqdata`, dev credentials `erp` / `erp_dev_password`
(override via `RABBITMQ_PASSWORD` or `.env` — 12-factor, never committed).

Why RabbitMQ over the alternatives:

- **Kafka** — partition/log model and operational overhead (brokers,
  ZooKeeper/KRaft, retention tuning) are disproportionate to ERP event
  volumes; routing flexibility (per-event-type queues, DLQ per queue) is not
  its strong suit.
- **Azure Service Bus** — cloud lock-in and per-entity cost break the
  offline/local dev workflow that the whole compose stack depends on.
- **NATS** — lighter, but the .NET ecosystem fit (consumer semantics,
  tooling, enterprise patterns) is thinner for this codebase.
- **Redis Streams** — delivery guarantees and admin tooling for
  dead-letter/replay flows are weaker than a purpose-built broker.

RabbitMQ gives per-queue dead-lettering, a Management API (used by the
Admin queue/DLQ endpoints), a single container, and works fully offline.

### Library: MassTransit, pinned to 8.5.13

MassTransit is the .NET-native composition layer: consumer definitions,
retry schedules, circuit breaker, test harness (`ITestHarness`, used by the
10 broker integration tests), and first-class RabbitMQ support.

**Licensing:** MassTransit is pinned to **8.5.x — the last Apache-2.0
line**. Newer MassTransit lines carry a different license; upgrading is a
deliberate non-decision until the license change is re-evaluated. The
RabbitMQ broker itself is MPL-2.0 (a separate process — no code linkage),
and `RabbitMQ.Client` is Apache-2.0.

### New projects

- `ERP.Contracts` — 18 integration-event contracts + base envelope;
  immutable records of primitives and own DTOs only, **zero
  project/package references** (future services consume the same contracts).
- `ERP.Messaging` — bus composition root: `AddErpMessaging` (registers the
  bus only when `Messaging:Mode != InProcess` **and** `RabbitMq:Enabled`),
  consumer wiring (`AddConsumers`), Admin queue/DLQ service.

### Mode switch and transition (decision D5)

`Messaging:Mode`: `InProcess` (default) / `Dual` / `Broker`, plus the
`RabbitMq:Enabled` kill switch. `IEventPublisher` journals contract events
to the Stage 23 outbox **in every mode** (decision D1); `OutboxProcessor`
dispatches through the mode-aware `IOutboxContractDispatcher`
(Bridge / Dual / Bus).

The in-transaction `OrderCreatedEvent` (stock decrement) stays on MediatR:
MassTransit 8.5.13 collapses `UseBusOutbox` to one context per bus
(`ReplaceScoped`), so per-context bus outbox cannot cover in-transaction
publishes (decision D1 — revisit with the Stage 33 reservation saga).

Switchover to `Mode=Broker` (and removal of the 15 cross-context MediatR
handlers, keeping `OrderCreatedEventHandler` until the saga) is **deferred
to Stage 33** — see `Docs/plans/2026-12-22-d5-broker-switchover.md`.
Note: the plan's removal list predates Stage 31 Крок 3–4 (handlers were
added to and one replaced in the cross-context set since) — recount at
switchover time.
Dev stabilization runs in `Dual` via user-secrets; the integration suite is
pinned to `InProcess` (`TestFixture`).

### Delivery semantics: at-least-once + idempotency

14 consumers (`ERP.Modules.*/Consumers/`) mirror the legacy handlers' side
effects through extracted shared services. Business-level idempotency by
natural keys: `Invoices.OrderId` (check-first in `InvoiceCreationService`),
`StockMovements.Reference = ORD-{orderId}` (check-first + legacy signature
guard). Exactly-once is explicitly out of scope (Stage 30 "Поза межами");
MT inbox dedup by `MessageId` is a known gap deferred to Stage 33+.

### Retry policy

- **Publish side:** the Stage 23 journal owns retries — `Retries` counter
  up to `MaxRetries` (5), Admin retry / process-now / purge endpoints.
- **Consume side (Крок 7):** unified retry schedule
  `RetryIntervalsMs = [100, 300, 500, 1000, 2000, 4000, 8000, 16000]`,
  circuit breaker (`CircuitBreakerTrackingPeriodSeconds=10`,
  `CircuitBreakerActiveThreshold=10`, `CircuitBreakerTripThreshold=50`,
  `CircuitBreakerResetIntervalSeconds=30`), `ConsumerTimeoutSeconds=30`.
  Exhausted messages dead-letter to `<queue>_error`; Admin can peek
  (non-destructive), replay (re-publish to the original queue) or discard
  via `/api/core/messaging/*` (Admin-only) and the `/admin/messaging` UI.

### Observability

Broker-side audit: `BrokerAuditLog` logs
`[Audit] Publishing {Contract} to broker (MessageId=…, CorrelationId=…,
TraceId=…)` next to the MediatR-half `AuditNotificationPublisher` lines —
both halves are visible in `Dual`, which is how stabilization scenarios
verify delivery. Queue state: `/api/core/messaging/queues` (Management
API). Note: `/metrics` does **not** export MassTransit/broker metrics yet
(deferred to Stage 37 — Observability).

## Consequences

- Two delivery paths coexist during the transition (MediatR handlers + bus
  consumers); every shared side effect needs a business-level dedup guard.
  Stabilization (D5 Phase 1, 2026-12-22) verified exactly-once effects for
  stock, invoices and CRM projections in `Dual`.
- Test strategy: shared suite (385 tests) stays `InProcess` (synchronous
  side-effect assertions); 10 broker tests run against a Testcontainers
  RabbitMQ with per-class `ServiceName` isolation.
- Health: `/health/ready` includes a RabbitMQ check (live-verified: broker
  stop → 503 Unhealthy; messages journaled during the outage were delivered
  and projected exactly once after recovery).
- Transitive dependency `Microsoft.Bcl.Cryptography` 10.0.2 in module
  projects triggers NU1903 (CVE-2026-128145, patched in 10.0.16) —
  resolved: 10.0.16 is pinned in the csprojs that pull it in (Core,
  Messaging, Delivery, Finance, Inventory).
