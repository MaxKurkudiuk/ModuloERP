# AGENTS.md

Modular-monolith ERP: .NET 10 API + PostgreSQL 17 backend, Angular 21 frontend.
Read `README.md` for the API surface and `Docs/Stages/` for stage plans. Frontend UI,
styling, and HTML-`id` conventions live in `erp-frontend/AGENTS.md`.

## Repository map

- `ERP.API` — host. `Program.cs` calls the `Configure*` extension methods in
  `ERP.API/Extensions/`; register new DbContexts, services, validators, and MediatR
  assemblies there. Domain exceptions are mapped to HTTP in
  `ERP.API/Middleware/ExceptionHandlingMiddleware.cs` (add a switch arm for a new
  exception type).
- `ERP.Gateway` — YARP reverse proxy (Stage 32 Крок 1), the host-dev entry point on
  `7001/5001`; no `ProjectReference`/DbContext/business logic (enforced by
  `ERP.ArchitectureTests/GatewayBoundaryTests.cs`). Routing/auth/correlation/CORS/rate
  limits live in `Program.cs` + `appsettings.json`; rollback switch
  `Gateway:Routes:inventory:Enabled` is applied by `InventoryRouteRollbackFilter`.
  Tests are `ERP.Gateway.Tests` (in-process, no Docker).
- `ERP.Services.Inventory` — the extracted Inventory web service (Stage 32 Крок 2),
  host dev on `5101` (compose-internal `8080`). References only
  `ERP.Modules.Inventory`/`ERP.Contracts`/`ERP.Messaging` (no `CoreDbContext`, no
  sibling modules — enforced by `ERP.ArchitectureTests/InventoryServiceBoundaryTests.cs`).
  Shares the module DI composition point `AddInventoryModule()` with the monolith,
  owns its stock reads (`StockReadService`) and publishes integration facts through
  the MassTransit bus outbox on `InventoryDbContext` (`BusEventPublisher` flushes
  `SaveChangesAsync` after publish). The bus is mandatory (`Messaging:Mode !=
  InProcess` + `RabbitMq:Enabled`); until Крок 3 it reuses the `modulo_erp_db`
  inventory schema.
- `ERP.Core` — shared kernel: `CoreDbContext` (`core` schema: users + catalog
  `Items`), JWT, shared MediatR events/behaviors, DTOs, exceptions.
- `ERP.Contracts` — integration-event contracts (Stage 30): immutable records of
  primitives and own DTOs only, zero package/project references.
- `ERP.Messaging` — MassTransit + RabbitMQ composition root (Stage 30 Крок 3):
  `AddErpMessaging` registers the bus only when `Messaging:Mode != InProcess` and
  `RabbitMq:Enabled`; MassTransit is pinned to the last Apache-2.0 line (8.5.x).
- `ERP.Modules.Inventory` (`inventory`), `ERP.Modules.Sales` (`sales`),
  `ERP.Modules.Finance` (`finance`), `ERP.Modules.Analytics` (read-only `analytics`
  schema; since Stage 31 Крок 3 no foreign DbContext references — rebuild/reconcile
  replay the Stage 23 journal through `IIntegrationEventJournal`).
- Since Stage 31 Крок 4 **no module references another module**: CRM, Delivery and
  Purchasing dropped their Sales/Inventory project references. Cross-module reads go
  through in-process read contracts declared in `ERP.Contracts` (`ICatalogReader` →
  `ERP.Core`, `IOrderReader` → Sales, `IInventoryReader` → Inventory; HTTP swap is
  Stage 32/34). CRM reconcile replays the Stage 23 journal; Delivery mirrors
  shipments through post-commit facts (see Event flow).
- `ERP.IntegrationTests` — HTTP-level tests via `WebApplicationFactory<Program>` on a
  shared Testcontainers PostgreSQL container.
- `ERP.ArchitectureTests` — metadata-only architecture rules (Stage 31 Крок 5,
  xUnit + NetArchTest.Rules): modules never reference each other, module Services
  never touch a foreign DbContext, `ERP.Contracts` stays reference-free with every
  event inheriting `IntegrationEvent`, controllers never touch module `.Data`.
  Fast, no Docker required.
