# Session state

## Current work: Stage 20 — Purchasing module

Plan: `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`

### Completed

**Step 1 — backend module skeleton + Inventory prep** (2026-11-17, committed)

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

**Step 2 — suppliers, terms and price lists** (2026-11-17, uncommitted)

- `Supplier` extended with the full column set (contact/address, `PaymentTermsDays`,
  `DeliveryTerms`, `MinOrderAmount`, `Currency` DB default `"UAH"`, `LeadTimeDays`,
  `Notes`, timestamps); `SupplierItem` gains `MinOrderQuantity` (DB default 1) and
  `LeadTimeDays?`. Configurations updated; added `IX_Suppliers_Email`.
- DTOs: `SupplierDto`, `SupplierDetailsDto`, `SupplierItemDto`, `SaveSupplierDto`,
  `UpsertSupplierItemDto`, `SupplierQuery`, `PagedResult<T>`; `Constants/SupportedCurrencies`
  (UAH/USD/EUR/PLN).
- `ISupplierService`/`SupplierService`: ILike search over name/code/email, active filter,
  paging clamped 1–100, read-join to `core."Items"` for price-list codes/names (`"—"`
  fallback), unknown `ItemId` → 404. `Code` normalised upper-case (case-insensitive
  uniqueness via the unique index). Supplier delete = soft deactivate + retires its price
  rows. Supplier currency change cascades to its price rows.
- Validators `SaveSupplierValidator`, `UpsertSupplierItemValidator` (Ukrainian messages).
- `SuppliersController` at `api/purchasing/suppliers` — 8 routes, `[Authorize(Roles =
  "Admin,Manager")]`.
- `PurchasingExtension` registers `ISupplierService`.
- Migration `20261117112726_AddSupplierTerms` generated and applied to the dev DB.
- `ERP.IntegrationTests/SupplierTests.cs`: 10 tests (CRUD, case-insensitive duplicate
  → 400, search/paging binding, price-list join, soft delete + DB assertion, unknown item
  404, price deactivation, validation 400, 403, 401).
- Verification: `dotnet build` clean; full suite `Passed! 97/97`;
  `detect-changes --scope all` → low risk, 0 affected processes.

### Modified files (step 2)

- `ERP.Modules.Purchasing/Entities/{Supplier,SupplierItem}.cs`
- `ERP.Modules.Purchasing/Data/Configurations/{Supplier,SupplierItem}Configuration.cs`
- `ERP.Modules.Purchasing/Data/Migrations/*AddSupplierTerms*` (+ snapshot), new
- `ERP.Modules.Purchasing/DTOs/**`, new
- `ERP.Modules.Purchasing/Constants/SupportedCurrencies.cs`, new
- `ERP.Modules.Purchasing/Services/{ISupplierService,SupplierService}.cs`, new
- `ERP.Modules.Purchasing/Validators/{SaveSupplier,UpsertSupplierItem}Validator.cs`, new
- `ERP.API/Controllers/SuppliersController.cs`, new
- `ERP.API/Extensions/PurchasingExtension.cs`
- `ERP.IntegrationTests/SupplierTests.cs`, new
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

### Next step

Step 3 — backend purchase orders: full `PurchaseOrder`/`PurchaseOrderItem` columns
(migration), `PurchaseOrderStatus` transitions, `PurchaseOrderService`, DTOs, validators,
`PurchaseOrdersController` (`/api/purchasing/orders...`, Admin/Manager only), paged list
with status/date/supplier filters, item snapshots from the supplier price list.

### Notes

- Docker Desktop must be running for `dotnet ef database update` and integration tests.
- All four module contexts plus Purchasing are migrated manually; the test container
  migrates itself.
- GitNexus FTS is unavailable on this host; resource/Cypher/context queries still work.
- **Binding trap:** naming an action parameter `query` when the bound DTO also has a
  `Query` property silently disables `[FromQuery]` complex binding (MVC binds a default
  instance, ignoring search/paging). Use a different parameter name (e.g. `filter`).
  Applies to Step 3's `PurchaseOrderQuery`.
- Supplier codes are stored upper-case — tests/comparisons must use `ToUpperInvariant()`.
- Test tags must stay short: `SUP-` + 32-char GUID exceeds the 32-char `Code` limit;
  `SupplierTests` uses a 12-char tag.
- `dotnet ef database update --no-build` fails with `PendingModelChangesWarning` right
  after adding a migration — run it without `--no-build`.
