# ModuloERP

Modular monolith ERP system built with **.NET + PostgreSQL** (backend) and **Angular + Tailwind CSS** (frontend).

> **Status:** Stages 1–11 from `Docs/Stages` are implemented (backend foundation, Core DB, JWT auth, Angular shell + shared UI layer, Inventory backend + frontend, Auth UI, Sales backend, MediatR events, catalog endpoint, Sales frontend). Stage 12 (testing/audit) is planned, not yet implemented.

## Tech Stack

| Layer | Technology |
|---|---|
| Backend | .NET 10 Web API (`ERP.API`) |
| ORM / Migrations | EF Core 10 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10 |
| Database | PostgreSQL 17 (Docker, `postgres:17-alpine`) |
| Auth | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer` 10), BCrypt (`BCrypt.Net-Next` 4.2) |
| Validation | FluentValidation 12 (Inventory + Sales modules) |
| API docs | Swagger (Swashbuckle, JWT Bearer support) |
| Frontend | Angular 21 (standalone components, routing), TypeScript 5.9 |
| Styling | Tailwind CSS v4 (CSS-first, `@import "tailwindcss"`, `@tailwindcss/postcss`) |
| Frontend tests | Vitest (22 spec files, 46 tests passing at Stage 11 closeout) |

## Architecture

Modular monolith. `ERP.API` is the host; business logic lives in module class libraries that reference `ERP.Core`:

```text
ModuloERP/
├── ERP.API/                 # Host: Program.cs, DI extensions, Controllers, Middleware
│   ├── Controllers/         # AuthController, WarehousesController, StocksController, OrdersController, ItemsController
│   ├── Extensions/          # DbContextExtension, IdentityExtension, InventoryExtension, SalesExtension, CatalogExtension, MediatRExtansion
│   └── Middleware/          # ExceptionHandlingMiddleware (InsufficientStockException → 409)
├── ERP.Core/                # CoreDbContext (schema: core), User, CoreItem, JWT service, Auth DTOs, CatalogService, OrderCreatedEvent, InsufficientStockException
│   └── Data/Migrations/     # InitialCore migration
├── ERP.Modules.Inventory/   # InventoryDbContext (schema: inventory), Warehouse, Stock, validators, service, OrderCreatedEventHandler
│   └── Data/Migrations/     # InitialInventory migration
├── ERP.Modules.Sales/       # SalesDbContext (schema: sales), Order/OrderItem, DTOs, SalesService (publishes OrderCreatedEvent), validators
│   └── Data/Migrations/     # InitialSales migration
├── erp-frontend/            # Angular app (src/app: core/ [auth service, guards, interceptor], shared/ui, features/auth + features/inventory + features/sales, layout/)
├── docker-compose.yml       # PostgreSQL container (erp_postgres_db)
├── scripts/seed-test-users.ps1, scripts/seed-test-items.sql
└── Docs/                    # ERP_Development_Plan.md + Stages/ step-by-step plans
```

### Database schemas (PostgreSQL, db `modulo_erp_db`)

Identifiers are **PascalCase and quoted** (`core."Users"`), by design — Npgsql folds unquoted names to lowercase, so every query quotes them. Do not "fix" the casing.

| Schema | Tables | Owner |
|---|---|---|
| `core` | `"Users"` (unique email, role stored as string), `"Items"` (universal catalog: SKU `Code` unique, `BasePrice` precision 10,2) | `CoreDbContext` |
| `inventory` | `"Warehouses"`, `"Stocks"` (`WarehouseId`, logical `ItemId` → `core."Items"`, `Quantity`) | `InventoryDbContext` |
| `sales` | `"Orders"` (string `Status`, `jsonb` `CustomerInfo`, `TotalAmount`, `UserId`), `"OrderItems"` (historical `BasePrice` snapshot, cascade delete) | `SalesDbContext` |

Cross-module references are logical (e.g. `Stock.ItemId` → `core_items.Id`, resolved via LINQ read-join in `InventoryService`), not FK constraints — modules stay loosely coupled.

## Implemented so far (Stages 1–11)

| Stage | What was built |
|---|---|
| 1. Backend init | Solution + 4 projects, NuGet packages, `docker-compose.yml`, connection string, per-module `DbContext` with `HasDefaultSchema(...)`, DI registration, Swagger boot |
| 2. Core DB | `User` (+ `UserRole`: Admin, Manager, WarehouseWorker), `CoreItem` entities, Fluent API config (length limits, unique indexes, `HasConversion<string>()`, price precision), `InitialCore` migration |
| 3. Auth | `JwtSettings` config, `IJwtTokenService`/`JwtTokenService` (claims: sub, email, name, role; HMAC-SHA256), `AddAuthentication().AddJwtBearer()` + `UseAuthentication()/UseAuthorization()`, `RegisterRequestDto`/`LoginRequestDto`/`AuthResponseDto`, `AuthController` (`register`/`login` with BCrypt), RBAC test endpoints (`/user-test`, `/admin-only`) |
| 4. Angular + Tailwind shell | `erp-frontend` (standalone + routing), Tailwind v4, folder structure (`core/`, `shared/`, `features/`, `layout/`), `sidebar` / `header` / `app-layout` components, routing via `AppLayout` + `dashboard` |
| 5. Shared frontend layer | `ApiService` (`http://localhost:5001/api` + get/post/put/delete), functional `authInterceptor` (adds `Authorization: Bearer <token>`), standalone `ui-button` (variants, loading spinner), `ui-table` (configurable columns), `ui-modal` (`isOpen`/`isOpenChange`), `ui-input` (Reactive Forms, validation errors) |
| 6. Inventory backend | `Warehouse` / `Stock` entities, FluentValidation (`CreateWarehouseValidator`, `UpdateStockValidator`), `WarehouseDto` / `StockDto` / `AdjustStockDto`, `InitialInventory` migration, `IInventoryService`/`InventoryService` (`GetStocksByWarehouseAsync`, `AdjustStockAsync` with read-join to Core for item names), `WarehousesController` + `StocksController` with role guards |
| 7. Inventory frontend | `InventoryService` (via `ApiService`), `INVENTORY_ROUTES` lazy chunk, `WarehouseList` + `StockManagement` pages (manual ItemId entry — no catalog endpoint), sidebar `📦 Складський облік`, route titles via `withComponentInputBinding()`; manual E2E passed (201 warehouse, stock adjust + list) |
| 8. Auth UI | `auth.models`, `AuthService` (raw JWT in `erp_auth_token` + user JSON, `redirectAfterAuth()`), `authGuard`/`guestGuard`, `isHttpError` util, `AuthCard` wrapper, login/register pages, live header (username + logout); 19 spec files / 38 tests green; manual E2E passed (register → role redirect → logout clears session) |
| 9. Sales backend | `Order`/`OrderItem`/`OrderStatus`, `CreateOrderDto` (+ `Dictionary<string,string> CustomerInfo`, `WarehouseId`) / `OrderDetailsDto`, `SalesDbContext` + `InitialSales` (`jsonb`, string status, `numeric(10,2)`, cascade), `ISalesService`/`SalesService` (transaction, historical `BasePrice`, deduped totals, publishes `OrderCreatedEvent`), `OrdersController` (`[Authorize]`, `ValidationProblem`, paged list + details), `CreateOrderValidator` (phone key required case-insensitive, warehouse required); closeout E2E proved historical pricing (catalog 1500→9999, stored order total stays 4500) |
| 10. MediatR events | MediatR 14.2.0 across Core/API/Sales/Inventory, `ConfigureMediatR` assembly scanning, immutable `OrderCreatedEvent` record in `ERP.Core/Events`, publish inside the sales transaction (handler failure ⇒ rollback), `OrderCreatedEventHandler` in Inventory (decrement or throw `InsufficientStockException` → 409); live E2E: stock 10→7 on sale, 100-unit order → 409 with stock unchanged and zero new order rows |
| 11. Sales frontend | `CatalogItemDto`/`CatalogService` + `GET /api/items` (read-only catalog for price lookups), `SalesService` (via `ApiService`: `getOrders()`/`getOrder()`/`createOrder()`/`getCatalogItems()`), `SALES_ROUTES` lazy chunk (`/sales` → `OrderList`, `/sales/create` → `OrderCreate`), `OrderCreate` (typed `FormBuilder` form: warehouse picker, customer name/phone, `FormArray` item rows with catalog dropdown + per-warehouse availability hints + zero-stock options disabled, live total via `valueChanges`, Ukrainian 409 message; rows `track $index` per NG0956), `OrderList` (`UiTable`: number/date/phone/sum/status-label columns, "+ Нове замовлення" → `/sales/create`), sidebar `💰 Продажі`; 22 spec files / 46 tests green; manual E2E passed (3-row order → redirect → history shows new row) |