- The solution is `ModuloERP.slnx`, not a `.sln`.

Cross-schema references (`ItemId`, `OrderId`, etc.) are plain integers; do not add FKs
between module schemas. Cross-module side effects flow through MediatR events or
integration-event contracts; since Stage 31 Крок 4 cross-module reads go through the
read contracts above, never through a foreign DbContext. Since Stage 31 Крок 2 (ADR
0003) Finance no longer references Sales: invoice payment facts travel as
`InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent` (Sales consumers apply
them), and Finance keeps its own `CommittedOrders` projection instead of reading
`sales."Orders"`. Since Stage 31 Крок 5 `ERP.ArchitectureTests` enforces these
boundaries: a new cross-module call goes only through `ERP.Contracts` + bus or
HTTP client, never through a `ProjectReference` to a sibling module.

## Setup and run

```bash
docker compose up -d
# Requires dotnet-ef: dotnet tool install --global dotnet-ef
dotnet user-secrets set "DatabaseSettings:Password" "erp_secure_password123" --project ERP.API
dotnet user-secrets set "JwtSettings:Secret" "<32+ random chars>" --project ERP.API
```

`appsettings.json` deliberately leaves the password and JWT secret empty.
`ConfigureDbContext` reads the connection-string template, then overwrites its password
from `DatabaseSettings:Password` and throws at startup if that key is missing. The README
example that sets only `ConnectionStrings:DefaultConnection` is stale.
Since Stage 29 Крок 4 `docker compose up -d` runs the full dev stack — `erp_db` +
containerized `erp_gateway` (host port 5010 — the public entry since the Stage 32
Крок 5 cutover; `erp_api` is internal-only behind it) / `erp_frontend` (4300) +
monitoring (9090/3000);
since Stage 30 Крок 1 it also runs the RabbitMQ broker `erp_rabbitmq` (AMQP 5672,
Management UI 15672 — the `ERP.Messaging` bus composition root landed in Stage 30
Крок 3; the containerized API runs `Messaging__Mode=Dual`);
use `docker compose up -d erp_db` for the database alone.

Apply all eight contexts (migrations are per context; the dev DB is never auto-migrated).
CRM must run before Sales: `ReplaceCustomerInfoWithCrm` backfills `crm` tables.

```bash
dotnet ef database update --context CoreDbContext       --project ERP.Core               --startup-project ERP.API
dotnet ef database update --context InventoryDbContext  --project ERP.Modules.Inventory  --startup-project ERP.API
dotnet ef database update --context CrmDbContext        --project ERP.Modules.CRM        --startup-project ERP.API
dotnet ef database update --context SalesDbContext      --project ERP.Modules.Sales      --startup-project ERP.API
dotnet ef database update --context FinanceDbContext    --project ERP.Modules.Finance    --startup-project ERP.API
dotnet ef database update --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API
dotnet ef database update --context DeliveryDbContext   --project ERP.Modules.Delivery   --startup-project ERP.API
dotnet ef database update --context AnalyticsDbContext  --project ERP.Modules.Analytics  --startup-project ERP.API
```

Since Stage 32 Крок 3 the `InventoryDbContext` commands target the dedicated
`erp_inventory` database (`ConnectionStrings:Inventory`), not `modulo_erp_db`.
On a fresh compose volume `docker/postgres/init/01-databases.sql` creates the
database automatically (init scripts run only on an empty `pgdata`); on an
existing dev volume create it manually first:
`docker exec erp_postgres_db psql -U erp_admin -d postgres -c "CREATE DATABASE erp_inventory;"`.
Without the database, `erp_api`/`erp_inventory` crash-loop on startup.

Add migrations with the same project mapping:
`dotnet ef migrations add <Name> --context <Context> --project <module> --startup-project ERP.API --output-dir Data/Migrations`.

```bash
dotnet run --project ERP.API --launch-profile https       # host dev monolith: http://localhost:5100 (https profile also https://localhost:7100)
dotnet run --project ERP.Gateway --launch-profile https   # https://localhost:7001, http://localhost:5001 (frontend target)
dotnet run --project ERP.Services.Inventory               # extracted Inventory service: http://localhost:5101 (Stage 32 Крок 2; needs RabbitMQ + bus)
cd erp-frontend && npm ci && npm start                    # http://localhost:4200
```

