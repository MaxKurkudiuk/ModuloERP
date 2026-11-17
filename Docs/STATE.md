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
- `ERP.IntegrationTests/SupplierTests.cs`: 10 tests.
- Verification: `dotnet build` clean; full suite `Passed! 97/97`;
  `detect-changes --scope all` → low risk, 0 affected processes.

**Step 3 — purchase orders** (2026-11-17, uncommitted)

- `PurchaseOrder` extended: `SupplierName` snapshot, `Source` (`Manual`/`AutoReorder`),
  `ExpectedDeliveryDate` (`date`/`DateOnly?`), `Notes`, `CreatedBy`, `OrderedAt?`,
  `ReceivedAt?`, `CancelledAt?`; `Status` narrowed to `varchar(20)`; new index
  `(WarehouseId, Status)`. `PurchaseOrderItem` gains `ItemCode`/`ItemName` snapshots.
- New `Enums/PurchaseOrderSource.cs`; `PurchaseOrderStatus` transitions per plan
  (Draft→Ordered|Cancelled, Ordered→Received|Cancelled, terminal Received/Cancelled,
  same-status no-op).
- DTOs: `CreatePurchaseOrderDto` (+ item input with optional `UnitCost`), `PurchaseOrderDto`,
  `PurchaseOrderDetailsDto`, `PurchaseOrderItemDto`, `PurchaseOrderQuery`
  (`status`, `supplierId`, `warehouseId`, `fromDate`, `toDate`, paging).
- `IPurchaseOrderService`/`PurchaseOrderService`: active-supplier check (400), warehouse
  existence via read-only `InventoryDbContext` (404), item existence in Core (404),
  duplicate `ItemId` grouping, price from request → active `SupplierItem` → 400,
  snapshots + totals in supplier currency, Draft-only update (line replacement),
  two-phase number (`TMP-…` → `PO-{yyyy}-{id:D6}`) inside one transaction,
  status transitions with timestamps. `receive` is **status-only** in Step 3.
- Validators `CreatePurchaseOrderValidator` (+ item validator); `PurchaseOrdersController`
  at `api/purchasing/orders` (7 routes, Admin/Manager only).
- `PurchasingExtension` registers `IPurchaseOrderService`.
- Migration `20261117133422_AddPurchaseOrderDetails` generated and applied to the dev DB.
- `ERP.IntegrationTests/PurchaseOrderTests.cs`: 15 tests.
- Verification: `dotnet build` clean; full suite `Passed! 112/112`;
  `detect-changes --scope all` → medium risk, 3 affected flows — all new
  (`CreateOrder → PurchaseOrder(Item)`, `UpdateOrder → PurchaseOrderItem`), no
  pre-existing flow touched.

### Modified files (step 3)

- `ERP.Modules.Purchasing/Entities/{PurchaseOrder,PurchaseOrderItem}.cs`
- `ERP.Modules.Purchasing/Enums/PurchaseOrderSource.cs`, new
- `ERP.Modules.Purchasing/Data/Configurations/{PurchaseOrder,PurchaseOrderItem}Configuration.cs`
- `ERP.Modules.Purchasing/Data/Migrations/*AddPurchaseOrderDetails*` (+ snapshot), new
- `ERP.Modules.Purchasing/DTOs/{CreatePurchaseOrderDto,CreatePurchaseOrderItemDto,PurchaseOrderDto,PurchaseOrderDetailsDto,PurchaseOrderItemDto,PurchaseOrderQuery}.cs`, new
- `ERP.Modules.Purchasing/Services/{IPurchaseOrderService,PurchaseOrderService}.cs`, new
- `ERP.Modules.Purchasing/Validators/CreatePurchaseOrderValidator.cs`, new
- `ERP.API/Controllers/PurchaseOrdersController.cs`, new
- `ERP.API/Extensions/PurchasingExtension.cs`
- `ERP.IntegrationTests/PurchaseOrderTests.cs`, new
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

### Next step

Step 4 — receiving + Inventory integration:
- `ERP.Core/Events/PurchaseOrderReceivedEvent` (items with id/qty/cost/currency).
- `ReceiveOrderAsync` publishes the event **after commit** (`try/catch` + `ILogger`);
  add `POST /api/purchasing/orders/{id}/repost` (Admin, Received only).
- Inventory `PurchaseOrderReceivedEventHandler`: idempotent on
  `StockMovement.Reference = "PO-{id}"`, upserts `Stock`, writes `Inbound` movements
  (`SourceWarehouseId = WarehouseId`, `TargetWarehouseId = null`) in one `SaveChanges`.
- Ensure cancel of Draft/Ordered creates no movements; `Received` cannot be cancelled.
- `PurchaseReceiptTests` (receive → stocks + movements, idempotency, 400/404, 401/403).

### Notes

- Docker Desktop must be running for `dotnet ef database update` and integration tests.
- All four module contexts plus Purchasing are migrated manually; the test container
  migrates itself.
- GitNexus FTS is unavailable on this host; resource/Cypher/context queries still work.
- **Binding trap:** naming an action parameter `query` when the bound DTO also has a
  `Query` property silently disables `[FromQuery]` complex binding (MVC binds a default
  instance, ignoring search/paging). `PurchaseOrderQuery` has no `Query` property, so
  `[FromQuery] PurchaseOrderQuery query` is safe; the suppliers endpoint uses `filter`.
- Supplier codes are stored upper-case — tests/comparisons must use `ToUpperInvariant()`.
- Test tags must stay short: `SUP-` + 32-char GUID exceeds the 32-char `Code` limit;
  supplier/order tests use a 12-char tag.
- Status/Source enums serialize as **numbers** (no global string-enum converter);
  `status=Ordered` still binds by name on input.
- `dotnet ef database update --no-build` fails with `PendingModelChangesWarning` right
  after adding a migration — run it without `--no-build`.
- `detect-changes` reads `git diff`, so brand-new untracked files are not listed in
  `changed_symbols`; their flows still appear via modified entities.
