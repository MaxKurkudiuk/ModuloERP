# 📋 План: межі сервісів і розв'язання модулів (Stage 31)

Перед фізичним виокремленням сервісів треба прибрати код, який тримає модулі разом: прямі посилання Finance → Sales (запис `Order.PaymentStatus`, `ISalesService`), Analytics → `CoreDbContext`/`InventoryDbContext`/`SalesDbContext`, Inventory/Sales/Purchasing → `CoreDbContext` (каталог), CRM/Delivery → Sales, Purchasing → Inventory, а також in-process обробники, що змінюють чужі дані. Цей етап фіксує **context map**, переводить усі міжконтекстні взаємодії на контракти + шину і вводить архітектурні тести, які не дадуть зв'язності повернутися.

> **Стан на старт (після Stage 30).** RabbitMQ + MassTransit працюють; `ERP.Contracts` (16 інтеграційних подій + конверт `IntegrationEvent`) і `ERP.Messaging` існують; у `Dual`-режимі контракти йдуть через outbox/inbox, а `IntegrationEventBridge` перекладає їх у legacy MediatR-події (невідомий тип контракту → `null`, невідоме enum-значення → retryable `InvalidOperationException`). `docker-compose.yml` вмикає `Messaging__Mode: "Dual"` для контейнера API (коміт 31.0), дефолт застосунку — `InProcess`.
>
> **Фактичний борг зв'язності на 2026-12-22** (перевірено по коду; деталі й таблиця — `Docs/Architecture/Context-Map.md`):
> * **Finance ↔ Sales:** `InvoiceService` інжектить `SalesDbContext` + `ISalesService` (читає `sales."Orders"` у sync і пише `PaymentStatus` через `UpdateOrderPaymentStatusAsync`); `FiscalService` інжектить `ISalesService` (`GetOrderAsync`); `FinanceOrderStatusChangedConsumer` та `OrderStatusChangedCommittedEventHandler` парсять статус у Sales `OrderStatus`; csproj посилається на Sales.
> * **Analytics → Core/Inventory/Sales:** `ReadModelProjector`, `ReadModelRebuildService`, `ReadModelReconciliationService` (Core+Inventory+Sales), `ReadModelStatusService` (Core+Inventory) інжектять чужі DbContext-и; запити/консьюмери/сутності тягнуть типи Sales/Inventory; csproj посилається на Inventory+Sales. (Сервісу `AnalyticsService` вже немає — його видалено у Stage 22.)
> * **Каталог (`core."Items"`):** прямі `CoreDbContext`-читання в `InventoryService` (`AdjustStockAsync`, `TransferStockAsync`), `StockMovementExportService`, `SalesService.CreateOrderAsync` і в Purchasing (`SupplierService`, `PurchaseOrderService`, `ReorderService`).
> * **CRM ↔ Sales:** `CustomerReconciliationService` інжектить `SalesDbContext`; `OrderEventService`, `CustomerMetricsService`, `CustomerOrder`, `CustomerOrderProjection` використовують `ERP.Modules.Sales.Entities` (`Order`, `OrderStatus`).
> * **Delivery ↔ Sales:** `DeliveryService` інжектить `ISalesService` (`GetOrderAsync`, `UpdateOrderDeliveryAsync`, `UpdateOrderStatusAsync`); `ShipmentStatusService` використовує Sales `OrderStatus`.
> * **Purchasing ↔ Inventory:** `ReorderService`, `PurchaseOrderService` інжектять `InventoryDbContext` (склади/залишки).

---

## 🧭 Ключові рішення етапу

* **Один контекст = один власник даних.** Кожен модуль читає/пише лише свою схему. Чужі дані — через API-контракт або локальну проєкцію, наповнену подіями.
* **Finance більше не пише в Sales.** Оплата інвойсу публікує `InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent`; Sales-консьюмер оновлює `PaymentStatus`. UI отримує `202 Accepted` або оптимістичний статус і перечитує інвойс; остаточна узгодженість — за секунди.
* **Analytics — тільки read models.** Жодних `CoreDbContext`/`InventoryDbContext`/`SalesDbContext` у `ReadModelProjector`, `ReadModelRebuildService`, `ReadModelReconciliationService`, `ReadModelStatusService` чи analytics-запитах. Усі KPI та low-stock рахуються з `analytics`-проєкцій, які наповнюються подіями (Stage 22 + 30).
* **Каталог — через абстракцію.** `ICatalogReader` (контракт) з in-process реалізацією зараз і HTTP-реалізацією після Stage 32/34; усі прямі `CoreDbContext`-читання каталогу (Inventory, Sales, Purchasing) переходять на нього/проєкцію. Додатково — локальна проєкція `ItemSnapshot` для тих, кому потрібні назви/ціни без синхронного виклику.
* **Залишкові зв'язки — у Кроці 4.** CRM → Sales, Delivery → Sales і Purchasing → Inventory закриваються тими самими патернами: власні проєкції з подій, контракти читання/запису в `ERP.Contracts`, події для синхронізації замість прямих сервісних викликів; жодних `ProjectReference` між модулями.
* **Контракти замість `ProjectReference` між модулями.** Дозволені посилання: `Module → ERP.Core`, `Module → ERP.Contracts`, `Module → ERP.Messaging`. Заборонено: `ModuleA → ModuleB`.
* **API-контракти стабільні.** Маршрути `/api/...` не змінюються; фіксуємо таблицю «маршрут → майбутній сервіс», щоб gateway у Stage 32 мав готову карту.
* **Українські тексти, доступи.** Повідомлення про помилки — українською; нові адмін-ендпоінти — лише `Admin`; UI не змінюється.

---

## 🗺 Крок 1. Context map і ADR

* [x] Створити `Docs/Architecture/Context-Map.md`:
  * таблиця контекстів (Core/Identity, Inventory, Sales, Finance, Analytics, Purchasing, CRM, Delivery), їх відповідальність, власні таблиці, публіковані/споживані події;
  * типи зв'язків: *customer/supplier* (Sales → Inventory), *conformist* (усі → Contracts), *published language* (integration events);
  * заборонені зв'язки (shared database, direct calls у чужі DbContext).
* [x] Додати ADR:
  * `Docs/ADR/0002-database-per-service.md` — чому схеми стають окремими БД;
  * `Docs/ADR/0003-eventual-consistency-payment-status.md` — чому Finance не пише в Sales і як UI це витримує;
  * `Docs/ADR/0004-contracts-versioning.md` — правила еволюції подій.
* [x] Зафіксувати словник термінів (українською) для домену: замовлення, резерв, інвойс, проведення, рух складу.