Compose (Stage 32 Крок 5 cutover) publishes `erp_gateway` on `127.0.0.1:5010` (the
public entry; `erp_api` is internal-only) and `erp_inventory` on `127.0.0.1:5101`
for direct probing — the host-dev `ERP.Services.Inventory` run above also binds
`5101`, so the compose container and a host run cannot run at the same time.

`ApiService` reads the runtime API base from `window.__ERP_API_URL__` (`public/config.js`,
rewritten at container start from `ERP_API_URL` — Stage 29 Крок 4) and falls back to the
hard-coded `https://localhost:7001/api`; API CORS only allows `http://localhost:4200` —
for the host dev workflow run gateway's `https` profile (the monolith on `http://localhost:5100`
for the gateway monolith cluster and `ERP.Services.Inventory` on `http://localhost:5101` for
the inventory cluster) or the UI requests fail. The
containerized UI (`:4300`) talks same-origin `/api` through its nginx proxy, so CORS never
applies there.

## Verification

```bash
# Stop any running ERP.API first on Windows: it locks DLLs and breaks the test build.
dotnet test ERP.ArchitectureTests   # fast metadata rules — no Docker needed
dotnet test ERP.IntegrationTests
dotnet test ERP.IntegrationTests --filter FullyQualifiedName~FinanceInvoiceTests

cd erp-frontend
npx ng test --watch=false
npx ng test --watch=false --include src/app/features/sales/pages/order-list/order-list.spec.ts
npx ng test --watch=false --filter "OrderList"
npx ng build
```

`ERP.ArchitectureTests` analyses assembly metadata only — no Docker. Backend
integration tests need Docker running. Frontend tests use Vitest through
`ng test` (not Karma). `.github/workflows/ci.yml` (Stage 29 Крок 4) runs build/test/
docker-build on push and pull requests to `master`; there is still no lint script.
Run the `devops` subagent after changes to CI, containers, nginx, monitoring, or scripts.

### Memory hygiene (local LLM runs on the same machine)

A local LLM shares RAM with the dev stack. `dotnet build`/`dotnet test` spawn
persistent MSBuild/VBCSCompiler servers and test hosts that keep several GB after
the command exits, and `docker compose up` keeps `vmmemWSL` at ~7 GB. An 8.5 GB
spike once dropped free RAM below 1 GB and the RAM guard killed a subagent.

- Run heavy commands **sequentially** — build, then test, then docker build; never
  in parallel, and never launch two build/test subagents at once.
- After every `dotnet build`/`dotnet test` (including inside subagents) run
  `dotnet build-server shutdown`, or pass `-p:UseSharedCompilation=false -m:1`.
  Do not leave background `dotnet`/test-host processes running.
- Do not run `dotnet build`/`dotnet test` while `docker compose up --build` is
  rebuilding.
- `docker compose stop` the stack when it is not actively needed (state persists
  in volumes; `up -d` brings it back). On Windows use
  `Get-CimInstance Win32_OperatingSystem` to check free RAM before heavy jobs and
  free memory before retrying after a RAM-guard abort.

## Data and API gotchas

- Canonical API routes are `/api/v1/...` (Stage 31 Крок 6). The bare `/api/...`
  alias is rewritten onto v1 before routing during the transition period —
  the frontend, the nginx proxy, and the tests all use it deliberately. All
  responses echo `X-Correlation-Id` (client/gateway-supplied or a fresh
  GUID); the id is stamped onto integration events by `EventPublisher`.
  Route→service map: `Docs/Architecture/Api-Route-Ownership.md`.
- PostgreSQL identifiers are PascalCase and quoted (`core."Users"`). Npgsql folds
  unquoted names to lowercase, so keep the existing quoting/casing in queries and
  migrations.
- DateTimes at the API boundary must be UTC (`timestamptz`). Npgsql rejects
  `DateTimeKind.Unspecified` (HTTP 500); use the existing `EnsureUtc` helpers and send
  ISO strings with `Z` from Angular.
