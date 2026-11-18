# ModuloERP

Modular monolith ERP system built with **.NET + PostgreSQL** (backend) and **Angular + Tailwind CSS** (frontend).

> **Status:** Stages 1–19 from `Docs/Stages` are implemented (backend foundation, Core DB, JWT auth, Angular shell + shared UI layer, Inventory backend + frontend, Auth UI, Sales backend + frontend, MediatR events, testing/audit, inventory refactor, product catalog, stock movements journal, dashboard analytics, user profile + theme settings, profile editing + approval-based registration, Finance module with automatic invoicing, income/expense accounting, net profit, and multi-currency NBU rates).

## Tech Stack

| Layer | Technology |
|---|---|
| Backend | .NET 10 Web API (`ERP.API`) |
| ORM / Migrations | EF Core 10 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10 |
| Database | PostgreSQL 17 (Docker, `postgres:17-alpine`) |
| Auth | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer` 10), BCrypt (`BCrypt.Net-Next` 4.2) |
| Validation | FluentValidation 12 (Inventory + Sales modules) |
| API docs | Swagger (Swashbuckle, JWT Bearer support) |
| Frontend | Angular 21 (standalone components, routing, OnPush + signals, `inject()`), TypeScript 5.9 |
| Styling | Tailwind CSS v4 (CSS-first, `@import "tailwindcss"`, `@tailwindcss/postcss`) + class-based dark theme (`.dark` on `<html>`, persisted in Local Storage) |
| Frontend tests | Vitest via `ng test` (colocated `*.spec.ts`, 207 tests passing at Stage 18 closeout) |
| Backend tests | `ERP.IntegrationTests` — HTTP-level tests over shared Testcontainers PostgreSQL (71 tests passing at Stage 18 closeout) |

## Architecture

Modular monolith. `ERP.API` is the host; business logic lives in module class libraries that reference `ERP.Core`:

```text
ModuloERP/
├── ERP.API/                 # Host: Program.cs, DI extensions, Controllers, Middleware
│   ├── Controllers/         # Auth, Warehouses, Stocks (adjust/transfer/movements), Orders (+ PATCH status), Items, Analytics, Profile
│   ├── Extensions/          # DbContextExtension, IdentityExtension, InventoryExtension, SalesExtension, CatalogExtension, AnalyticsExtension, MediatRExtansion
│   └── Middleware/          # ExceptionHandlingMiddleware (InsufficientStockException → 409, InvalidOrderStatusTransitionException → 409, KeyNotFoundException → 404)
├── ERP.Core/                # CoreDbContext (schema: core), User (+ FirstName/LastName, Status), CoreItem, JWT service, Auth + Profile DTOs, CatalogService, OrderCreatedEvent, OrderCancelledEvent, domain exceptions
│   └── Data/Migrations/     # InitialCore + ItemName255 + AddUserNames + AddUserStatus + RemoveUserName migrations
├── ERP.Modules.Inventory/   # InventoryDbContext (schema: inventory), Warehouse, Stock, StockMovement, validators, service, order event handlers
│   └── Data/Migrations/     # InitialInventory + AddStockMovements migrations
├── ERP.Modules.Sales/       # SalesDbContext (schema: sales), Order/OrderItem (+ nullable WarehouseId, RefundRequired), DTOs, SalesService (status transitions, cancel compensation), validators
│   └── Data/Migrations/     # InitialSales + cancel-compensation migrations
├── ERP.Modules.Analytics/   # Read-only cross-context module (no DbContext of its own): AnalyticsService (summary KPIs, low-stock), DTOs
├── ERP.IntegrationTests/    # HTTP-level tests over shared Testcontainers PostgreSQL (TestFixture, delta-based assertions)
├── erp-frontend/            # Angular app (src/app: core/ [ApiService, auth/theme services, guards, interceptor, error handler], shared/ [ui-*, sort, format, password validators], features/auth + dashboard + inventory + sales + catalog + movements + profile, layout/)
├── docker-compose.yml       # PostgreSQL container (erp_postgres_db)
├── scripts/seed-test-users.ps1, scripts/seed-test-items.sql
└── Docs/                    # ERP_Development_Plan.md + Stages/ step-by-step plans
```

### Database schemas (PostgreSQL, db `modulo_erp_db`)

Identifiers are **PascalCase and quoted** (`core."Users"`), by design — Npgsql folds unquoted names to lowercase, so every query quotes them. Do not "fix" the casing.

| Schema | Tables | Owner |
|---|---|---|
| `core` | `"Users"` (unique email, role/status stored as strings), `"Items"` (universal catalog: SKU `Code` unique, `Name` ≤ 255, `BasePrice` precision 10,2) | `CoreDbContext` |
| `inventory` | `"Warehouses"`, `"Stocks"` (`WarehouseId`, logical `ItemId` → `core."Items"`, `Quantity`), `"StockMovements"` (append-only journal: item, qty delta, type Inbound/Outbound/Transfer, from/to warehouse, `CreatedBy`; warehouse links `Restrict` so history outlives warehouses) | `InventoryDbContext` |
| `sales` | `"Orders"` (string `Status`: New/Paid/Shipped/Cancelled, `jsonb` `CustomerInfo`, `TotalAmount`, `UserId`, nullable `WarehouseId`, `RefundRequired`), `"OrderItems"` (historical `BasePrice` snapshot, cascade delete) | `SalesDbContext` |
| `finance` | `"Invoices"` (`Number` `INV-{yyyy}-{orderId:D6}`, `OrderId`, `CustomerName`, `CustomerInfo` jsonb, `Currency`, `ExchangeRate`, `Subtotal`/`TotalAmount` numeric(14,2), `Status` Issued/Paid/Void/Refunded, `IssuedAt`/`DueAt`/`PaidAt`/`CreatedAt`), `"InvoiceItems"` (ItemId, ItemCode/ItemName, Quantity, UnitPrice/LineTotal, cascade from Invoices), `"FinancialTransactions"` (`Type` Income/Expense, `Category` Sales/Rent/Salary/Purchase/Refund/Other, `Amount`/`AmountBase` numeric(14,2), `Currency`/`ExchangeRate`, `OccurredAt`, `Description`, `InvoiceId?`, `SourceKey?` unique, `CreatedBy`), `"CurrencyRates"` (`CurrencyCode`, `Rate` numeric(18,6), `EffectiveDate` date unique with CurrencyCode, `Source`, `FetchedAt`) | `FinanceDbContext` |

Cross-module references are logical (e.g. `Stock.ItemId` / `StockMovement.ItemId` → `core_items.Id`, resolved via LINQ read-joins in `InventoryService`/`AnalyticsService`), not FK constraints — modules stay loosely coupled.

## Implemented so far (Stages 1–18)

| Stage | What was built |
|---|---|
| 1. Backend init | Solution + 4 projects, NuGet packages, `docker-compose.yml`, connection string, per-module `DbContext` with `HasDefaultSchema(...)`, DI registration, Swagger boot |
| 2. Core DB | `User` (+ `UserRole`: Admin, Manager, WarehouseWorker), `CoreItem` entities, Fluent API config (length limits, unique indexes, `HasConversion<string>()`, price precision), `InitialCore` migration |
| 3. Auth | `JwtSettings` config, `IJwtTokenService`/`JwtTokenService` (claims: sub, email, name, role; HMAC-SHA256), `AddAuthentication().AddJwtBearer()` + `UseAuthentication()/UseAuthorization()`, `RegisterRequestDto`/`LoginRequestDto`/`AuthResponseDto`, `AuthController` (`register`/`login` with BCrypt), RBAC test endpoints (`/user-test`, `/admin-only`) |
| 4. Angular + Tailwind shell | `erp-frontend` (standalone + routing), Tailwind v4, folder structure (`core/`, `shared/`, `features/`, `layout/`), `sidebar` / `header` / `app-layout` components, routing via `AppLayout` + `dashboard` |
| 5. Shared frontend layer | `ApiService` (`http://localhost:5001/api` + get/post/put/delete), functional `authInterceptor` (adds `Authorization: Bearer <token>`), standalone `ui-button` (variants, loading spinner), `ui-table` (configurable columns), `ui-modal` (`isOpen`/`isOpenChange`), `ui-input` (Reactive Forms, validation errors) |
| 6. Inventory backend | `Warehouse` / `Stock` entities, FluentValidation (`CreateWarehouseValidator`, `UpdateStockValidator`), `WarehouseDto` / `StockDto` / `AdjustStockDto`, `InitialInventory` migration, `IInventoryService`/`InventoryService` (`GetStocksByWarehouseAsync`, `AdjustStockAsync` with read-join to Core for item names), `WarehousesController` + `StocksController` with role guards |
| 7. Inventory frontend | `InventoryService` (via `ApiService`), `INVENTORY_ROUTES` lazy chunk, `WarehouseList` + `StockManagement` pages (manual ItemId entry — no catalog endpoint), sidebar `📦 Складський облік`, route titles via `withComponentInputBinding()`; manual E2E passed (201 warehouse, stock adjust + list) |
| 8. Auth UI | `auth.models`, `AuthService` (raw JWT in `erp_auth_token` + user JSON, `redirectAfterAuth()`), `authGuard`/`guestGuard`, `isHttpError` util, `AuthCard` wrapper, login/register pages, live header (display name + logout); 19 spec files / 38 tests green; manual E2E passed (register → role redirect → logout clears session) |
| 9. Sales backend | `Order`/`OrderItem`/`OrderStatus`, `CreateOrderDto` (+ `Dictionary<string,string> CustomerInfo`, `WarehouseId`) / `OrderDetailsDto`, `SalesDbContext` + `InitialSales` (`jsonb`, string status, `numeric(10,2)`, cascade), `ISalesService`/`SalesService` (transaction, historical `BasePrice`, deduped totals, publishes `OrderCreatedEvent`), `OrdersController` (`[Authorize]`, `ValidationProblem`, paged list + details), `CreateOrderValidator` (phone key required case-insensitive, warehouse required); closeout E2E proved historical pricing (catalog 1500→9999, stored order total stays 4500) |
| 10. MediatR events | MediatR 14.2.0 across Core/API/Sales/Inventory, `ConfigureMediatR` assembly scanning, immutable `OrderCreatedEvent` record in `ERP.Core/Events`, publish inside the sales transaction (handler failure ⇒ rollback), `OrderCreatedEventHandler` in Inventory (decrement or throw `InsufficientStockException` → 409); live E2E: stock 10→7 on sale, 100-unit order → 409 with stock unchanged and zero new order rows |
| 11. Sales frontend | `CatalogItemDto`/`CatalogService` + `GET /api/items` (read-only catalog for price lookups), `SalesService` (via `ApiService`: `getOrders()`/`getOrder()`/`createOrder()`/`getCatalogItems()`), `SALES_ROUTES` lazy chunk (`/sales` → `OrderList`, `/sales/create` → `OrderCreate`), `OrderCreate` (typed `FormBuilder` form: warehouse picker, customer name/phone, `FormArray` item rows with catalog dropdown + per-warehouse availability hints + zero-stock options disabled, live total via `valueChanges`, Ukrainian 409 message; rows `track $index` per NG0956), `OrderList` (`UiTable`: number/date/phone/sum/status-label columns, "+ Нове замовлення" → `/sales/create`), sidebar `💰 Продажі`; 22 spec files / 46 tests green; manual E2E passed (3-row order → redirect → history shows new row) |
| 12. Testing/audit | `ERP.IntegrationTests` over shared Testcontainers PostgreSQL (`TestFixture`, delta-based assertions), audit logging of MediatR events (`[Audit]` lines), refactor pass |
| 13. Inventory refactor | Warehouse CRUD end-to-end (PUT/DELETE + table + accordion + transfer dialog), order status flow (`PATCH /api/orders/{id}/status`, Admin/Manager only, `InvalidOrderStatusTransitionException` → 409), cancel compensation (nullable `Order.WarehouseId` + `RefundRequired` + `OrderCancelledEvent` in one Sales transaction: Paid→Cancelled returns stock + refund flag, Shipped→Cancelled forbidden), order list with expandable rows, cancelled-visible-by-default + filter, hand-rolled phone mask, shared `formatMoney`/`formatPhone`/`sort`, `UiTable` `align`, header page title from route `title` |
| 14. Product catalog | `POST /api/items` (plain `[Authorize]` so warehouse workers can quick-create; `ItemName255` migration) + `/catalog` page with sortable `UiTable` + quick-create mini-form in the stock operation modal (create-and-receive in one flow) |
| 15. Stock movements | `StockMovement` journal entity (`AddStockMovements` migration) + logging in adjust/transfer/order-created/order-cancelled handlers (`CreatedBy` from `User.Identity.Name`; order-driven rows use `"Замовлення #id"`) + `GET /api/stocks/movements` (paged, warehouse/type/date filters, newest-first, transfer matches either leg) + `/movements` journal page (filters + pager + In/Out/Transfer badges) |
| 16. Dashboard analytics | `ERP.Modules.Analytics` read-only module + `GET /api/analytics/summary` (items/warehouses/active-orders-this-month KPIs) + `GET /api/analytics/low-stock?threshold=5` (thinnest-first, Core/Inventory read-joins) + dashboard wired to live data (KPI cards with skeleton loaders + inline errors, warnings table with red `bg-red-50` zero-stock rows via additive `UiTable.rowClass`, quantity right-aligned like catalog prices); 43 backend / 160 frontend tests green |
| 17. User profile & settings | `GET /api/profile/me` (id from JWT; `Email`/`FirstName`/`LastName`/`Role`/`CreatedAt`; names added to `User` via `AddUserNames`) + `POST /api/profile/change-password` (FluentValidation: ≥ 8 chars, digit, special char, matching confirmation; old password verified with BCrypt; `CurrentPassword` validation error on mismatch) + header account dropdown (CDK overlay: «Мій профіль» / «Вийти») + lazy `/profile` page (read-only personal card with Ukrainian role badge, password form with mirrored client validation and success toast, light/dark theme via `ThemeService` persisted in `localStorage`); 53 backend / 192 frontend tests green |
| 18. Profile enhancements & registration approval | Theme switcher moved into the header account menu; password form collapsed into an accordion; profile page edits first/last name and email via `PUT /api/profile/update-info` (names required, save disabled until a real change, header full name synced); changing email requires the current password, verified with BCrypt **before** the uniqueness check; registration requires first/last name and stores new accounts as `PendingApproval` (`AddUserStatus` migration keeps existing users `Active`), returns `202` without a token and blocks login with `403` until an administrator activates the account; `Username` removed entirely (`RemoveUserName` backfills `FirstName`, JWT name claim/display name now use `FirstName LastName`, legacy sessions migrate on load); 71 backend / 209 frontend tests green |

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
dotnet ef database update --context CoreDbContext       --project ERP.Core               --startup-project ERP.API
dotnet ef database update --context InventoryDbContext  --project ERP.Modules.Inventory  --startup-project ERP.API
dotnet ef database update --context SalesDbContext      --project ERP.Modules.Sales      --startup-project ERP.API
dotnet ef database update --context FinanceDbContext    --project ERP.Modules.Finance    --startup-project ERP.API
dotnet ef database update --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API
```

Verify in pgAdmin/DBeaver: schemas `core` (`"Users"`, `"Items"`), `inventory` (`"Warehouses"`, `"Stocks"`, `"StockMovements"`), `sales` (`"Orders"`, `"OrderItems"`) plus `__EFMigrationsHistory`. `ERP.Modules.Analytics` has no context of its own (read-only queries over the three above).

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

Login/register pages (behind `guestGuard`) + inventory pages (behind `authGuard`); the header shows the live user with logout. `ApiService` points at `https://localhost:7001/api` and `authInterceptor` attaches the token automatically. `scripts/seed-test-users.ps1` seeds test accounts (`admin/manager/worker@erp.local`); new accounts are created as `PendingApproval` and must be activated before login (`UPDATE core."Users" SET "Status" = 'Active' WHERE "Email" = ...`).

