# ModuloERP

Modular monolith ERP system built with **.NET + PostgreSQL** (backend) and **Angular + Tailwind CSS** (frontend).

> **Status:** Stages 1–6 from `Docs/Stages` are implemented (backend foundation, Core DB, JWT auth, Angular shell + shared UI layer, Inventory backend). Stage 7 (Inventory frontend) is in progress (7.1–7.6 done). Stages 8–12 (Auth UI, Sales module, MediatR events, Sales frontend, testing/audit) are planned, not yet implemented.

## Tech Stack

| Layer | Technology |
|---|---|
| Backend | .NET 10 Web API (`ERP.API`) |
| ORM / Migrations | EF Core 10 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10 |
| Database | PostgreSQL 17 (Docker, `postgres:17-alpine`) |
| Auth | JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer` 10), BCrypt (`BCrypt.Net-Next` 4.2) |
| Validation | FluentValidation 12 (Inventory module) |
| API docs | Swagger (Swashbuckle, JWT Bearer support) |
| Frontend | Angular 21 (standalone components, routing), TypeScript 5.9 |
| Styling | Tailwind CSS v4 (CSS-first, `@import "tailwindcss"`, `@tailwindcss/postcss`) |
| Frontend tests | Vitest |

## Architecture

Modular monolith. `ERP.API` is the host; business logic lives in module class libraries that reference `ERP.Core`:

```text
ModuloERP/
├── ERP.API/                 # Host: Program.cs, DI extensions, Controllers, Middleware
│   ├── Controllers/         # AuthController, WarehousesController, StocksController
│   ├── Extensions/          # DbContextExtension, IdentityExtension, InventoryExtension
│   └── Middleware/          # ExceptionHandlingMiddleware
├── ERP.Core/                # CoreDbContext (schema: core), User, CoreItem, JWT service, Auth DTOs
│   └── Data/Migrations/     # InitialCore migration
├── ERP.Modules.Inventory/   # InventoryDbContext (schema: inventory), Warehouse, Stock, validators, service
│   └── Data/Migrations/     # InitialInventory migration
├── ERP.Modules.Sales/       # Placeholder project for Stage 9 (SalesDbContext, schema: sales)
├── erp-frontend/            # Angular app (src/app: core/, shared/, features/, layout/)
├── docker-compose.yml       # PostgreSQL container (erp_postgres_db)
├── scripts/seed-test-items.sql
└── Docs/                    # ERP_Development_Plan.md + Stages/ step-by-step plans
```

### Database schemas (PostgreSQL, db `modulo_erp_db`)

| Schema | Tables | Owner |
|---|---|---|
| `core` | `users` (unique email, role stored as string), `items` (universal catalog: SKU `code` unique, `BasePrice` precision 10,2) | `CoreDbContext` |
| `inventory` | `warehouses`, `stocks` (`WarehouseId`, logical `ItemId` → `core.items`, `Quantity`) | `InventoryDbContext` |
| `sales` | planned (Stage 9: `sales_orders`, `sales_order_items`) | `SalesDbContext` (placeholder) |

Cross-module references are logical (e.g. `Stock.ItemId` → `core_items.Id`, resolved via LINQ read-join in `InventoryService`), not FK constraints — modules stay loosely coupled.

## Implemented so far (Stages 1–6)

| Stage | What was built |
|---|---|
| 1. Backend init | Solution + 4 projects, NuGet packages, `docker-compose.yml`, connection string, per-module `DbContext` with `HasDefaultSchema(...)`, DI registration, Swagger boot |
| 2. Core DB | `User` (+ `UserRole`: Admin, Manager, WarehouseWorker), `CoreItem` entities, Fluent API config (length limits, unique indexes, `HasConversion<string>()`, price precision), `InitialCore` migration |
| 3. Auth | `JwtSettings` config, `IJwtTokenService`/`JwtTokenService` (claims: sub, email, name, role; HMAC-SHA256), `AddAuthentication().AddJwtBearer()` + `UseAuthentication()/UseAuthorization()`, `RegisterRequestDto`/`LoginRequestDto`/`AuthResponseDto`, `AuthController` (`register`/`login` with BCrypt), RBAC test endpoints (`/user-test`, `/admin-only`) |
| 4. Angular + Tailwind shell | `erp-frontend` (standalone + routing), Tailwind v4, folder structure (`core/`, `shared/`, `features/`, `layout/`), `sidebar` / `header` / `app-layout` components, routing via `AppLayout` + `dashboard` |
| 5. Shared frontend layer | `ApiService` (`http://localhost:5001/api` + get/post/put/delete), functional `authInterceptor` (adds `Authorization: Bearer <token>`), standalone `ui-button` (variants, loading spinner), `ui-table` (configurable columns), `ui-modal` (`isOpen`/`isOpenChange`), `ui-input` (Reactive Forms, validation errors) |
| 6. Inventory backend | `Warehouse` / `Stock` entities, FluentValidation (`CreateWarehouseValidator`, `UpdateStockValidator`), `WarehouseDto` / `StockDto` / `AdjustStockDto`, `InitialInventory` migration, `IInventoryService`/`InventoryService` (`GetStocksByWarehouseAsync`, `AdjustStockAsync` with read-join to Core for item names), `WarehousesController` + `StocksController` with role guards |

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
```

Verify in pgAdmin/DBeaver: schemas `core` (`users`, `items`) and `inventory` (`warehouses`, `stocks`) plus `__EFMigrationsHistory`.

### 4. Run the backend

```bash
dotnet run --project ERP.API
```

- API (http profile): `http://localhost:5001`
- Swagger: `http://localhost:5001/swagger` (paste JWT via the Authorize button; `Bearer ` prefix is added automatically)