- No global `JsonStringEnumConverter`: registration expects numeric `role` (`0` Admin,
  `1` Manager, `2` WarehouseWorker). Check the DTO before mirroring enum shapes in TS.
- New registrations become `PendingApproval` and login returns 403 until activated:
  `UPDATE core."Users" SET "Status" = 'Active' WHERE "Email" = ...`.
  `scripts/seed-test-users.ps1` creates the three role accounts and prints this SQL.
- Integration tests migrate their own throwaway container, so they do **not** catch a
  missing dev-database migration (symptom: HTTP 500 `42703: column ... does not exist`).
- Any entity, DbContext, configuration, migration, or raw-SQL change goes through the
  `db-migrations` subagent review before committing; then apply the new migration to the
  dev DB using the commands above.

## Event flow (easy to break)

- `OrderCreatedEvent` is published **inside** the Sales transaction; the Inventory
  handler decrements stock and its failure rolls the order back.
- `OrderCommittedEvent` / `OrderCancelledCommittedEvent` are published **after** commit
  for Finance. Failures are logged, not returned to the client; missing invoices can be
  regenerated with `POST /api/finance/invoices/sync`. Invoice creation is idempotent per
  order, and cancelling an order does not automatically void its invoice.
- Delivery mirrors shipments onto orders through post-commit facts
  (`ShipmentSyncedIntegrationEvent` / `ShipmentDeliveredIntegrationEvent`, Stage 31
  Крок 4): bus consumers apply them (Dual/Broker), the integration-event bridge feeds
  the MediatR handlers in Sales (InProcess and the Dual MediatR half) — Dual runs both
  halves idempotently (absolute field write + same-status no-op). A failing publish
  never fails the sync response; the delivery `/sync` sweep republishes non-terminal
  shipments. The Shipped transition guard and the `ShippedAt` stamp stay in Sales'
  `UpdateOrderStatusAsync`.
- CRM reconcile (`POST /api/crm/customers/reconcile`) replays the Stage 23 journal
  into `CustomerOrders` (two disjoint passes: committed facts, then status
  transitions); it never writes loyalty rows — discrepancies are reported for a
  manual adjustment. An existing projection's status is only rewritten when the
  journal carried a transition fact for that order (a committed-only fold must not
  roll a live-applied status back).
- A new `INotificationHandler` is only discovered if its assembly is registered in
  `ConfigureMediatR` (`ERP.API/Extensions/MediatRExtension.cs`). New modules need an
  `AssemblyMarker` class for this.
- Changes to `ERP.Contracts`, publishers/consumers, outbox/MassTransit wiring, DI
  registrations, or CQRS read models require the `architect` subagent review before
  committing (alongside `review` and `security` where relevant).

## Adding a module

1. Add the project to `ModuloERP.slnx` and reference it from `ERP.API`.
2. Add a `DbContext` with `HasDefaultSchema("<schema>")` and configurations/migrations
   under `Data/`.
3. Register the context in `DbContextExtension`, add an `XExtension.ConfigureX()` called
   from `Program.cs`, and register validators via `AddValidatorsFromAssemblyContaining`.
4. Add `AssemblyMarker` and register the assembly in `ConfigureMediatR`.
5. Add HTTP tests to `ERP.IntegrationTests` (or delegate them to the `test-writer`
   subagent) and follow the existing test data-isolation patterns. `README.md` still
   shows Finance as a hypothetical new-module example; Finance already exists — use it as
   a reference rather than duplicating it.
6. Add the new csproj to the root `Dockerfile` restore-cache COPY list, then run the
   `db-migrations`, `architect`, `devops`, and `security` subagents on the change.

## Testing quirks

- All test classes in the `integration` collection share one PostgreSQL container and
  one `WebApplicationFactory`. Isolate rows with unique emails/prefixes and assert on
  deltas, not absolute counts.
- `TestFixture` sets both the container connection string and `DatabaseSettings:Password`;
  self-registered test users are approved through `ActivateUserAsync`, not an admin UI.
- Delegate writing new HTTP integration tests or colocated Vitest specs to the
  `test-writer` subagent; it follows these isolation rules and edits only test files.