### 6. Run the tests

```bash
# Backend (stop a running ERP.API first — it locks DLLs and breaks the build)
dotnet test ERP.IntegrationTests
# Frontend
cd erp-frontend && npx ng test --watch=false && npx ng build
```

## API Reference

Base URL: `http://localhost:5001`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/api/auth/register` | — | `{ firstName, lastName, email, password, role }` (names required; `role`: 0=Admin, 1=Manager, 2=WarehouseWorker) → `202 { firstName, lastName, email, role, status }` **without a token**; creates a `PendingApproval` user (BCrypt hash), email must be unique |
| POST | `/api/auth/login` | — | `{ email, password }` → `{ token, firstName, lastName, email, role }`; `403` while the account is `PendingApproval` |
| GET | `/api/warehouses` | Admin, Manager | List warehouses |
| GET | `/api/warehouses/{id}` | Admin, Manager | Warehouse by id |
| POST | `/api/warehouses` | Admin, Manager | Create warehouse (validated: name 3–100 chars) |
| PUT | `/api/warehouses/{id}` | Admin, Manager | Update warehouse |
| DELETE | `/api/warehouses/{id}` | Admin, Manager | Delete warehouse (blocked while stock rows reference it) |
| GET | `/api/stocks/{warehouseId}` | Admin, Manager, WarehouseWorker | Stock rows with item names/codes (Core join) |
| POST | `/api/stocks/adjust` | Admin, Manager, WarehouseWorker | `{ warehouseId, itemId, quantity }` — creates row or adjusts quantity (quantity ≥ 0); writes an Inbound/Outbound journal row |
| POST | `/api/stocks/transfer` | Admin, Manager | Move quantity between warehouses; writes a Transfer journal row |
| GET | `/api/stocks/movements` | any authenticated | Stock journal (paged; `warehouseId`/`type`/`from`/`to` filters, newest-first; transfers match either leg) |
| POST | `/api/orders` | any authenticated | `{ warehouseId, customerInfo: { phone, ... }, items: [{ itemId, quantity }] }` → 201 with totals; phone required (case-insensitive key), prices snapshotted historically, stock decremented via event (409 on insufficient stock, order rolled back) |
| GET | `/api/orders` | any authenticated | Order history (paged, cancelled visible by default + status filter; includes items) |
| GET | `/api/orders/{id}` | any authenticated | Order details by id |
| PATCH | `/api/orders/{id}/status` | Admin, Manager | Status transition (Paid→Cancelled returns stock + sets refund flag, Shipped→Cancelled forbidden → 409) |
| GET | `/api/items` | any authenticated | Catalog for the order builder (id, code, name, basePrice) |
| POST | `/api/items` | any authenticated | Create catalog item (quick-create from the stock modal) |
| GET | `/api/analytics/summary` | any authenticated | Dashboard KPIs: items count, warehouses count, active orders this month |
| GET | `/api/analytics/low-stock?threshold=5` | any authenticated | Positions with `quantity <= threshold` (default 5), thinnest-first, with item/warehouse names |
| GET | `/api/finance/invoices` | Admin,Manager | List invoices (filters: status, from, to, page, pageSize) |
| GET | `/api/finance/invoices/{id}` | Admin,Manager | Invoice details |
| GET | `/api/finance/invoices/{id}/items` | Admin,Manager | Invoice line items |
| PATCH | `/api/finance/invoices/{id}/status` | Admin,Manager | Change status (Issued → Paid | Void) |
| POST | `/api/finance/invoices/sync` | Admin,Manager | Generate missing invoices from `sales.Orders` |
| GET | `/api/finance/transactions` | Admin,Manager | List financial transactions (filters: type, category, from, to, page, pageSize) |
| POST | `/api/finance/transactions` | Admin,Manager | Manual income/expense transaction |
| GET | `/api/finance/transactions/{id}` | Admin,Manager | Transaction details |
| GET | `/api/finance/summary` | Admin,Manager | Period summary: income, expenses, net profit, invoices issued/paid/unpaid |
| GET | `/api/finance/rates` | Admin,Manager | Currency rates list (currency, rate, effective date) |
| GET | `/api/finance/rates/{currencyCode}` | Admin,Manager | Rate for currency on date |
| POST | `/api/finance/rates/refresh` | Admin,Manager | Refresh rates from NBU |
| GET | `/api/profile/me` | any authenticated | Current user profile (`email`, `firstName`, `lastName`, numeric `role`, `createdAt`) |
| PUT | `/api/profile/update-info` | any authenticated | `{ firstName, lastName, email, currentPassword? }` → updated profile; names are required; `currentPassword` is required only when the email changes (verified before the uniqueness check) |
| POST | `/api/profile/change-password` | any authenticated | `{ currentPassword, newPassword, confirmNewPassword }` → 200; validation error with `CurrentPassword` key when the old password is wrong; new password ≥ 8 chars with a digit and a special character |
| GET | `/user-test` | any authenticated | RBAC smoke test (Stage 3.7) |
| GET | `/admin-only` | Admin | RBAC smoke test (Stage 3.7) |

Typical smoke flow in Swagger: `register` → activate the `PendingApproval` account in the database → `login` (copy token) → Authorize → `POST /api/warehouses` → `POST /api/stocks/adjust` → `GET /api/stocks/{warehouseId}` → `POST /api/orders` → `GET /api/orders`. `scripts/seed-test-items.sql` can seed test catalog items.

## Configuration Notes

- Backend ports (`ERP.API/Properties/launchSettings.json`): http `5001`, https `7001`. Frontend `ApiService` uses the https profile (`https://localhost:7001/api`).
- DI is organized via extension methods (`ConfigureDbContext`, `ConfigureSwagger`, `ConfigureIdentity`, `ConfigureInventory`, `ConfigureSales`, `ConfigureCatalog`, `ConfigureAnalytics`, `ConfigureMediatR`) + global `ExceptionHandlingMiddleware` (maps `InsufficientStockException` → 409, `InvalidOrderStatusTransitionException` → 409, `KeyNotFoundException` → 404).
- Tailwind v4: no `tailwind.config.js`; detection is automatic, styles via `@import "tailwindcss"` in `src/styles.css` and `@tailwindcss/postcss` in `.postcssrc.json`.
- DateTimes crossing the API boundary must be UTC (`timestamptz`): backend normalizes with `EnsureUtc`, frontend sends UTC ISO with `Z` (Npgsql rejects `Unspecified`-kind values with HTTP 500).
- New migrations must be applied to the dev database manually (`dotnet ef database update ...`); integration tests migrate their own throwaway container, so they will **not** catch a missing dev-DB migration (symptom: HTTP 500 `42703: column ... does not exist`).
- Test env quirks: stop a stale `ERP.API` process before `dotnet test` (it locks DLLs and breaks the build); stale 401s or stale lazy chunks are fixed by backend restart + hard refresh. Integration tests share one Testcontainers PostgreSQL container — isolate rows by unique prefixes and assert on deltas.
- Frontend conventions: OnPush + signals + `inject()`, `ApiService` over raw `HttpClient`, camelCase TS mirroring C# DTOs, Ukrainian UI/messages, `withComponentInputBinding()`, specs colocated with new files.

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

- **Microservices migration (Stage 30–38):** see `Docs/Stages/Microservices-Migration-Roadmap.md` — RabbitMQ + MassTransit, database-per-service, API gateway, order saga, Docker Compose, Kubernetes, observability/security, cutover and monolith decommissioning
- Extension ideas (CRM, HR, additional Finance features) — `Docs/Як можна розширити цей проєкт надалі.txt`

## Docs

- `Docs/ERP_Development_Plan.md` — high-level 12-stage plan (Ukrainian)
- `Docs/Stages/` — detailed per-stage checklists (Stages 1–19 implemented, Stages 20–29 planned features, Stages 30–38 microservices migration)
- `Docs/Stages/Microservices-Migration-Roadmap.md` — index and strategy for the Stage 30–38 migration
- `Docs/Як можна розширити цей проєкт надалі.txt` — future extension ideas