## Getting Started

### Prerequisites

- .NET 10 SDK (includes `dotnet-ef` global tool: `dotnet tool install --global dotnet-ef`)
- Node.js + Angular CLI 21 (`npm i -g @angular/cli`)
- Docker Compose (for PostgreSQL)

### 1. Start the database

```bash
docker compose up -d
```

Container `erp_postgres_db`, db `modulo_erp_db`, user `erp_admin`, host port `5432`.

### 2. Configure secrets (required)

`appsettings.json` ships with **empty** `ConnectionStrings:DefaultConnection` password and `JwtSettings:Secret`. Do not commit real values — use User Secrets (secret id is already in `ERP.API.csproj`):

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=modulo_erp_db;Username=erp_admin;Password=<your_password>" --project ERP.API
dotnet user-secrets set "JwtSettings:Secret" "<long_random_secret_min_32_chars>" --project ERP.API
```

`JwtSettings:Issuer` (`ModuloERP.API`), `Audience` (`ModuloERP.Angular`), `ExpiryInMinutes` (60) already have defaults in `appsettings.json`.

### 3. Apply migrations

```bash
dotnet ef database update --context CoreDbContext --project ERP.Core --startup-project ERP.API
dotnet ef database update --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.API
dotnet ef database update --context SalesDbContext --project ERP.Modules.Sales --startup-project ERP.API
```

Verify in pgAdmin/DBeaver: schemas `core` (`"Users"`, `"Items"`), `inventory` (`"Warehouses"`, `"Stocks"`), `sales` (`"Orders"`, `"OrderItems"`) plus `__EFMigrationsHistory`.

### 4. Run the backend

```bash
dotnet run --project ERP.API --launch-profile https
```

- API (http profile): `http://localhost:5001`
- Swagger: `http://localhost:5001/swagger` (paste JWT via the Authorize button; `Bearer ` prefix is added automatically)