- The shared fixture runs `Messaging:Mode=InProcess` with the bus disabled: MassTransit
  consumers never run there — contract facts are applied through the journal drain →
  `IntegrationEventBridge` → MediatR handlers (a bridge counterpart is why
  `StockMovementRecordedEvent`/`ShipmentSyncedEvent`/`ShipmentDeliveredEvent` exist).
  Bus-only facts without a bridge counterpart stay pending in the shared suite;
  consumer logic itself is covered by `ConsumerHarnessSupport` harness tests
  (in-memory MassTransit, no broker).
- Stages 1–31 are implemented (Stage 30 merged via PR #20; Stage 31 closed
  2026-12-25 — Крок 1–6 plus the stage-final docs/E2E verification); Stages
  32–38 in `Docs/Stages` are future plans, not implemented behavior.

## Frontend

- Follow `erp-frontend/AGENTS.md` for design-system classes and HTML-`id` naming.
- Angular 21: standalone components, `OnPush`, signals, `inject()`; Ukrainian UI text.
- Go through `ApiService` (`core/services/api.service.ts`), not raw `HttpClient`.
- Feature routes are lazy and mounted under the `authGuard`ed `AppLayout`; specs are
  colocated as `*.spec.ts`.
- After changes under `erp-frontend/`, run the `frontend` subagent before committing;
  delegate new/updated specs to `test-writer`.

## Subagents (`.opencode/opencode.jsonc`)

Use the configured subagents at these points. Reviewers (`review`, `security`, `frontend`,
`db-migrations`, `architect`, `devops`) are read-only. Workers (`test-writer`,
`docs-keeper`) may edit only their owned files: `test-writer` → `*.spec.ts` and
`ERP.IntegrationTests/`; `docs-keeper` → `Docs/`, `README.md`, `README.ua.md`,
`ERP.API.http`, `ARCHITECTURE.md`. Neither touches production code or commits.

| Subagent | Call it after / when | Focus |
| --- | --- | --- |
| `review` | Every completed plan step, before preparing commits | General backend/code review |
| `security` | Auth/permissions, input handling, secrets, events/queues, new endpoints or infra changes | Security audit |
| `frontend` | Any change under `erp-frontend/` | Angular 21, `erp-*` design system, HTML-`id`s, Vitest |
| `db-migrations` | Any entity, DbContext, configuration, migration, or raw-SQL change | EF migrations, PostgreSQL schema, backfill |
| `architect` | `ERP.Contracts`, events/consumers/publishers, outbox/MassTransit, DI registrations, a new module, CQRS read models | Module boundaries, event invariants, lifetimes |
| `devops` | `Dockerfile`, `docker-compose.yml`, CI, nginx, Prometheus/Grafana, health checks, `scripts/`, or a new project in the solution | Infra, secrets hygiene, restore COPY list |
| `test-writer` | Adding/updating HTTP integration tests or colocated Vitest specs | Writes tests only |
| `docs-keeper` | Updating `Docs/STATE.md`, stage-plan checkboxes, READMEs, `ERP.API.http`, `ARCHITECTURE.md` | Updates docs only |

Invocation policy (token-efficient):
- `review` is the only always-on reviewer. Add at most two domain reviewers per step, and only
  for the areas the diff actually touches. Mandatory triggers: `frontend` for `erp-frontend/`,
  `db-migrations` for entities/schema/migrations/raw SQL, `architect` for
  contracts/events/DI/new module, `devops` for Docker/CI/infra/new csproj, `security` for
  auth/input/secrets/queues.
- Skip subagents for trivial changes (typos, comments, formatting) and read-only questions.
- Give each subagent a narrow scope (specific files/module/step), not the whole repository
  diff: every subagent starts with fresh context and pays a fixed cost per call.
- When reading `Docs/STATE.md`, read only `Current work` plus the current-stage section; use
  grep for the rest. Do the same for `AGENTS.md`: only the relevant sections.
- `docs-keeper` and `devops` run on a lighter local model; do not route reasoning-heavy
  reviews there.

## Commits

- **Do not commit without explicit approval.** Prepare the change, summarize exactly what
  will go into the commit, and wait for the user's go-ahead before running `git commit`.
  This applies to every commit, including docs-only and "obvious" ones.