<!--
Крок 1 виконано 2026-12-22 (гілка features/stage-31_Service-Boundaries-Decoupling).
Створено: `Docs/Architecture/Context-Map.md` — таблиця 8 контекстів (схеми,
ownership-таблиці, published/consumed events), статуси 16 контрактів
(7 active / 1 published-no-consumer / 8 dormant), типи зв'язків (customer/
supplier, conformist, published language + supplementary shared kernel/ACL),
заборонені зв'язки, інвентар поточних боргів зв'язності (debt table) з
покриттям за Кроками, словник термінів (українською: замовлення, резерв,
інвойс, проведення, рух складу) — у складі Context-Map.md; ADR
`0002-database-per-service.md`,
`0003-eventual-consistency-payment-status.md`, `0004-contracts-versioning.md`.
Carry-over 31.0 landed (коміт afa4a73): `docker-compose.yml` erp_api env
`Messaging__Mode: "Dual"` + коментар (контейнер API працює в Dual; дефолт
застосунку лишається InProcess).
Прогалину плану закрито 2026-12-22: Крок 4 розширено на залишкові зв'язки
CRM → Sales, Delivery → Sales, Purchasing → Inventory та прямі читання
каталогу з Purchasing; `FiscalService` → `ISalesService` винесено окремим
чекбоксом Кроку 2. Нумерацію Кроків 5–6 не змінено (архітектурні тести —
Крок 5).
-->

---

## 🔗 Крок 2. Розв'язання Finance ↔ Sales

* [x] Прибрати з `InvoiceService` залежності `SalesDbContext` і `ISalesService` (усі `using ERP.Modules.Sales.*`): sync інвойсів (`SyncInvoicesAsync`) знаходить пропущені замовлення через Finance-проєкцію/контракт читання, а не читає `sales."Orders"` напряму.
* [x] Прибрати з `FiscalService` ін'єкцію `ISalesService`: дані замовлення (`TotalAmount`, `CustomerName`) брати з Finance-проєкції (напр., з `OrderCommittedIntegrationEvent`/інвойсу) або контракту читання.
* [x] Замінити `Sales.Entities.OrderStatus` у `FinanceOrderStatusChangedConsumer` та `OrderStatusChangedCommittedEventHandler` на contract-owned статус (порівняння `"Paid"` за `OrderStatusChangedIntegrationEvent.NewStatus`, без залежності від Sales).
* [x] Прибрати `ProjectReference` на `ERP.Modules.Sales` з `ERP.Modules.Finance.csproj`.
* [x] Публікувати події в тій самій транзакції, що й зміна інвойсу (bus outbox):
  * `InvoicePaidIntegrationEvent { InvoiceId, OrderId, Amount, Currency }`;
  * `InvoiceVoidedIntegrationEvent { InvoiceId, OrderId, Reason }`.
  * `PaidAt`/`VoidedAt` окремими полями не дублювати — момент факту несе `IntegrationEvent.OccurredAt` (ADR 0004).
* [x] Додати в `ERP.Modules.Sales` консьюмери `InvoicePaidConsumer` і `InvoiceVoidedConsumer`:
  * `Paid` → `Order.PaymentStatus = Paid`;
  * `Voided`/`Refunded` → `Unpaid` (або `Refunded`, якщо додано в enum);
  * ідемпотентність за `(OrderId, InvoiceId, EventType)`.
* [x] Після зміни `PaymentStatus` Sales публікує `PaymentStatusChangedIntegrationEvent` (outbox), щоб Analytics/CRM отримували результат без прямого читання Sales.
* [x] `PATCH /api/finance/invoices/{id}/status`: повертати `200` з оновленим інвойсом, але **не** гарантувати синхронне оновлення замовлення; додати в DTO поле `paymentSyncPending` (або еквівалент), щоб UI міг показати «Синхронізація…».
* [x] Прибрати з `InvoiceService` прямий виклик `UpdateOrderPaymentStatusAsync`; метод у `ISalesService` лишити для внутрішнього використання Sales (або видалити, якщо не потрібен).
* [x] Оновити тест `CancelPendingOrder_InvoiceBecomesVoid` та інші тести оплати: перевіряти подію + стан після обробки консьюмером.

<!--
Крок 2 виконано 2026-12-22 (гілка features/stage-31_Service-Boundaries-Decoupling;
коміти 31.2.x ще не зроблені). Відхилення від тексту чекбоксів (фактична
реалізація; деталі — Docs/ADR/0003 «Implementation notes» + Docs/STATE.md):
1. Публікація — НЕ в тій самій транзакції, а post-commit через Stage 23 журнал
   (рішення D1): Journal CoreDbContext не спільний з транзакцією інвойсу, а
   UseBusOutbox-interception відкладено (MT 8.5.13 collapse IScopedBusContext-
   Provider — коментар у MessagingExtension.cs). OccurredAt несе момент факту
   (PaidAt/VoidedAt не дублюються) — як і за планом.
2. Ім'я консьюмерів — з module-prefix: SalesInvoicePaidConsumer /
   SalesInvoiceVoidedConsumer (конвенція іменування черг Stage 30 Крок 5).
3. Ідемпотентність — state-based (same-status early return у
   UpdateOrderPaymentStatusAsync пропускає і репабліш); one-shot переходи
   інвойсу покривають плановий ключ (OrderId, InvoiceId, EventType) для
   досяжних послідовностей; конкурентна дублікація — документований gap
   (MT inbox dedup → Stage 33+). Термінальна невідповідність (Cancelled) →
   propagate → bounded retry → DLQ (аномалія видима ops).
4. paymentSyncPending — поле є (JSON camelCase), true лише на реальному
   переході в Paid/Void; UI-індикатор «Синхронізація…» свідомо відкладено в
   окремий крок (Крок 2 — без UI-змін; TS-модель InvoiceDto синхронізовано).
5. Тести — покриття payment-propagation у новому FinanceSalesDecouplingTests
   (7 тестів); CancelPendingOrder_InvoiceBecomesVoid лишився стверджувати, що
   скасування замовлення НЕ сторнує інвойс (існуюча семантика Stage 19.3);
   оновлені FinanceConsumerTests (проєкція), FiscalReceiptTests (seed через
   реальний event-шлях), CrmOrderLoyaltyTests (seed проєкції).
6. Проєкція finance."CommittedOrders"/"CommittedOrderLines" (міграція
   20261222163123_AddCommittedOrderProjections) — БЕЗ backfill (свідоме
   рішення: cross-schema SQL у Finance-міграції порушив би ADR 0003
   database-per-service). Покриває замовлення, закомічені після міграції;
   ручна процедура для legacy — re-publish OrderCommitted або ручний INSERT.