### 5. Run the frontend

```bash
cd erp-frontend
npm install
npm start   # ng serve → http://localhost:4200
```

Login/register pages (behind `guestGuard`) + inventory pages (behind `authGuard`); the header shows the live user with logout. `ApiService` points at `http://localhost:5001/api` and `authInterceptor` attaches the token automatically. `scripts/seed-test-users.ps1` seeds test accounts (`admin/manager/worker@erp.local`).

## API Reference

Base URL: `http://localhost:5001`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/api/auth/register` | — | `{ username, email, password, role }` (`role`: 0=Admin, 1=Manager, 2=WarehouseWorker) → creates user (BCrypt hash), email must be unique |
| POST | `/api/auth/login` | — | `{ email, password }` → `{ token, username, role }` |
| GET | `/api/warehouses` | Admin, Manager | List warehouses |
| GET | `/api/warehouses/{id}` | Admin, Manager | Warehouse by id |
| POST | `/api/warehouses` | Admin, Manager | Create warehouse (validated: name 3–100 chars) |
| GET | `/api/stocks/{warehouseId}` | Admin, Manager, WarehouseWorker | Stock rows with item names/codes (Core join) |
| POST | `/api/stocks/adjust` | Admin, Manager, WarehouseWorker | `{ warehouseId, itemId, quantity }` — creates row or adjusts quantity (quantity ≥ 0) |
| POST | `/api/orders` | any authenticated | `{ warehouseId, customerInfo: { phone, ... }, items: [{ itemId, quantity }] }` → 201 with totals; phone required (case-insensitive key), prices snapshotted historically, stock decremented via event (409 on insufficient stock, order rolled back) |
| GET | `/api/orders` | any authenticated | Order history (paged) |
| GET | `/api/orders/{id}` | any authenticated | Order details by id |
| GET | `/api/items` | any authenticated | Catalog for the order builder (id, code, name, basePrice) |
| GET | `/user-test` | any authenticated | RBAC smoke test (Stage 3.7) |
| GET | `/admin-only` | Admin | RBAC smoke test (Stage 3.7) |

Typical smoke flow in Swagger: `register` → `login` (copy token) → Authorize → `POST /api/warehouses` → `POST /api/stocks/adjust` → `GET /api/stocks/{warehouseId}` → `POST /api/orders` → `GET /api/orders`. `scripts/seed-test-items.sql` can seed test catalog items.

## Configuration Notes

- Backend ports (`ERP.API/Properties/launchSettings.json`): http `5001`, https `7001`.
- Frontend API base URL: `erp-frontend/src/app/core/services/api.service.ts` (`http://localhost:5001/api`).
- DI is organized via extension methods (`ConfigureDbContext`, `ConfigureSwagger`, `ConfigureIdentity`, `ConfigureInventory`, `ConfigureSales`, `ConfigureMediatR`) + global `ExceptionHandlingMiddleware` (maps `InsufficientStockException` → 409, `KeyNotFoundException` → 404).
- Tailwind v4: no `tailwind.config.js`; detection is automatic, styles via `@import "tailwindcss"` in `src/styles.css` and `@tailwindcss/postcss` in `.postcssrc.json`.

