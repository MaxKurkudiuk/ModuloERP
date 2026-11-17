# Session state

## Current work: Stage 20 — Purchasing module

Plan: `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`

### Completed

**Step 1 — backend module skeleton + Inventory prep** (2026-11-17)

- New `ERP.Modules.Purchasing` (net10.0) referenced from `ModuloERP.slnx` and `ERP.API`;
  packages match Finance (EF Core Design 10.0.12, Npgsql 10.0.3, MediatR 14.2.0,
  FluentValidation.DependencyInjectionExtensions 12.1.1).
- `PurchasingDbContext` on schema `purchasing` with `Suppliers`, `SupplierItems`,
  `PurchaseOrders`, `PurchaseOrderItems`, `ReorderRules`; Fluent configurations with
  `numeric(14,2)`, enum-as-string, unique/filter indexes.
- Entities intentionally **minimal**: steps 2/3/5 add the remaining columns and their
  own migrations.
- Inventory: `StockMovement.Reference` (`varchar(100)`, nullable) + filtered unique
  index `(Reference, ItemId)`.
- Wiring: `DbContextExtension`, new `PurchasingExtension` (validator scan only),
  `Program.cs`, `ConfigureMediatR`, `appsettings.json` `Purchasing` section,
  `TestFixture` migrates the new context and sets `Purchasing:AutoReorderEnabled=false`.
- Migrations generated and applied to the dev database:
  `20261117094250_InitialPurchasing`, `20261117094256_AddStockMovementReference`
  (the dev DB was also behind on `AddStockMovements`, which was applied then).
- Verification: `dotnet build` clean; `dotnet test ERP.IntegrationTests` → 87/87 passed;
  `detect-changes --scope all` → medium risk, affected flows `AdjustStock`/`TransferStock`
  (covered by tests).

### Modified files (step 1)

- `ERP.Modules.Purchasing/**` (new project)
- `ERP.API/Extensions/PurchasingExtension.cs` (new)
- `ERP.API/{ERP.API.csproj,Program.cs,appsettings.json}`
- `ERP.API/Extensions/{DbContextExtension,MediatRExtension}.cs`
- `ERP.Modules.Inventory/Entities/StockMovement.cs`
- `ERP.Modules.Inventory/Data/Configurations/StockMovementConfiguration.cs`
- `ERP.Modules.Inventory/Data/Migrations/*AddStockMovementReference*` (new)
- `ERP.IntegrationTests/TestFixture.cs`
- `ModuloERP.slnx`

### Next step

Step 2 — suppliers, terms and price lists: full `Supplier`/`SupplierItem` columns
(migration), `SupplierService`, DTOs, validators, `SuppliersController`
(`/api/purchasing/suppliers...`, Admin/Manager only), Core catalog read-join.

### Notes

- Docker Desktop must be running for `dotnet ef database update` and integration tests.
- All four module contexts plus Purchasing are migrated manually; the test container
  migrates itself.
- GitNexus FTS is unavailable on this host; resource/Cypher/context queries still work.