7. Синхронізація оплати працює лише в Dual/Broker-режимах (контейнерний стек
   = Dual): в InProcess консьюмери не реєструються, bridge map-ить три події
   у null — факт journal-иться, але не доставляється.
-->

---

## 📊 Крок 3. Analytics без чужих DbContext

* [x] Прибрати з Analytics ін'єкції чужих DbContext-ів: `ReadModelProjector`, `ReadModelRebuildService`, `ReadModelReconciliationService` (Core+Inventory+Sales) і `ReadModelStatusService` (Core+Inventory) не мають залежати від `CoreDbContext`/`InventoryDbContext`/`SalesDbContext`.
* [x] Прибрати з analytics-коду `using ERP.Modules.Sales.*` / `using ERP.Modules.Inventory.*` (запити, консьюмери, event handlers, `OrderReadModel`, `StockMovementReadModel`) — власні DTO/контракти замість типів сусідів.
* [x] Переконатися, що після заміни типів сусідів запити лишаються виключно на read models (KPI вже рахуються з `ItemReadModels`/`WarehouseReadModels`/`OrderReadModels`, low-stock — з `StockLevelReadModels`); усі шість хендлерів (`GetDashboardSummaryQuery`, `GetLowStockQuery`, `GetSalesDynamicsQuery`, `GetOrdersByWarehouseQuery`, `GetStockLevelsQuery`, `GetStockMovementsQuery`) уже інжектять лише `AnalyticsDbContext` (Stage 22).
* [x] Переконатися, що проєкції оновлюються подіями (`ItemChangedIntegrationEvent`, `StockLevelChangedIntegrationEvent`, `OrderCommittedIntegrationEvent`, `OrderStatusChangedIntegrationEvent`, `OrderCancelledIntegrationEvent`, `WarehouseChangedIntegrationEvent`, `PurchaseOrderReceivedIntegrationEvent`) і після рестарту відновлюються (replay); якщо payload події бракує для проєкції (напр., `StockLevelChangedIntegrationEvent` несе лише ключ) — розширити контракт backward-compatible полем або читати через контракт, не через чужий DbContext.
* [x] `ReadModelRebuildService`/`ReadModelReconciliationService`/`ReadModelStatusService` переводяться на власні проєкції + журнал подій/контракти читання (без читання Inventory/Sales/Core БД).
* [x] Після міграції сервісів переконатися, що наявні rebuild/reconcile (`POST /api/analytics/read-models/rebuild` + `POST .../reconcile`, `GET .../status` — `ReadModelsController`, лише `Admin`, Stage 22 Крок 6) повністю перераховують проєкції з журналу подій/власних проєкцій без читання чужих БД (маршрут уже є — не додавати новий).
* [x] Прибрати з `ERP.Modules.Analytics.csproj` посилання на `ERP.Modules.Inventory` і `ERP.Modules.Sales`; залишити лише `ERP.Core` (для спільних примітивів) і `ERP.Contracts`.

<!--
Крок 3 план вирівняно 2026-12-22 після комітів 31.2.1–31.2.9 (dc0f021..fbd05ff).
Верифіковано grep-ом: (1) усі шість analytics-хендлерів запитів уже інжектять
лише `AnalyticsDbContext` і читають read models (Stage 22) — зовнішній зв'язок
запитів це імпорти типів (`Sales.Entities` у 3 хендлерах, `Inventory.DTOs` у
2), які покриває другий чекбокс; (2) rebuild-ендпоінт уже існує —
`POST /api/analytics/read-models/rebuild` (+ `.../reconcile`, `GET .../status`,
`ReadModelsController`, Admin-only, Stage 22 Крок 6) — план не додає нового
маршруту; (3) зовнішні ін'єкції DbContext підтверджені:
`ReadModelProjector`/`ReadModelRebuildService`/`ReadModelReconciliationService`
(Core+Inventory+Sales), `ReadModelStatusService` (Core+Inventory); (4)
`StockLevelChangedIntegrationEvent` справді несе лише ключ (WarehouseId,
ItemId); (5) `ERP.Modules.Analytics.csproj` = ERP.Core + ERP.Contracts +
ERP.Modules.Inventory + ERP.Modules.Sales — Крок 3 прибирає останні два.
Окремо: Sales із Кроку 2 публікує `PaymentStatusChangedIntegrationEvent`
(консьюмера нема) — якщо Analytics потрібні платіжні KPI, це окреме рішення,
не борг цього Кроку.
-->

<!--
Крок 3 виконано 2026-12-22 (гілка features/stage-31_Service-Boundaries-Decoupling;
коміти 31.3.x). Відхилення від тексту чекбоксів (фактична реалізація; деталі —
Docs/STATE.md, секція «Крок 3»):
1. Чекбокс про тригери проєкції (перелік подій): пару PurchaseOrderReceived
   знято — ефект прийняття покритий фактилями StockLevelChanged (+Quantity) /
   StockMovementRecorded; замість неї додано StockMovementRecorded-тригер
   (хендлер + консьюмер) — лічильник Analytics лишається 7 хендлерів +
   7 консьюмерів (1:1 заміна, не зростання).
2. Чекбокс про сервіси (джерело rebuild/reconcile/status): Stage 23 журнал
   через новий read-контракт IIntegrationEventJournal (ERP.Core/Messaging) —
   не «контракти читання». rebuild = keyset-replay (orders — два disjoint-
   проходи через немонотонність Guid-курсора; contract-era horizon: legacy
   MediatR-рядки журналу до Stage 30 Крок 6 не реплераються — rebuild для них
   деструктивний, reconcile — ні); reconcile = latest-fact-per-key
   журнал↔read models; status = власні counts + чекпойнти + журнал-backlog;
   спільний ReadModelRebuildGate → overlap = 409.
3. Enum-дзеркала OrderStatus/StockMovementType — власні enum-и Analytics з
   ідентичними іменами/порядком до Sales/Inventory-джерел; ті самі рядки в БД
   (HasConversion<string> + імена членів) → жодної міграції (db-migrations:
   NO MIGRATION NEEDED).
4. Контракти (ADR 0004): StockLevelChanged + int? Quantity (null = рядок до
   Кроку 3 → skip); StockMovementRecorded активровано (+CreatedBy +
   legacy-контрчаст StockMovementRecordedEvent через міст);
   OrderCancelledCommittedEvent + WarehouseId/Items (additive, Finance
   ігнорує).
5. Зовнішній API не змінено: mirror-DTO (StockLevelDto/StockMovementDto/
   StockMovementQuery) JSON байт-у-байт ідентичні Inventory-оригіналам,
   StocksController binds GET-ендпоінти через аліаси (export — Inventory-типи);
   numeric-серіалізація enum-ів без змін → frontend не чіпали.