## Adding a new module (developer guide)

Example: adding `ERP.Modules.Finance` for invoices and profit tracking.

### Backend

1. **Scaffold the project** (same packages as the other modules: EF Core 10.0.12, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3, MediatR 14.2.0):
   ```bash
   dotnet new classlib -o ERP.Modules.Finance
   dotnet sln add ERP.Modules.Finance/ERP.Modules.Finance.csproj
   dotnet add ERP.Modules.Finance/ERP.Modules.Finance.csproj reference ERP.Core/ERP.Core.csproj
   ```
2. **DbContext + entities.** Create `FinanceDbContext : DbContext` with `HasDefaultSchema("finance")`, entities + Fluent API configurations (length limits, unique indexes, `numeric(10,2)` for money — mirror `OrderConfiguration`). Keep **PascalCase quoted identifiers** (`finance."Invoices"`), like the other schemas. Cross-module references stay **logical** (plain `ItemId`/`OrderId` ints, no FK constraints) — modules communicate via events, not joins.
3. **Register the context** in `ERP.API/Extensions/DbContextExtension.cs` (same connection-string + `DatabaseSettings:Password` pattern) and add a `FinanceExtension.ConfigureFinance()` for services, called from `Program.cs`.
4. **Migrate** (per-module migrations, same as Core/Inventory/Sales):
   ```bash
   dotnet ef migrations add InitialFinance --context FinanceDbContext --project ERP.Modules.Finance --startup-project ERP.API --output-dir Data/Migrations
   dotnet ef database update --context FinanceDbContext --project ERP.Modules.Finance --startup-project ERP.API
   ```
5. **Subscribe to existing events.** To accrue profit on every sale, add `EventHandlers/OrderProfitHandler.cs` implementing `INotificationHandler<OrderCreatedEvent>` (MediatR). Add an `AssemblyMarker` class in the project root and include its assembly in `ConfigureMediatR()` — the handler is discovered automatically, no Sales/Inventory code changes. To publish your own events, add an immutable record in `ERP.Core/Events` and `Publish` it inside your transaction (handler failure rolls the publisher back, same as Sales). Every event is audit-logged automatically (`[Audit]` lines, Stage 12.1).
6. **Controller + validation.** Add e.g. `InvoicesController` (`[Authorize(Roles = "Admin,Manager")]`), FluentValidation validators registered via `AddValidatorsFromAssemblyContaining`, domain errors as exceptions mapped in `ExceptionHandlingMiddleware` (add a `switch` arm if you introduce a new exception type — see `InsufficientStockException` → 409).
7. **Test.** Add HTTP-level tests in `ERP.IntegrationTests` (same collection shares the throwaway PostgreSQL container): seed → act → assert rows. Run `dotnet test ERP.IntegrationTests`.

### Frontend

1. **Scaffold** (flat naming, standalone):
   ```bash
   cd erp-frontend
   npx ng g c features/finance/pages/invoice-list --standalone
   npx ng g s features/finance/services/finance
   ```
2. **Models + service.** `features/finance/models/finance.models.ts` mirroring the backend DTOs (camelCase, numeric enums — check for `JsonStringEnumConverter` first). Service via `inject(ApiService)`, never raw `HttpClient`.
3. **Lazy route.** `features/finance/finance.routes.ts` with Ukrainian `title`s, wired in `app.routes.ts` under the `authGuard`ed `AppLayout` via `loadChildren`. Confirm the lazy chunk appears in `npx ng build` output.
4. **Menu.** Add the link + emoji in `layout/sidebar/sidebar.html` (see `💰 Продажі`).
5. **Forms.** Typed `FormBuilder` forms, `UiInput`/`UiButton`, `FormArray` rows tracked by `$index` (never by object identity — see the 11.x NG0956 fix). Unhandled errors surface as toasts automatically via `GlobalErrorHandler`; add inline `saveError`/`loadError` signals for expected failures.
6. **Test.** Colocated `*.spec.ts` stubs (services stubbed with `of(...)`), `npx ng test` stays green.

## Roadmap (not implemented yet)

- Stage 12: Integration tests (transactional rollback), refactor, docs for CRM/HR/Finance modules

## Docs

- `Docs/ERP_Development_Plan.md` — high-level 12-stage plan (Ukrainian)
- `Docs/Stages/` — detailed per-stage checklists (Stages 1–11 checked off)
- `Docs/Як можна розширити цей проєкт надалі.txt` — future extension ideas