### 5. Run the frontend

```bash
cd erp-frontend
npm install
npm start   # ng serve → http://localhost:4200
```

The app shell (sidebar + header + dashboard) loads; `ApiService` points at `http://localhost:5001/api` and `authInterceptor` attaches the token from `localStorage` automatically.

## API Reference

Base URL: `http://localhost:5001`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/api/auth/register` | — | `{ username, email, password, role }` → creates user (BCrypt hash), email must be unique |
| POST | `/api/auth/login` | — | `{ email, password }` → `{ token, username, role }` |
| GET | `/api/warehouses` | Admin, Manager | List warehouses |
| GET | `/api/warehouses/{id}` | Admin, Manager | Warehouse by id |
| POST | `/api/warehouses` | Admin, Manager | Create warehouse (validated: name 3–100 chars) |
| GET | `/api/stocks/{warehouseId}` | Admin, Manager, WarehouseWorker | Stock rows with item names/codes (Core join) |
| POST | `/api/stocks/adjust` | Admin, Manager, WarehouseWorker | `{ warehouseId, itemId, quantity }` — creates row or adjusts quantity (quantity ≥ 0) |
| GET | `/user-test` | any authenticated | RBAC smoke test (Stage 3.7) |
| GET | `/admin-only` | Admin | RBAC smoke test (Stage 3.7) |

Typical smoke flow in Swagger: `register` → `login` (copy token) → Authorize → `POST /api/warehouses` → `POST /api/stocks/adjust` → `GET /api/stocks/{warehouseId}`. `scripts/seed-test-items.sql` can seed test catalog items.

## Configuration Notes

- Backend ports (`ERP.API/Properties/launchSettings.json`): http `5001`, https `7001`.
- Frontend API base URL: `erp-frontend/src/app/core/services/api.service.ts` (`http://localhost:5001/api`).
- DI is organized via extension methods (`ConfigureDbContext`, `ConfigureIdentity`, `ConfigureInventory`) + global `ExceptionHandlingMiddleware`.
- Tailwind v4: no `tailwind.config.js`; detection is automatic, styles via `@import "tailwindcss"` in `src/styles.css` and `@tailwindcss/postcss` in `.postcssrc.json`.

## Roadmap (not implemented yet)

- Stage 7: Inventory frontend (lazy-loaded pages, warehouses/stocks UI) — in progress, 7.7 manual E2E pending
- Stage 8: Auth UI (login/register pages, `AuthService`, route guards, live header)
- Stage 9: Sales backend (`sales_orders`, `sales_order_items`, JSONB buyer info, historical pricing)
- Stage 10: MediatR event-driven flow (`OrderCreatedEvent` → stock decrement)
- Stage 11: Sales frontend (dynamic `FormArray` order builder, sales history)
- Stage 12: Integration tests (transactional rollback), refactor, docs for CRM/HR/Finance modules

## Docs

- `Docs/ERP_Development_Plan.md` — high-level 12-stage plan (Ukrainian)
- `Docs/Stages/` — detailed per-stage checklists (Stages 1–6 checked off)
- `Docs/Як можна розширити цей проєкт надалі.txt` — future extension ideas