6. Тести: 412 passed / 0 failed / 0 skipped (білд ERP.API — 0 errors /
   0 warnings); TestFixture.DrainOutboxAsync тепер лупує RunOnceAsync, доки
   журнал не спорожніє (кап 20) — 2-хоповий каскад OrderCommitted →
   ORDER-/ORD- факти.
-->

---

## 📚 Крок 4. Каталог, залишки та залишкові зв'язки через контракти

### Каталог і `ICatalogReader`

* [x] Визначити в `ERP.Contracts`:
  ```csharp
  public interface ICatalogReader
  {
      Task<CatalogItemSnapshot?> GetItemAsync(int itemId, CancellationToken ct = default);
      Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(IEnumerable<int> ids, CancellationToken ct = default);
  }

  public sealed record CatalogItemSnapshot(int Id, string Code, string Name, decimal BasePrice);
  ```
* [x] Додати in-process реалізацію `CoreCatalogReader` (зараз) і HTTP-реалізацію `HttpCatalogReader` (після Stage 32/34) з Polly-політиками (timeout 2 с, retry 2, circuit breaker).
  * **2026-12-23:** in-process `CoreCatalogReader` (`ERP.Core/Services`, scoped, `CoreExtension`) landed; HTTP-реалізація `HttpCatalogReader` + Polly-політики — **Stage 32/34** (разом з HTTP-клієнтами `IOrderReader`/`IInventoryReader`).
* [ ] Додати `ItemSnapshot`-проєкцію в Inventory/Sales/Purchasing (опційно), щоб уникнути синхронного виклику під час створення замовлення: наповнюється `ItemChangedIntegrationEvent`, використовується для назв і цін, а «свіжість» перевіряється при коміті.
  * **Відхилення D2' (2026-12-23, одобрено рев'ю): ВІДКЛАДЕНО.** Чекбокс в плані позначений «опційно»; in-process reader = локальний запит, тож проєкція не дає виграшу до HTTP-розділення — має сенс після Stage 32/34 (коли синхронний виклик стане зовнішнім).
* [x] Замінити прямі `CoreDbContext`-запити на `ICatalogReader`/проєкцію і прибрати `CoreDbContext` з:
  * Inventory — `InventoryService` (`AdjustStockAsync`, `TransferStockAsync`), `StockMovementExportService`;
  * Sales — `SalesService.CreateOrderAsync`;
  * Purchasing — `SupplierService`, `PurchaseOrderService`, `ReorderService`.
* [x] Задокументувати, які дані каталогу є «довідниковими» (name/code/price snapshot) і як обробляється зміна ціни під час оформлення (історична ціна знімається на момент створення замовлення).
  * **2026-12-23:** виконано — коментарі `SalesService` (pricing через `ICatalogReader` до коміту) + ADR 0004 §5 (snapshot — історичний факт); name/code деградують до «—» при відсутньому snapshot; опис у STATE/Context-Map.

### Залишкові зв'язки (додано 2026-12-22)

* [x] **CRM → Sales:** прибрати `SalesDbContext` і `Sales.Entities` з CRM:
  * `CustomerReconciliationService` звіряє/перебудовує CRM-проєкцію (`CustomerOrders`) з журналу CRM-подій або контракту читання замовлень Sales, а не читає `sales."Orders"` напряму;
  * `OrderEventService`, `CustomerMetricsService`, `CustomerOrderProjection`, `CustomerOrder` переходять на CRM-власний статус/contract-status string замість `Sales.Entities.OrderStatus`/`Order`;
  * прибрати `ProjectReference` на `ERP.Modules.Sales` з `ERP.Modules.CRM.csproj`.
* [x] **Delivery → Sales:** прибрати `ISalesService` і `Sales.Entities` з Delivery:
  * читання замовлення (для створення відправлення) — через контракт читання або локальну проєкцію з `OrderCommittedIntegrationEvent`/`OrderStatusChangedIntegrationEvent`;
  * запис у Sales (трекінг, провайдер, вартість доставки, статус `Shipped`) — події Delivery → Sales + Sales-консьюмер замість синхронних `UpdateOrderDeliveryAsync`/`UpdateOrderStatusAsync`;
  * `ShipmentStatusService` не використовує `Sales.Entities.OrderStatus` (contract-status string/власний enum);
  * прибрати `ProjectReference` на `ERP.Modules.Sales` з `ERP.Modules.Delivery.csproj`.
* [x] **Purchasing → Inventory:** прибрати `InventoryDbContext` з `ReorderService` і `PurchaseOrderService`:
  * проєкція складів/залишків у Purchasing наповнюється `WarehouseChangedIntegrationEvent`/`StockLevelChangedIntegrationEvent` (за потреби розширити payload quantity) або контрактом читання Inventory;
  * перевірка існування складу/товару — з проєкції/`ICatalogReader`, а не з `InventoryDbContext`;
  * прибрати `ProjectReference` на `ERP.Modules.Inventory` з `ERP.Modules.Purchasing.csproj`.
  * **Відхилення D5' (2026-12-23, одобрено рев'ю):** замість projection-first — read-контракт `IInventoryReader` (`ERP.Contracts/Inventory`: `GetWarehousesAsync` → `WarehouseSnapshot`, `GetStockAsync` → `StockSnapshot`; in-process `InventoryReader`). Обґрунтування: lookup-читання потребують live-кількостей (reorder-пропозиції) і точних відповідей про існування (валідація складу), які проєкція наближає лише до наступної події; текст вище прямо допускає «або контрактом читання Inventory».
* [x] Нові/розширені контракти — immutable records у `ERP.Contracts` без залежностей (ADR 0004), з outbox-публікацією в транзакції зміни; оновити `Context-Map.md`/ADR за фактичною реалізацією.
  * **2026-12-23:** контракти landed (16→18: `ShipmentSynced`/`ShipmentDelivered` + три read-контракти; immutable, zero references). Відхилення: публікація — post-commit через журнал Stage 23 (прецедент D1 Кроку 2 / D3 Кроку 3 — транзакційна перехоплена публікація відкладена, MT 8.5.13). `Context-Map.md` оновлено цю сесію; ADR 0001/0004 («16 подій») — окреме оновлення (поза scoped-файлами Кроку 4).

<!--
Крок 4 виконано 2026-12-23 (гілка features/stage-31_Service-Boundaries-Decoupling;
production+тести готові до коміту 31.4.1–31.4.12). Деталі — Docs/STATE.md,
секція «Крок 4». Ключове:
1. Нуль міжмодульних ProjectReference (CRM/Delivery ↛ Sales, Purchasing ↛
   Inventory) + каталог через ICatalogReader; нуль міграцій (db-migrations:
   enum-дзеркало CustomerOrderStatus байт-ідентичне Sales OrderStatus,
   HasConversion<string> без змін).