- **Run `review` and the domain subagents for the touched areas before committing a completed plan step.** When a step from
  `Docs/Stages/` is fully implemented, launch the `review` subagent on the changes plus
  `frontend` (if `erp-frontend/` changed), `db-migrations` (schema/migrations/raw SQL),
  `architect` (contracts/events/DI/new module), and `devops` (Docker/CI/infra/new project),
  and address their findings before preparing the commits.
- **Break large changes into small, logical commits — at most 5–10 files per commit.**
  If a task touches more files, split it by layer or concern (e.g. entity + configuration,
  service, controller, tests, docs) and land each slice as its own commit so every commit
  is reviewable and revertable on its own.
- **Number commit messages `{stage}.{step}.{commit}`** when a step lands as several commits
  (e.g. `28.1.1`, `28.1.2`…); a single-commit step may use `{stage}.{step}` (e.g. `28.2`).

## Session handoff
- Check `Docs/STATE.md` at the start of a session if continuing an in-progress stage.
- Before ending a session on a multi-step task, update `Docs/STATE.md` with completed items, modified files, and the next step.
- Delegate documentation updates (`Docs/STATE.md`, stage-plan checkboxes, `README.md` +
  `README.ua.md`, `ERP.API.http`, `ARCHITECTURE.md`) to the `docs-keeper` subagent; check
  its diff to confirm only those files changed.

## Agent working style

- Think deeply about architecture, concurrency, transactions, and edge cases, but write
  thoughts in telegraphic notation (Symbol -> SideEffect -> Check).
- Never paste or quote existing file code inside `<think>` blocks; reference only file:line.
- Do not narrate tool calls before executing them.

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **ModuloERP** (3672 symbols, 7007 relationships, 155 execution flows).

> Index stale? Run `node .gitnexus/run.cjs analyze --index-only` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? Bootstrap with `npx`, `bunx`, or `pnpm dlx` — e.g. `bunx gitnexus@latest analyze` (npm 11 npx crash; #1939).

## Always Do

- **MUST run impact before editing.** Use `impact({target: "symbolName", direction: "upstream"})` or `node .gitnexus/run.cjs impact "symbolName" --direction upstream --repo .`; report callers, processes, and risk. Never substitute grep for graph analysis.
- **MUST analyze graph changes before committing.** Use `detect_changes({scope: "all"})` (MCP) or `node .gitnexus/run.cjs detect-changes --scope all --repo .` (CLI fallback). `partial: true` or `truncated: true` is not a clean check — a zero means unseen, not unaffected; re-run it. For regression review: `detect_changes({scope: "compare", base_ref: "master"})` or `node .gitnexus/run.cjs detect-changes --scope compare --base-ref "master" --repo .`.
- MUST warn on HIGH/CRITICAL `risk` pre-edit; never use `riskSharedAxes` to waive a HIGH/CRITICAL `risk` warning. Compare File/symbol: MCP File omits axes; Graph-RAG expands File.
- **MUST treat `risk: UNKNOWN` as unresolved, not as low.** An empty caller set is not evidence the symbol is unused — it can also mean the callers are not resolvable by the index (plain-object property access, dynamic dispatch, cross-language calls). `impact` pairs `UNKNOWN` with a `riskNote` saying so. Confirm with a text search before treating the symbol as safe to change or delete; do not proceed on the strength of a zero.
- **MUST use `query({search_query: "concept"})` for concepts/flows, `context({name: "symbolName"})` for a named symbol, or `impact` for blast radius, on read-only callers, dependencies, imports, or execution flow.** Graph first; text search only for empty/`UNKNOWN`/literals.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit a function, class, or method before MCP/CLI impact analysis.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis, and never read `UNKNOWN` as an all-clear — it means the walk could not answer, which is the one verdict that requires confirming by other means.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit before MCP/CLI graph change analysis.

## Resources

| Resource | Use for |
| --- | --- |
| `gitnexus://repo/ModuloERP/context` | Codebase overview, check index freshness |
| `gitnexus://repo/ModuloERP/clusters` | All functional areas |
| `gitnexus://repo/ModuloERP/processes` | All execution flows |
| `gitnexus://repo/ModuloERP/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
| --- | --- |
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->
