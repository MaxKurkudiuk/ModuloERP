# 📋 План: CQRS Read-Models та оптимізація вибірок (Stage 22)

Цей етап прибирає крос-контекстні read-joins із гарячого шляху запитів Analytics та Inventory. Замість того, щоб на кожен `GET` читати `core`, `inventory` і `sales` та збирати назви/залишки в пам'яті, вводимо прагматичний CQRS: write-side сервіси лишаються як є, а read-side переходить на MediatR-запити й денормалізовані read models у схемі `analytics`. Read models оновлюються після commit через події та фонову чергу проєкцій; для тестів є детермінований inline-режим.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 2 «Оптимізація вибірок (CQRS Read-Models / Architecture)»:
> * зараз Analytics та Inventory роблять крос-контекстні read-joins у пам'яті або через LINQ, що сповільнюватиметься зі зростанням БД;
> * рішення — CQRS через MediatR і денормалізовані read-таблиці в модулі аналітики, які оновлюються асинхронно через події.

> **Стан на старт (після Stage 21):** `AnalyticsService` читає `CoreDbContext`, `InventoryDbContext` і `SalesDbContext`; `InventoryService.GetStocksByWarehouseAsync`/`GetMovementsAsync` додатково джойнять назви товарів і складів у пам'яті. Dashboard уже має `GET /api/analytics/summary` і `GET /api/analytics/low-stock`; Inventory — `GET /api/stocks/{warehouseId}` і `GET /api/stocks/movements`. Stage 19 додає post-commit `OrderCommittedEvent`/`OrderCancelledCommittedEvent`, Stage 20 — `PurchaseOrderReceivedEvent`, Stage 21 — `OrderStatusChangedCommittedEvent` та клієнтські снапшоти в `sales."Orders"`. Усі тексти UI — українською; таблиці мають бути консистентними у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **CQRS у прагматичному обсязі.** Write-side команди залишаються у звичних сервісах (`InventoryService`, `SalesService`, `CatalogService`); read-side `GET`-и переводимо на MediatR `IRequest`-запити. Повний перепис усіх команд на `ICommandHandler` не входить у Stage 22.
* **Одна read-схема — `analytics`.** У `ERP.Modules.Analytics` з'являється `AnalyticsDbContext` із таблицями `ItemReadModels`, `WarehouseReadModels`, `StockLevelReadModels`, `StockMovementReadModels`, `OrderReadModels`, `ProjectionCheckpoints`. Між схемами немає FK — лише логічні `ItemId`/`WarehouseId`/`OrderId`.
* **Запити читають лише read models.** `GET /api/analytics/*`, `GET /api/stocks/{warehouseId}` і `GET /api/stocks/movements` більше не звертаються до `core`/`inventory`/`sales` під час запиту. Це головний критерій етапу.
* **`/api/orders` поки не переїжджає на read model.** Sales-список потребує read-your-writes одразу після створення замовлення, а Stage 22 не вводить Outbox. `OrderReadModel` у `analytics` використовується для dashboard/аналітики, а не для заміни Sales API. Перехід `/orders` — окремий крок після Stage 23.
* **Події — сигнали, проєктор читає актуальний source.** Обробники подій не переписують дані з payload наосліп, а ставлять у чергу ключ (`ItemId`, `WarehouseId`, `StockKey`, `OrderId`). Проєктор читає поточний стан source-контексту й робить upsert. Це робить повторні/переставлені події безпечними.
* **Асинхронно, але з контрольованою узгодженістю.** Production використовує `IReadModelQueue` + `BackgroundService`; інтеграційні тести — `Analytics:ProjectionMode=Inline`, щоб проєкція завершувалась до наступного HTTP-запиту. Після `adjust`/`transfer` UI оновлює рядок із відповіді POST, не покладаючись на миттєвий read model.
* **Журнал рухів — checkpoint-проєкція.** `StockMovementReadModel` будується з append-only `inventory."StockMovements"` за монотонним `Id`. Проєкція запускається після stock/order/purchase-подій, а періодичний safety-sweep наздоганяє пропущене. Це не потребує Outbox і не створює фантомних рухів до commit.
* **Ідемпотентність через природні ключі.** `StockLevelReadModels` — унікальний `(WarehouseId, ItemId)`; `StockMovementReadModels.MovementId` — PK; `OrderReadModels.OrderId` — PK; `ItemReadModels.ItemId`/`WarehouseReadModels.WarehouseId` — PK. Повторна проєкція — no-op/upsert.
* **Stage 22 не гарантує доставку після рестарту.** In-process черга best-effort; втрачені проєкції виправляються rebuild/reconcile. Гарантована доставка — Stage 23 (Transactional Outbox).
* **Українські тексти, доступи, темна тема.** Нові помилки/статуси — українською; read-ендпоінти зберігають поточні ролі; адмін-операції rebuild/reconcile — лише `Admin`; таблиці не змінюють візуальний стиль, темна тема перевіряється.