2. Відхилення D2': ItemSnapshot-проєкцію відкладено до Stage 32/34 (план :203
   — «опційно»; in-process reader = локальний запит).
3. Відхилення D5': Purchasing ↛ Inventory через read-контракт IInventoryReader
   замість projection-first (план :222 прямо допускає контракт читання;
   lookup-читання потребують live-кількостей і точних відповідей про існування).
4. Delivery-дзеркало — варіант A (рішення користувача, фікс review High #1):
   посткомітні ShipmentSynced/ShipmentDelivered + bus-консьюмери +
   bridge-хендлери у Sales (дзеркало працює в кожному режимі
   InProcess/Dual/Broker; Dual — обидві половини ідемпотентно).
5. CRM reconcile — replay журналу Stage 23 (два disjoint-проходи, keyset
   (OccurredAt, Id)) + status guard (security Medium-2): статус існуючої
   проєкції переписується лише при наявності transition-факту в журналі.
6. HTTPCatalogReader (план :202) — Stage 32/34; Polly-політики — разом з ним.
   Carry-over: read-контракти без ліміту списків ids — стеля разом з
   HTTP-клієнтом (security Low-1).
7. Тести: 425/425 (базлайн 412 + 13: DeliverySalesMirrorTests 8 bus-half
   harness, CrmReconciliationTests status-guard 2, ReadContractTests 3).
-->

---

## 🧱 Крок 5. Архітектурні тести та заборонні правила

* [x] Додати проєкт `ERP.ArchitectureTests` (xUnit + `NetArchTest.Rules`):
  * `ERP.Modules.*` не посилаються на інші `ERP.Modules.*` (зокрема Analytics ↛ Inventory/Sales, Finance/CRM/Delivery ↛ Sales, Purchasing ↛ Inventory);
  * `ERP.Modules.*.Services` не залежать від `DbContext` інших модулів (Core, Inventory, Sales тощо);
  * `ERP.Contracts` не залежить від EF Core, MediatR, MassTransit;
  * усі integration events успадковують `IntegrationEvent`;
  * контролери не містять бізнес-логіки (лише виклик сервісу/валідатора).
  * **2026-12-25:** реалізовано — `ERP.ArchitectureTests` (xUnit 2.9.3 + NetArchTest.Rules 1.3.2 — latest; единий `ProjectReference` на ERP.API тягне весь production-граф transitively; metadata-only: без хоста/Testcontainers/БД; `IsPackable=false`; версії пакетів — з ERP.IntegrationTests), разом **96 тестів** (42+42+7+3+1+1 csproj)/~1s. 5 правил: (1) модулі ↛ модулі у двох шарах — reflection `GetReferencedAssemblies()` (літеральна заборона sibling ProjectReference, ловить і dead reference) + NetArchTest `NotHaveDependencyOn` (рівень використання типів; сегментні NamespaceTree — субпростори ловляться, верифіковано рев'юером за джерелом v1.3.2); (2) `ERP.Modules.<X>.Services` ↛ `ERP.Modules.<Y>.Data` (Y≠X) + ↛ `ERP.Core.Data` (kernel CoreDbContext = host-дані); (3) Contracts ↛ EF Core/MediatR/MassTransit (тип-рівень) + нуль проєктних посилань (рефлексія: жоден referenced assembly не «ERP.*/) + **bonus**: парсинг `ERP.Contracts.csproj` — нуль PackageReference/ProjectReference (повний пінінг ADR 0001; анкор — підйом від bin-каталогу до `ModuloERP.slnx`); (4) всі public non-abstract `*IntegrationEvent` (крім бази) успадковують `IntegrationEvent`; (5) контролери ↛ `ERP.Modules.*.Data` — scoped: host-винятки (Auth/Profile — ERP.Core.Data+EF, бо ERP.API hosts Core; Messaging — ERP.Messaging.Admin) свідомі й задокументовані в коментарях, повний whitelist «лише сервіси/валідатори» відкладено до Stage 32/34 (знахідка devops Low, прийнята). Знайдено і виправлено порушення правила 5: `RatesController.RefreshRates` інжив `FinanceDbContext` + inline NBU-upsert-цикл → перенесено в `ICurrencyRateService.RefreshRatesAsync` (fix — частина дельти Кроку 5).
* [x] Додати перевірку в CI: `dotnet test ERP.ArchitectureTests` як окремий крок (швидкий, без Testcontainers).
  * **2026-12-25:** шаг ПЕРЕД integration-тестами у test-job (fail-fast, ~1s, без Testcontainers); build-job будує solution — новий проєкт автоматично потрапляє в build; NuGet-кеш `hashFiles('**/*.csproj')` покриває новий csproj автоматично. Dockerfile свідомо НЕ змінювався: restore-COPY list = лише image-graph ERP.API (тест-проєкти туди не входять, як ERP.IntegrationTests); `.dockerignore` не ламається (bin/obj gitignore) — devops підтвердив.
* [x] Задокументувати правило в `AGENTS.md`/`README.md`: новий міжмодульний виклик — лише через `ERP.Contracts` + шину або HTTP-клієнт, ніколи через `ProjectReference` на сусідній модуль.
  * **2026-12-25:** AGENTS.md оновлено головною сесією (репо-мапа + правило міжмодульних викликів + Verification-команда з приміткою «no Docker»); README.md/README.ua.md — рядок `ERP.ArchitectureTests` у мапі репозиторію + речення, що границі enforce-яться arch-тестами.

<!--
Крок 5 виконано 2026-12-25 (гілка features/stage-31_Service-Boundaries-Decoupling;
production+тести готові до коміту 31.5.1–31.5.x). Деталі — Docs/STATE.md,
секція «Крок 5». Ключове:
1. ERP.ArchitectureTests: 5 правил, 96 тестів/~1s, metadata-only (без
   Docker/Testcontainers/БД); 7 модулів через AssemblyMarker-якорі,
   MemberData 7×6 упорядкованих пар; CI-шаг ПЕРЕД integration (fail-fast).
2. Правило 5 scoped: host-винятки (Auth/Profile — ERP.Core.Data; Messaging
   — ERP.Messaging.Admin) задокументовані; повний whitelist «лише
   сервіси/валідатори» — Stage 32/34 (devops Low, прийнята).
3. RatesController fix (31.5.1): порушення правила 5 знайдено тестом і
   виправлено — NBU-upsert переїхав у CurrencyRateService.RefreshRatesAsync
   (дата нормалізується як у GetRateAsync — review Low-1).
4. Dockerfile non-change: тест-проєкт поза image-graph ERP.API (як
   ERP.IntegrationTests) — devops підтвердив.
5. Верифікація: білд 0/0; arch 96/96; integration 425/425. Carry-over:
   HTTP-тест POST /rates/refresh з фейковим INbuRateService (окремий
   мікрокоміт); carry-overs Кроку 4 — чинні.
-->

---

## 🔢 Крок 6. Версіонування API та карта маршрутів

* [x] Додати версію API: `/api/v1/...` (сумісний аліас `/api/...` на перехідний період), щоб gateway міг маршрутизувати за префіксом.
  * **2026-12-25:** реалізовано — усі 23 контролери `[Route("api/...")]` → `[Route("api/v1/...")]` (механічно; `ReorderRulesController` `Created()` Location → canonical `/api/v1/purchasing/reorder-rules/{id}`; 4 XML-doc/code-коментарі → v1-шляхи); новий `ApiVersioningMiddleware` переписує legacy `/api/*` → `/api/v1/*` ПЕРЕД endpoint routing (segment-boundary safe — `/apiary` не чіпається; `^v\d+$` passthrough — v2/v3 не fold-яться у v1 → 404; query string зберігається; не-/api шляхи `/health`/`/metrics`/`/swagger` неторкані); у `Program.cs` явний `app.UseRouting()` після rewrite (піннить match-point). Frontend (`api.service.ts` base `/api`), nginx-прокси (`location /api/`), `ERP.API.http` і наявні 425 тестів свідомо лишились на аліасі (міграційний період); gateway (Stage 32+) маршрутизує за префіксом; згортання аліасу = видалення rewrite-шару. Swagger-doc уже був «v1» — шляхи в UI тепер відповідають canonical.
* [x] Створити `Docs/Architecture/Api-Route-Ownership.md`:

| Маршрут | Майбутній сервіс | Поточний модуль |
|---|---|---|
| `/api/auth/*`, `/api/profile/*`, `/api/users/*`, `/api/items/*`, `/api/core/*` | Core | `ERP.Core` / `ERP.API/Controllers` |
| `/api/warehouses/*`, `/api/stocks/*` | Inventory | `ERP.Modules.Inventory` |
| `/api/orders/*` | Sales | `ERP.Modules.Sales` |
| `/api/finance/*`, `/api/fiscal/*` | Finance | `ERP.Modules.Finance` |
| `/api/analytics/*` | Analytics | `ERP.Modules.Analytics` |
| `/api/purchasing/*` | Purchasing | `ERP.Modules.Purchasing` |
| `/api/crm/*` | CRM | `ERP.Modules.CRM` |
| `/api/delivery/*` | Delivery | `ERP.Modules.Delivery` |

  * **2026-12-25:** doc створено — `Docs/Architecture/Api-Route-Ownership.md`: таблиця «маршрут → майбутній сервіс» з реальними 23 контролерами в колонці «Поточний модуль/хост» (нюанс `StocksController`: write/export — Inventory, GET-читання — Analytics-queries over read models), секції API versioning (canonical/аліас/`v\d+` passthrough/хто на аліасі/план згортання), Error contract (фіксація кодів) і Correlation; на doc посилаються плани Stage 32 :5, 33 :5, 34 :5/:46.

* [x] Зафіксувати єдині формати помилок (`ProblemDetails` або поточний `ValidationProblem`) і коди: `400`, `401/403`, `404`, `409` (конфлікт стану/залишку), `422` (валідація бізнес-правил), `503` (недоступний downstream).
  * **2026-12-25:** фіксація — документація (`Api-Route-Ownership.md`), код НЕ змінювався (формат уже уніфікований): problem+json `{title, status, detail}` (`ExceptionHandlingMiddleware`) + ValidationProblem 400 (FluentValidation). Уточнення семантики: 409 — конфлікт стану/залишку; **422 reserved** (валідація бізнес-правил нині не використовується — бізнес-правила map-яться на 409/400); 502 — upstream/кар'єр API надав невалідну/відхилену відповідь (`DeliveryApiException`; нині туди ж map-иться і carrier-down — розділення на 503 окремий майбутній крок, architect M-2); 503 — messaging broker недоступний (`MessagingUnavailableException`). Повний перехід на RFC7807 ProblemDetails — Stage 32+ (план :353).

* [x] Додати заголовок `X-Correlation-Id` (генерується gateway/клієнтом, протягується в логи й повідомлення).
  * **2026-12-25:** реалізовано — `CorrelationIdMiddleware` (приймає header; allowlist `^[A-Za-z0-9._-]{1,128}$`, інакше/invalid charset → GUID; ехо-иться у response; `BeginScope` у лог-сcope) + `CorrelationContext` (AsyncLocal, ERP.Core) + stamping у `EventPublisher` на publish-boundary (явне значення call-site always wins; background-публікації — null); CORS dev-policy експонує заголовок для browser-JS на :4200 (same-origin nginx flow не потребує). ADR 0004 §3 доповнено: `CorrelationId` — единий settable field envelope.

<!--
Крок 6 виконано 2026-12-25 (гілка features/stage-31_Service-Boundaries-Decoupling;
production-дельта готова до коміту 31.6.x). Деталі — Docs/STATE.md (окремий
пізніший прохід — фінальні числа тестів ще попереду). Ключове:
1. Версіонування: 23 контролери → `api/v1/...`; `ApiVersioningMiddleware`
   (rewrite `/api` → `/api/v1` ПЕРЕД endpoint routing, segment-boundary safe,
   `^v\d+$` passthrough — v2/v3 не fold-яться у v1) + явний `UseRouting()` у
   `Program.cs` (піннить match-point); frontend/nginx/`ERP.API.http`/наявні
   425 тестів свідомо на аліасі (міграційний період); Stage 32+ gateway —
   маршрутизація за префіксом, згортання аліасу = видалення rewrite-шару.
2. `Docs/Architecture/Api-Route-Ownership.md` створено (карта «маршрут →
   майбутній сервіс» з реальними контролерами + versioning/error-contract/
   correlation); ADR 0004 §3 доповнено (`CorrelationId` — единий settable
   field envelope, stamp-иться `EventPublisher` на publish-boundary).
3. Error-контракт зафіксовано як документацію (код НЕ змінювався): 422
   reserved; 502 — carrier/upstream (розділення carrier-down → 503 — окремий
   майбутній крок, architect M-2); 503 — messaging broker; повний RFC7807
   ProblemDetails — Stage 32+.
4. Correlation: `X-Correlation-Id` (allowlist, інакше GUID) → response echo →
   лог-сcope → `IntegrationEvent.CorrelationId` через `CorrelationContext`
   (AsyncLocal) + `EventPublisher` (явне значення call-site always wins;
   background-публікації — null); CORS dev-policy експонує заголовок.
5. Верифікація production-дельти: білд 0/0; arch 96/96; integration 425/425;
   рев'ю: security SECURE + architect APPROVED. Нові тести
   `ApiVersioningTests`/`CorrelationIdTests`/EventPublisher-harness — окремий
   коміт 31.6.x (test-writer); фінальні числа — у STATE пізніше.
-->

---

## 🧪 План тестів

* [x] `ArchitectureTests`: усі правила Кроку 5 зелені.
  * **2026-12-25 (аудит покриття):** `ERP.ArchitectureTests` — 96/96 green (5 правил Кроку 5 + bonus csproj-пінінг ADR 0001, 31.5.2); CI fail-fast-крок ПЕРЕД integration (31.5.3); metadata-only, без Docker.
* [x] `FinanceSalesDecouplingTests`:
  * [x] оплата інвойсу → подія `InvoicePaidIntegrationEvent` → `Order.PaymentStatus = Paid` (після обробки) → `PaymentStatusChangedIntegrationEvent`;
  * [x] сторно → `Unpaid`; повторна подія не змінює стан;
  * [x] `FiscalService` і `InvoiceService` не залежать від `ISalesService`/`SalesDbContext`; `FiscalService` працює з Finance-проєкцією/контрактом.
  * **2026-12-25 (аудит покриття):** клас існує — 7 тестів (FinanceSalesDecouplingTests.cs). Оплата→подія→Paid→republish: `PayInvoice_JournalsInvoicePaid_AndFlagsSyncPending` (:160) + `InvoicePaid_ConsumerAppliesPaid_AndRepublishesChanged` (:246); сторно→Unpaid, повторна подія — state-based no-op: `InvoiceVoided_Consumer_MapsToUnpaid` (:327) + `InvoicePaid_Redelivery_IsStateBasedNoOp_NoDuplicateRepublish` (:275).
  * **2026-12-25 (аудит покриття):** незалежність Fiscal/Invoice — структурно enforced rules 1+2 (Finance↛Sales reference; Finance.Services↛SalesDbContext/ERP.Core.Data; 96/96 green); поведінково: `FinanceConsumerTests.OrderCommitted_ConsumerCreatesInvoice_RepeatedCallSkips` (CommittedOrders-проєкція) + `FiscalReceiptTests.IssueOnPaid_CreatesSentReceipt` + `FinanceConsumerTests.OrderStatusChanged_Paid_IssuesFiscalReceipt`.
* [x] `AnalyticsReadModelTests`: KPI/low-stock рахуються лише з проєкцій; rebuild/reconciliation не читають чужі DbContext-и; після `rebuild` цифри збігаються з еталоном.
  * **2026-12-25 (аудит покриття):** класу з таким іменем немає — покриття розподілене. KPI/low-stock лише з проєкцій: `AnalyticsLowStockTests` (GetLowStock_ReturnsThinnestFirstWithJoinedNames, GetLowStock_RespectsCustomThreshold) + `ReadModelQueryTests` + rule 2 (Analytics.Services↛чужий .Data; Крок 3 — журнал через IIntegrationEventJournal, read-joins у чужі схеми заборонені). Rebuild/reconcile без чужих DbContext: `ReadModelRebuildTests` + `ReadModelReconciliationTests` (Reconcile_RepairsDeletedAndTamperedRowsWithoutTouchingSources тощо) + rule 2; після rebuild цифри з еталоном: `RebuildAll_RestoresReadModelsFromJournal`, `Rebuild_ReplaysSeededJournalRows_IntoReadModels`, `RebuildAll_Twice_IsIdempotent`.
* [x] `CatalogContractTests`: `ICatalogReader` повертає актуальні name/price; `ItemSnapshot`/проєкція оновлюється `ItemChangedIntegrationEvent`; HTTP-реалізація коректно деградує при таймауті; Inventory/Sales/Purchasing не інжектять `CoreDbContext`.
  * **2026-12-25 (аудит покриття):** фактичний клас — `ReadContractTests` (планове ім'я CatalogContractTests): `CatalogReader_ReturnsSnapshot_ForKnownItem_NullForUnknown` (актуальні name/price — live-читання через CoreCatalogReader) + `OrderReader_ReturnsSnapshot_ForKnownOrder_NullForUnknown` + `InventoryReader_ReturnsWarehouseAndStockSnapshots_AbsoluteQuantities`. «ItemSnapshot/проєкція оновлюється ItemChangedIntegrationEvent»: `AnalyticsConsumerTests.ItemChanged_ConsumerProjectsThePayloadNotTheCatalog` (:58 — ItemReadModels ← payload події, каталог ніколи не перечитується); module-local ItemSnapshot-проєкції немає — відхилення D2' (Крок 4), снапшот = live-читання контракту. «Не інжектять CoreDbContext» — rule 2 (enforced, green).
    * **HTTP-деградація при таймауті — N/A до Stage 32/34:** `HttpCatalogReader` + Polly ще не існують (зараз лише in-process `CoreCatalogReader`); покриття буде разом з HTTP-клієнтами (Крок 4 :203/:252).
* [x] `ResidualBoundaryTests`: CRM reconciliation/metrics працюють без `SalesDbContext`/`Sales.Entities`; події Delivery оновлюють замовлення в Sales без `ISalesService`; Purchasing будує склади/залишки з подій Inventory без `InventoryDbContext`.
  * **2026-12-25 (аудит покриття):** класу з таким іменем немає. CRM без SalesDbContext/Sales.Entities: `CrmReconciliationTests` (5 тестів: Reconcile_CreatesMissingProjection_AndRecalculatesMetrics, Reconcile_ReportsPointsDiscrepancy_WithoutTouchingLedger, Reconcile_CommittedOnlyFact_DoesNotRollBackPaidProjection, Reconcile_TransitionFact_CorrectsStaleProjection, Reconcile_AsManager_Returns403) + `CrmMetricsTests` (8) + rules 1+2 (CRM↛Sales, Крок 4). Delivery-події оновлюють замовлення без ISalesService: `DeliverySalesMirrorTests` (8 тестів: ShipmentSynced_ConsumerAppliesMirrorFields_ToOrder, ShipmentDelivered_ConsumerShipsThePaidOrder, redelivery/missing-order но-op-патерни) + rule 1. Purchasing будує склади/залишки — відхилення D5' (Крок 4): замість подій/проєкції read-контракт `IInventoryReader` (`ReadContractTests.InventoryReader_ReturnsWarehouseAndStockSnapshots_AbsoluteQuantities`) + rule 1 (Purchasing↛Inventory); формулювання плану («із подій Inventory») передувало D5'.
* [x] Регресія: усі наявні інтеграційні тести зелені після прибирання прямих залежностей.
  * **2026-12-25 (аудит покриття):** повний сют `ERP.IntegrationTests` — 444/444 green (2026-12-25, після Кроків 5-6; 425 існуючих + 19 нових (versioning/correlation)); `ERP.ArchitectureTests` 96/96; білд 0/0.

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: context map, правило «модулі не посилаються один на одного», нові події (включно з Delivery → Sales і Sales `PaymentStatusChanged`), `ICatalogReader` і контракти читання.
* [x] Оновити `Docs/Architecture/Context-Map.md` і ADR після фактичної реалізації (debt table → закриті пункти, нові контракти/події).
* [x] Оновити `ARCHITECTURE.md`: правило «модулі не посилаються один на одного» (arch-тести), Finance→Sales через події, Analytics — лише власні проєкції, каталог через `ICatalogReader`, CRM/Delivery/Purchasing — через контракти/проєкції, карта «маршрут → майбутній сервіс».
  * **2026-12-25 (stage-final sync):** README×2 — docs-посилання (`Context-Map.md`, `Api-Route-Ownership.md`, `Docs/ADR/`), snapshot-DTO в абзаці міжмодульних посилань, PaymentStatusChanged-репарш у рядку PATCH status, статус-рядок «Stages/Етапи 1–31»; `Context-Map.md` — статус Крок 5, debt-таблиця — усі 8 рядків закриті; ADR 0001–0003 — нотатки-актуалізації (0004 актуальний — не чіпав); `ARCHITECTURE.md` — v1/аліас/route-map у Function areas, `ICatalogReader`/`IInventoryReader` у Purchasing-row, 444 тестів.
* [x] Ручний E2E:
  1. оплатити інвойс → замовлення отримує `Paid` (перевірити в UI «Продажі»);
  2. сторнувати інвойс → `PaymentStatus` повертається;
  3. dashboard показує ті самі KPI, що й до змін;
  4. створити відправлення/оновити трекінг → замовлення отримує доставку й `Shipped`; CRM-метрики/звірка, Purchasing reorder і фіскальний чек працюють без прямих посилань;
  5. `dotnet test` (включно з architecture tests) зелений.
  * **2026-12-25 (ручний E2E): 21/21 PASS** на живому dev-стеку — хостовий API `Messaging:Mode=Dual` + RabbitMQ-контейнер (`InvoicePaid`/`InvoiceVoided` — bus-only facts без bridge-паритети, в InProcess не застосовуються) + ЛОКАЛЬНИЙ fake-провайдер Checkbox/Ukrposhta (localhost:5099, BaseUrl-override через env) — нуль зовнішніх викликів до реальних ПРРО/перевізників (доказ: логи fake-провайдера + нуль згадок реальних хостів в API-лозі). Сценарії: (1) оплата інвойсу → `Order.PaymentStatus=Paid` через Sales-консьюмера (bus, ~3–5s); (2) сторнування Issued-інвойсу → `PaymentStatus` лишається Unpaid (event idempotent no-op); негативна перевірка: Paid→Void blokovano 400 — правило переходів `InvoiceService` лише Issued → Paid|Void, тож «повернення PaymentStatus» після Void досяжне лише для Issued-інвойсу (семантика Paid→Unpaid через `InvoiceVoided` покрита тестом `InvoiceVoided_Consumer_MapsToUnpaid`); (3) KPI дашборда (items/warehouses/activeOrders) ідентичні до і після reconcile; reconcile відновив missing-рядки (stock-дельти E2E); проєкції healthy, outbox failed=0; (4) повний ланцюг: інвойс Paid → замовлення Status=Paid → фіскальний чек через bridge→handler→fake Checkbox (receiptNumber ERPE2E17214) → ТТН через fake-перевізника (NL4492485671) → sync#1 InTransit → tracking-дзеркало на замовленні → sync#2 Delivered → Status=Shipped + shippedAt → CRM reconcile (scanned 9, discrepancies 0) + recalculate-metrics (5 клієнтів) + purchasing reorder suggestions — усе без прямих посилань. Скрипти/логи E2E — у TEMP сесії (поза репо; «ручний» E2E за визначенням).
* [x] `ng test`, `ng build` — без змін (фронтенд не редагується).
  * **2026-12-25:** ng test 660/660 (76 файлів, Vitest), ng build OK (bundle generated) — фронтенд не редагувався.

---

## 🚫 Поза межами Stage 31

* Фізичне створення окремих БД і хостів сервісів — Stage 32+.
* Saga оформлення замовлення — Stage 33.
* Резервування залишків — Stage 33.
* Міграція даних між БД — Stage 32/33.
* Повний перехід на `ProblemDetails` (лише фіксація формату).

---

## ✅ Критерії готовності

* [x] Жоден модуль не посилається на інший модуль (лише `ERP.Core`, `ERP.Contracts`, `ERP.Messaging`).
* [x] Finance не має `SalesDbContext`/`ISalesService`/типів Sales (`InvoiceService`, `FiscalService`, консьюмери); оплата/сторно синхронізують Sales через події, Sales публікує `PaymentStatusChangedIntegrationEvent`.
* [x] Analytics працює виключно з `AnalyticsDbContext` (усі `ReadModel*` і запити); жодних read-joins у чужі схеми.
* [x] Inventory, Sales і Purchasing отримують дані каталогу через `ICatalogReader`/проєкцію; жоден із них не інжектить `CoreDbContext`.
* [x] CRM/Delivery не посилаються на Sales, Purchasing — на Inventory; їхні взаємодії — через контракти/події/проєкції.
* [x] Architecture tests проходять у CI.
* [x] Є context map, ADR і карта маршрутів «маршрут → майбутній сервіс».
* [x] Усі наявні тести зелені; зовнішні API-контракти не зламані.

  **2026-12-25 (stage-final):** критерії підтверджені — rules 1+2 `ERP.ArchitectureTests` (96/96, CI fail-fast перед integration); `FinanceSalesDecouplingTests` (7) + ADR 0003 + консьюмери `InvoicePaid`/`InvoiceVoided`; rule 2 (Analytics.Services ↛ чужий `.Data`) + journal-replay Крок 3; `ReadContractTests` (CatalogReader live); rule 1 + `CrmReconciliationTests`/`DeliverySalesMirrorTests`/тести Purchasing; CI-workflow (31.5.3); context map + ADR 0001–0004 + `Docs/Architecture/Api-Route-Ownership.md`; регресія 444/444 + arch 96/96 + ng 660/660 + E2E 21/21; зовнішні контракти не зламані (аліас `/api` свідомо чинний до Stage 32+).
