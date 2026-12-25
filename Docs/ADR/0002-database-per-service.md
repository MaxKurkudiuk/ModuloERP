# ADR 0002: Database per service (schemas become separate databases)

**Status:** Accepted (direction) — 2026-12-22, Stage 31 Крок 1.
**Scope:** the physical split is implemented in Stage 32+; this ADR fixes the
target and the rules that must hold until then.
**Related:** `Docs/Architecture/Context-Map.md`, ADR 0001, ADR 0003,
`Docs/Stages/Stage 29-38_Microservices-Migration-Roadmap.md`,
`Docs/Stages/Stage 31_Service-Boundaries-Decoupling-Plan.md`.

## Context

The system is a modular monolith: one PostgreSQL 17 instance with eight
per-module schemas (`core`, `inventory`, `sales`, `finance`, `analytics`,
`purchasing`, `crm`, `delivery`), one API host, one deployable.

The data model is already schema-separated — cross-context identifiers are
plain integers and there are no cross-schema FKs — but **runtime coupling**
remained (as of Stage 31 Крок 1; all three listed couplings are closed by
Крок 2–4 — see the Context-Map debt table): Analytics read-joins across
schemas, Finance writes `sales."Orders"."PaymentStatus"` directly,
Inventory/Sales read `core."Items"` through `CoreDbContext`. The Stage
32–38 roadmap turns each module into an independent service with its own
database, an API gateway and an order saga.
A service cannot take ownership of a schema while other services still read
and write it directly.

## Decision

1. **One context = one data owner.** Each context's schema becomes a separate
   database owned by its service (Stage 32+). No other service touches that
   database — not even read-only.
2. **Until the split (Stage 31):** one database, per-module schemas, and
   strictly no cross-schema access at runtime. Enforcement moved from
   convention to build: the Крок 5 architecture tests (`ERP.ArchitectureTests`
   — no foreign DbContext references in Services, no `ModuleA → ModuleB`
   project references; landed 2026-12-25).
3. **Cross-context data arrives through contracts:** events for effects
   (projections/read models filled by consumers) and, after Stage 32/34,
   synchronous read contracts over HTTP (`ICatalogReader`). Never a direct
   `DbContext` injection or a cross-module service call.
4. **Migrations stay per-context** and become per-database at the split; no
   migration chain may span two contexts' schemas. Data migration between
   databases is a Stage 32/33 task.

## Consequences

**Positive**

- Real data ownership: each service can scale, deploy and migrate
  independently; the schema is the public boundary.
- Coupling becomes visible and compile/test-time enforceable instead of
  convention-only.
- The Stage 32 gateway gets a clean «route → service» map (Крок 6 — landed:
  `Docs/Architecture/Api-Route-Ownership.md`).

**Costs / risks**

- Data migration between databases is required at the split (Stage 32/33).
- Distributed transactions disappear → sagas (Stage 33 reservation/order
  saga); eventual consistency becomes the norm everywhere — ADR 0003 is the
  first concrete case.
- Operational overhead: multiple database instances instead of one.
  Accepted per the roadmap.
- If runtime coupling survived the split, services would share a database
  through the back door — the context map + architecture tests are the guard
  against that regression.