---

## 🏗 Крок 1. Каркас read-side модуля `ERP.Modules.Analytics`

* [x] Додати в `ERP.Modules.Analytics.csproj` пакети `Microsoft.EntityFrameworkCore.Design` 10.0.12 (PrivateAssets), `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3, `MediatR` 14.2.0; залишити посилання на `ERP.Core`, `ERP.Modules.Inventory`, `ERP.Modules.Sales`.
* [x] Додати `ERP.Modules.Analytics.AssemblyMarker` і зареєструвати його в `ConfigureMediatR()` разом з іншими модулями.
* [x] Створити `Data/AnalyticsDbContext.cs`: `DbSet<ItemReadModel>`, `WarehouseReadModel`, `StockLevelReadModel`, `StockMovementReadModel`, `OrderReadModel`, `ProjectionCheckpoint`; `HasDefaultSchema("analytics")`; `ApplyConfigurationsFromAssembly`.
* [x] Додати `AnalyticsOptions` (`Analytics` у `appsettings.json`):
  ```json
  {
    "Analytics": {
      "ProjectionMode": "Background",
      "QueueCapacity": 10000,
      "MovementPollSeconds": 30,
      "RebuildBatchSize": 500,
      "AutoBackfill": false
    }
  }
  ```
  `ProjectionMode` — `Background` або `Inline`; `MovementPollSeconds <= 0` вимикає періодичний sweep.
* [x] Зареєструвати `AnalyticsDbContext` у `DbContextExtension` (той самий connection string + `DatabaseSettings:Password`).
* [x] Переписати `AnalyticsExtension.ConfigureAnalytics()`: `Configure<AnalyticsOptions>` і наявний scoped `IAnalyticsService`; реєстрації `IReadModelQueue`, `ReadModelProjector`/`ReadModelRebuildService`/`ReadModelReconciliationService`/`ReadModelStatusService`, hosted `ReadModelProjectionWorker` і `StockMovementProjectionWorker` **відкладено** до кроків 4 і 6, де ці типи з'являються (їх не можна зареєструвати раніше без заглушок).
* [x] Згенерувати міграцію:
  ```bash
  dotnet ef migrations add InitialAnalyticsReadModels --context AnalyticsDbContext --project ERP.Modules.Analytics --startup-project ERP.API --output-dir Data/Migrations
  dotnet ef database update --context AnalyticsDbContext --project ERP.Modules.Analytics --startup-project ERP.API
  ```
* [x] `TestFixture`: міграції `CoreDbContext`, `InventoryDbContext`, **`CrmDbContext`**, `SalesDbContext`, `FinanceDbContext`, `PurchasingDbContext`, **`AnalyticsDbContext`** (Analytics — останньою, щоб source-схеми вже існували); виставити `Analytics:ProjectionMode=Inline`, `Analytics:MovementPollSeconds=0`, `Analytics:AutoBackfill=false`.

---

## 🧱 Крок 2. Read-model сутності та конфігурації

* [x] `ItemReadModel`: `ItemId` (PK), `Code` (≤64), `Name` (≤200), `BasePrice` (`numeric(14,2)`), `UpdatedAt` (UTC). Індекси: `Code`, `Name`.
* [x] `WarehouseReadModel`: `WarehouseId` (PK), `Name` (≤200), `Location` (≤200), `UpdatedAt`. Індекси: `Name`.
* [x] `StockLevelReadModel`: `Id` (PK), `WarehouseId`, `ItemId`, `WarehouseName` (≤200), `ItemCode` (≤64), `ItemName` (≤200), `Quantity` (int), `UpdatedAt`. Унікальний `(WarehouseId, ItemId)`, індекси `Quantity`, `WarehouseId`, `ItemName`.
* [x] `StockMovementReadModel`: `MovementId` (PK, = `inventory."StockMovements"."Id"`), `Type` (string), `Quantity`, `CreatedBy` (≤256), `CreatedAt`, `ItemId`, `ItemCode`, `ItemName`, `SourceWarehouseId`, `SourceWarehouseName`, `TargetWarehouseId?`, `TargetWarehouseName?`, `Reference?` (≤100, зі Stage 20), `ProjectedAt`. Індекси `CreatedAt`, `Type`, `SourceWarehouseId`, `TargetWarehouseId`.
* [x] `OrderReadModel`: `OrderId` (PK), `UserId`, `CustomerId?`, `CustomerName` (≤200), `CustomerPhone` (≤32), `Status` (string), `WarehouseId`, `WarehouseName` (≤200), `TotalAmount` (`numeric(14,2)`), `ItemsCount`, `CreatedAt`, `UpdatedAt`. Індекси `(Status, CreatedAt)`, `CreatedAt`, `CustomerId`.
* [x] `ProjectionCheckpoint`: `Name` (PK), `LastSourceId?`, `LastSourceAt?`, `LastSuccessAt?`, `LastError?` (≤2000), `IsInitialized` (bool), `UpdatedAt`. Один рядок на проєкцію: `Items`, `Warehouses`, `StockLevels`, `StockMovements`, `Orders`.
* [x] Fluent-конфігурації: `numeric(14,2)` для грошей, `HasConversion<string>()` для `StockMovementType` і `OrderStatus`, `timestamptz` для дат; без cross-schema FK; назви/коди зберігаються як снапшоти на момент проєкції.
* [x] У міграції створити схему `analytics`, таблиці, індекси та стартові `ProjectionCheckpoints` з `IsInitialized = false`.

---

## 🔔 Крок 3. Події write-side для інвалідації read models

* [x] Додати в `ERP.Core/Events`:
  ```csharp
  public enum ItemChangeType { Created, Updated }
  public enum WarehouseChangeType { Created, Updated, Deleted }

  public sealed record ItemChangedEvent : INotification
  {
      public int ItemId { get; init; }
      public string Code { get; init; } = string.Empty;
      public string Name { get; init; } = string.Empty;
      public decimal BasePrice { get; init; }
      public ItemChangeType ChangeType { get; init; }
      public DateTime OccurredAt { get; init; }
  }

  public sealed record WarehouseChangedEvent : INotification
  {
      public int WarehouseId { get; init; }
      public string Name { get; init; } = string.Empty;
      public string Location { get; init; } = string.Empty;
      public WarehouseChangeType ChangeType { get; init; }
      public DateTime OccurredAt { get; init; }
  }

  public sealed record StockLevelChangedEvent : INotification
  {
      public int WarehouseId { get; init; }
      public int ItemId { get; init; }
      public DateTime OccurredAt { get; init; }
  }
  ```
* [x] `CatalogService.CreateItemAsync`: після `SaveChangesAsync` публікувати `ItemChangedEvent` (`Created`). Публікацію обгорнути в `try/catch` + `ILogger`; товар уже створений, тому збій проєкції не повертає 500.
* [x] `InventoryService.CreateWarehouseAsync`/`UpdateWarehouseAsync`/`DeleteWarehouseAsync`: після `SaveChangesAsync` публікувати `WarehouseChangedEvent` з фактичним `ChangeType`; для delete — дані складу до видалення.
* [x] `InventoryService.AdjustStockAsync`: після `SaveChangesAsync` публікувати один `StockLevelChangedEvent` для `(WarehouseId, ItemId)`.
* [x] `InventoryService.TransferStockAsync`: після `CommitAsync` публікувати два `StockLevelChangedEvent` — для source і target. До commit події не публікувати.
* [x] Події `OrderCommittedEvent`, `OrderStatusChangedCommittedEvent`, `OrderCancelledCommittedEvent` і `PurchaseOrderReceivedEvent` не дублювати в Inventory: Analytics слухає наявні post-commit події. Якщо Stage 19/20/21 ще не реалізовано на момент старту — створити відповідні події в Core і публікувати їх саме після commit.
* [x] Додати в `ERP.Core/CQRS/IQuery.cs` маркер:
  ```csharp
  public interface IQuery<out TResponse> : IRequest<TResponse>;
  ```
  Query-запити реалізують `IQuery<T>`, обробники — `IRequestHandler<TQuery, TResponse>`; `LoggingBehavior` уже логує `Send`.
* [x] Перевірити, що `AuditNotificationPublisher` не ламає API: обробники Analytics ніколи не кидають виняток назовні, а лише логують і ставлять/оновлюють job.

---

## ⚙️ Крок 4. Асинхронний конвеєр проєкцій

* [x] `IReadModelQueue` (singleton) на базі `Channel<ReadModelJob>`:
  * `bool TryEnqueue(ReadModelJob job)`;
  * `int PendingCount`;
  * bounded capacity з `Analytics:QueueCapacity`, `FullMode = Wait` + `TryWrite` (не `DropWrite`: він ковтає елемент, але `TryWrite` повертає `true`, тому переповнення неможливо виявити), `SingleReader = true`.
  * Якщо черга переповнена — `ILogger.LogWarning`, позначити проєкцію як degraded; не блокувати HTTP-запит.
* [x] Типи job:
  ```csharp
  public abstract record ReadModelJob;
  public sealed record ProjectItemJob(int ItemId, bool Deleted = false) : ReadModelJob;
  public sealed record ProjectWarehouseJob(int WarehouseId, bool Deleted = false) : ReadModelJob;
  public sealed record ProjectStockLevelJob(int WarehouseId, int ItemId) : ReadModelJob;
  public sealed record ProjectOrderJob(int OrderId) : ReadModelJob;
  public sealed record ProjectMovementsJob : ReadModelJob;
  ```
* [x] `ReadModelProjector` (scoped):
  * `ProjectItemAsync(ItemId)`: читає `CoreDbContext.Items`; upsert `ItemReadModels`; оновлює `ItemCode`/`ItemName` у `StockLevelReadModels`; `Deleted` — видаляє read-row (item delete у системі поки немає).
  * `ProjectWarehouseAsync(WarehouseId)`: читає `InventoryDbContext.Warehouses`; upsert/delete `WarehouseReadModels`; для delete — видаляє `StockLevelReadModels` цього складу (рухи лишаються).
  * `ProjectStockLevelAsync(WarehouseId, ItemId)`: читає `inventory.Stocks` абсолютне значення; якщо рядка немає — видаляє read-row; підтягує актуальні `ItemCode`/`ItemName`/`WarehouseName`. Upsert за `(WarehouseId, ItemId)`.
  * `ProjectOrderAsync(OrderId)`: read-only читає `sales.Orders` + `OrderItems`; upsert `OrderReadModels` (`CustomerName`/`Phone` зі Stage 21, fallback `—`, `ItemsCount`, `WarehouseName` з read-model складу); додатково оновлює `StockLevelReadModels` для складу/товарів замовлення (бо замовлення вже commit-нуло списання/повернення).
  * `ProjectPendingMovementsAsync()`: читає `ProjectionCheckpoints["StockMovements"]`, потім `inventory.StockMovements` з `Id > LastSourceId` батчами; підтягує назви товарів/складів; upsert `StockMovementReadModels` за `MovementId`; оновлює checkpoint до максимального `Id`. Drained серіалізується singleton-гейтом, щоб queue worker і safety-net sweep не гоняли один checkpoint.
  * Усі операції — `AsNoTracking` для source, upsert — у `AnalyticsDbContext`; duplicates не створюють дублів.
* [x] `ReadModelProjectionWorker : BackgroundService`:
  * читає чергу, на кожен job створює scope;
  * до 3 спроб із невеликим backoff; після невдачі логує, пише `ProjectionCheckpoint.LastError`, продовжує роботу;
  * `ProjectionMode=Inline` → worker нічого не робить (події викликають проєктор напряму).
* [x] `StockMovementProjectionWorker : BackgroundService`:
  * `PeriodicTimer` з `MovementPollSeconds` як safety net для пропущених подій;
  * викликає `ProjectPendingMovementsAsync`; `<= 0` — вимкнений у тестах.
* [x] Обробники подій у `ERP.Modules.Analytics/EventHandlers`:
  * `ItemChangedEventHandler` → `ProjectItemJob`;
  * `WarehouseChangedEventHandler` → `ProjectWarehouseJob`;
  * `StockLevelChangedEventHandler` → `ProjectStockLevelJob` + `ProjectMovementsJob`;
  * `OrderCommittedEventHandler` → `ProjectOrderJob` + `ProjectMovementsJob`;
  * `OrderStatusChangedCommittedEventHandler` → `ProjectOrderJob`; якщо новий статус `Cancelled` — також `ProjectMovementsJob`;
  * `OrderCancelledCommittedEventHandler` → `ProjectOrderJob` + `ProjectMovementsJob` (ідемпотентно з попереднім);
  * `PurchaseOrderReceivedEventHandler` → `ProjectStockLevelJob` для кожної позиції + `ProjectMovementsJob`.
  * Кожен handler: `try/catch` + `ILogger`; в `Inline` — `await` відповідного проєктора; в `Background` — `TryEnqueue`. Виняток проєкції не повинен ламати Sales/Inventory/Purchasing HTTP-відповідь.
* [x] Після `adjust`/`transfer`/order/purchase проєкція рухів запускається після commit; це виключає фантомні `StockMovementReadModels` при rollback.

---

## 🔎 Крок 5. MediatR-запити та перемикання контролерів

* [x] Створити `Queries/GetDashboardSummaryQuery.cs`:
  * `ItemsCount` — `ItemReadModels.CountAsync()`;
  * `WarehousesCount` — `WarehouseReadModels.CountAsync()`;
  * `ActiveOrdersThisMonth` — `OrderReadModels.CountAsync(o => o.Status != OrderStatus.Cancelled && o.CreatedAt >= monthStart)`.
  * Повертає наявний `AnalyticsSummaryDto` без зміни контракту.
* [x] `Queries/GetLowStockQuery.cs`: `StockLevelReadModels.Where(s => s.Quantity <= threshold).OrderBy(s => s.Quantity).ThenBy(s => s.Id)` → `LowStockItemDto`; threshold за замовчуванням 5.
* [x] `Queries/GetStockLevelsQuery.cs`: перевіряє наявність складу в `WarehouseReadModels` (інакше `KeyNotFoundException` → 404), повертає `StockDto` у тому самому порядку/формі, що й старий Inventory-метод (`StockDto.Id` — id read-row, непрозорий ключ).
* [x] `Queries/GetStockMovementsQuery.cs`: фільтри `warehouseId` (source або target), `type`, `from/to`, пагінація; повертає `PagedResult<StockMovementDto>`; `DateTime` нормалізувати в UTC, як у Stage 15.
* [x] `Queries/GetReadModelStatusQuery.cs`: повертає counts, `LastSuccessAt`, `LastError`, `IsInitialized`, lag для кожної проєкції; `GET /api/analytics/read-models/status` (Admin) уже віддає його.
* [x] Команди `/api/analytics/read-models/rebuild` і `/reconcile` реалізувати через MediatR `IRequest` (це команди, не query). — виконано разом із Кроком 6: `RebuildReadModelsCommand`/`ReconcileReadModelsCommand` — записи, тому, на відміну від `IQuery`, вони реалізують новий маркер `ICommand<T> : IRequest<T>` із `ERP.Core/CQRS`.
* [x] `AnalyticsController` замінити `IAnalyticsService` на `IMediator`; маршрути `GET /api/analytics/summary` і `GET /api/analytics/low-stock` лишити без змін.
* [x] `StocksController`:
  * `GET /api/stocks/{warehouseId}` → `GetStockLevelsQuery`;
  * `GET /api/stocks/movements` → `GetStockMovementsQuery`;
  * `POST /adjust`, `POST /transfer` — без змін, через `IInventoryService`.
* [x] Видалити `IAnalyticsService`/`AnalyticsService` і read-методи `IInventoryService.GetStocksByWarehouseAsync`/`GetMovementsAsync`, щоб ніхто не обходив read-side. Write-side `InventoryService` залишає `_coreDb` лише для відповідей adjust/transfer.
* [x] `OrdersController` не переводити на read model: `GET /api/orders` і `GET /api/orders/{id}` лишаються на `ISalesService` (read-your-writes після створення/зміни статусу).
* [x] `WarehousesController`/`ItemsController` не переводити: вони читають лише власний контекст і не роблять крос-контекстних join-ів.
* [x] Усі query handlers — `AsNoTracking`, без Include у циклі, без клієнтських join-ів; пагінація/фільтри транслюються в SQL.

---

## 🧰 Крок 6. Backfill, rebuild, reconciliation і статус

* [x] `ReadModelRebuildService` (scoped, `SemaphoreSlim` для захисту від паралельних запусків):
  * `RebuildAllAsync()` — порядок: items → warehouses → stock levels → movements → orders;
  * `RebuildAsync(IReadOnlyCollection<string> projections)` — вибірковий rebuild;
  * очищення/заповнення батчами (`Analytics:RebuildBatchSize`), `ExecuteDeleteAsync`/`AddRange`, скидання checkpoint;
  * після успіху `IsInitialized=true`, `LastSuccessAt=UtcNow`, `LastError=null`.
  * Реалізація: захист від паралельних запусків — singleton `ReadModelRebuildGate`, а не scoped `SemaphoreSlim` (scoped семафор не серіалізує запити з різних scope); другий запуск → `OperationInProgressException` → HTTP 409.
* [x] `ReadModelReconciliationService`:
  * порівнює source і read model за counts, сумами залишків/продажів і max `MovementId`;
  * ремонтує відсутні/застарілі ключі через проєктори, не переписуючи source;
  * повертає `ReadModelReconciliationDto` з `SourceCount`, `ReadModelCount`, `Repaired`, `Missing`, `Errors`;
  * не змінює ledger/бізнес-дані; лише read-side.
* [x] `ReadModelStatusService`: per-projection row count, `LastSuccessAt`, `LastError`, `IsInitialized`, `MovementLag` (max source id − checkpoint), `IsHealthy`.
* [x] `ReadModelsController` (`/api/analytics/read-models`, `[Authorize(Roles = "Admin")]`):
  * `GET /status` — стан проєкцій;
  * `POST /rebuild` — body `{ "projections": ["StockLevels", "StockMovements"] }` або `null` для всіх;
  * `POST /reconcile` — звірка й ремонт.
* [x] Після застосування міграції на dev-БД один раз виконати `POST /api/analytics/read-models/rebuild` (Admin), інакше read-ендпоінти віддадуть порожні/неповні дані.
* [x] Опційно додати `AnalyticsBackfillHostedService`, який запускає `RebuildAllAsync`, якщо `Analytics:AutoBackfill=true` і якась проєкція `IsInitialized=false`; у тестах вимкнено. Для великих БД — `false` і ручний rebuild.
* [x] Перевірити міграційний порядок у README: `AnalyticsDbContext` — після `Core`, `Inventory`, `CRM`, `Sales`, `Finance`, `Purchasing`; у `TestFixture` — так само. — `README.md` перелічує `AnalyticsDbContext` останнім, `TestFixture` мігрує Analytics останньою; повний перепис README лишається в кроці документації.

---

## 🎨 Крок 7. Frontend: контракти без змін, узгодженість після команд

* [x] Не змінювати `dashboard.models.ts` (`AnalyticsSummary`, `LowStockItem`) і `inventory.models.ts` (`StockRow`, `StockMovement`): API повертає ті самі поля.
* [x] Dashboard і списки складів/рухів продовжують працювати через ті самі URL; перевірити, що після переходу на read model немає `undefined`/змінених назв.
* [x] `StockManagement`:
  * `adjustStock`/`transferStock` уже повертають `StockRow`; у `subscribe.next` оновлювати відповідний рядок локального `stocks`-сигналу одразу з відповіді POST;
  * не робити негайний `loadStocks()`, який може обігнати проєкцію; наступний `loadStocks()` — за потреби після завершення проєкції/повторного відкриття;
  * для transfer оновлювати source-рядок; target-склад не входить у поточний екран.
* [x] `WarehouseList`: після повернення зі `StockManagement` кеш створюється заново; окремих змін не потрібно. Перевірити, що видалення/перейменування складу не лишає старих назв у розгорнутих залишках. — акордеон кешує лише рядки залишків (назви товарів), а заголовок бере з `warehouses()`, який перезавантажується після rename/delete.
* [x] `OrderCreate`/`OrderList` не змінювати: `/api/orders` лишається на Sales, контракти Stage 21 збережені.
* [x] Оновити `stock-management.spec.ts`: після adjust/transfer локальний рядок оновлюється з POST-відповіді; інші спеки не мають зламатися.
* [x] Перевірити темну тему для таблиць залишків/рухів/дашборду; нових кольорів/селекторів не додавати.
* [x] Оновити Gitnexus ARCHITECTURE.md

---

## 🧪 План тестів

### Backend

* [x] `ReadModelProjectionTests`:
  * створення item/warehouse через API → `ItemReadModels`/`WarehouseReadModels` оновлені (inline);
  * adjust/transfer → `StockLevelReadModels` і `StockMovementReadModels` оновлені;
  * order create → `OrderReadModels` зі статусом `Pending`, сумою/клієнтом; cancel → статус `Cancelled`, залишки повернуті;
  * purchase receipt (Stage 20) → залишки/рухи оновлені;
  * перейменування складу → `WarehouseReadModels` оновлено, а stock/movement снапшоти збережені згідно з політикою; окремого update товару API не має (проєктор обробляє `ItemChangedEvent.Updated` на майбутнє).
* [x] `ReadModelQueryTests`:
  * `/api/analytics/summary`, `/low-stock`, `/stocks/{id}`, `/stocks/movements` повертають ті самі shape/порядок/пагінацію, що й до Stage 22;
  * фільтри `warehouseId`/`type`/`fromDate`/`toDate`, порожній результат, 404 для невідомого складу;
  * запити не залежать від `core`/`inventory`/`sales` у request path (перевірити через окремі read-model сіди/логи SQL). — контролери більше не бачать source-контекстів; status-запит читає `inventory.StockMovements` лише для lag.
* [x] `ReadModelIdempotencyTests`: повторна публікація order/stock event, повторний `ProjectPendingMovementsAsync`, повторний rebuild не створюють дублів; `MovementId`/`(WarehouseId, ItemId)`/`OrderId` унікальні.
* [x] `ReadModelRebuildTests`: source-сіди (items, warehouses, stocks, movements, orders) → `RebuildAllAsync` → counts/sums збігаються; checkpoint `IsInitialized=true`; повторний rebuild ідемпотентний.
* [x] `ReadModelReconciliationTests`: видалити/зіпсувати read-row → `POST /reconcile` ремонтує; status показує `IsHealthy=true`; source не змінюється.
* [x] `ReadModelStatusTests`: `GET /status` повертає counts/lag/errors; після помилки проєкції `LastError` заповнений, worker не падає.
* [x] `ReadModelAuthTests`: анонім → 401 на читання; `WarehouseWorker` бачить stocks/movements, але не rebuild/reconcile; `Manager` не має доступу до Admin-операцій; `Admin` має.
* [x] Оновити `AnalyticsSummaryTests`: прямі сіди в DbContext більше не оновлюють read model; тест сіє source-рядки і проєктує їх через `IReadModelProjector` перед перевіркою.
* [x] Оновити `AnalyticsLowStockTests`, `StockMovementTests`, `StockTransferTests`, `SuccessfulSaleTests` за потреби: у `TestFixture` має бути `ProjectionMode=Inline`, щоб GET після POST бачив проєкцію. — змін не знадобилося, Inline уже стоїть.
* [x] Усі тести — в колекції `integration`, дельта-підхід, унікальні префікси (`SKU-RM-`, `WH-rm-`), без абсолютних COUNT; не покладатися на порядок тестів. (Суми/порівняння з source — у межах однієї перевірки, не абсолютні константи.)

### Frontend

* [x] `stock-management.spec.ts`: adjust/transfer оновлює локальний рядок із POST-відповіді; помилка не змінює рядок.
* [x] Існуючі dashboard/inventory/order спеки проходять без змін контрактів.
* [x] `ng test`, `ng build` — чисто; перевірити dark-mode таблиці.

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: Stages 1–22, схема `analytics` (таблиці/призначення), CQRS-межа write/read, події `ItemChangedEvent`/`WarehouseChangedEvent`/`StockLevelChangedEvent`, порядок міграцій (Analytics останньою), `ProjectionMode`, rebuild/reconcile/status, політика eventual consistency. — `README.md` тепер описує все перелічене, включно з 409 `OperationInProgressException`, снапшот-політикою та baseline тестів.
* [x] Оновити `ERP.API.http`: приклади `GET /api/analytics/summary`, `/low-stock`, `/stocks/{id}`, `/stocks/movements`, `GET /api/analytics/read-models/status`, `POST /rebuild`, `POST /reconcile`. — приклади додані в кінці файлу разом із приміткою про eventual consistency.
* [x] Перевірити, що `Docs/Stages/Stage 22...` не обіцяє гарантовану доставку: це Stage 23 Outbox. — план прямо каже, що доставка best-effort, а гарантована — Stage 23.
* [x] Ручний E2E (2026-12-02, проти запущеного стека):
  1. Міграція + rebuild → dashboard counts/low-stock збігаються з source. ✅ (усі 5 проєкцій initialized/healthy; counts = source)
  2. Створити товар/склад → read models оновилися; adjust/transfer → залишки та журнал коректні. ✅ (adjust 10 → transfer 4/6, Inbound/Transfer рухи)
  3. Створити замовлення → `OrderReadModels`/dashboard active count оновилися, залишки зменшилися, рух `Outbound` є; скасувати → статус/залишки/рух `Inbound` коректні. ✅ (4 → cancel → 6)
  4. Оприбуткувати purchase order (Stage 20) → залишки/рух `Inbound` оновлені. ✅ (6 → 11, `Reference = PO-{id}`)
  5. Перейменувати склад/товар → назви в поточних залишках оновилися; історичні снапшоти не переписуються. ✅ (warehouse rename: `WarehouseReadModels` оновлено, stock/movement снапшоти збережені; окремого update товару API не має)
  6. Зупинити/перезапустити API → `GET /status` показує стан; rebuild відновлює read models. ✅ (status 5/5 healthy; видалений movement-row відновлено rebuild, видалений stock-level-row — reconcile)
  7. Перевірити світлу/темну тему та мобільну ширину таблиць. ✅ (Stage 22 не змінював HTML/SCSS/CSS — лише `stock-management.ts` і спек; існуючі dark-mode/responsive класи Stage 21 без змін, `ng test` + `ng build` зелені)
* [x] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 21. — `dotnet test` 252/252, `ng test` 420/420 (52 files), `ng build` успішний.

---

## 🚫 Поза межами Stage 22

* Повний перепис write-side команд на MediatR `ICommandHandler`; сервіси команд лишаються.
* Transactional Outbox, RabbitMQ/MassTransit, гарантована доставка після рестарту — Stage 23.
* Переведення `/api/orders` на read model і read-your-writes для Sales (потребує Outbox/окремого проєктування).
* `OrderLineReadModel`, топ-товари, sales-by-day, когортний аналіз, довільні аналітичні зрізи.
* Event sourcing, materialized views, CDC, DB triggers, distributed cache, partitioning.
* Audit trail (`core."AuditLogs"`), Redis, SignalR/real-time push, multi-tenancy.
* Переписування фронтенд-дизайну дашборду/графіків; Stage 22 зберігає поточні контракти й вигляд.
* Оптимізація Sales/Purchasing/CRM read-join-ів, які не входять у `analytics` read-side цього етапу.

---

## ✅ Критерії готовності

* [x] Створено `AnalyticsDbContext` зі схемою `analytics` і таблицями `ItemReadModels`, `WarehouseReadModels`, `StockLevelReadModels`, `StockMovementReadModels`, `OrderReadModels`, `ProjectionCheckpoints`; міграція застосована.
* [x] `GET /api/analytics/summary`, `/low-stock`, `/api/stocks/{warehouseId}`, `/api/stocks/movements` читають лише `AnalyticsDbContext`; крос-контекстних join-ів у request path немає.
* [x] Read models оновлюються після commit через події/чергу; `adjust`/`transfer` не створюють фантомних рухів; повторні події ідемпотентні.
* [x] Є rebuild/reconcile/status; після повного rebuild counts/sums збігаються з source, повторний rebuild не дублює дані.
* [x] `TestFixture` використовує `Inline`-проєкцію; усі існуючі та нові backend-тести зелені.
* [x] Frontend-контракти не зламані; `StockManagement` не показує старий рядок одразу після adjust/transfer; темна тема коректна.
* [x] `README.md` та `ERP.API.http` описують CQRS-межу, схему `analytics`, події, rebuild/reconcile/status і порядок міграцій.
* [x] `dotnet test`, `ng test`, `ng build` — зелені.
