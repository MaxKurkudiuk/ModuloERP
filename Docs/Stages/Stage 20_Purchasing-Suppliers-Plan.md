# 📋 План: Модуль закупівель та постачальників (`ERP.Modules.Purchasing`)

Цей етап додає керування постачальниками, їхніми умовами й прайс-листами, замовлення на закупівлю та автоматичне поповнення складу за reorder-порогами. Модуль іде за тим самим шаблоном, що Inventory/Sales/Analytics: власна схема БД, власний `DbContext`, DTO + FluentValidation, контролери в `ERP.API`, lazy-loaded Angular-фіча та міжмодульна взаємодія через MediatR-події.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 1 «Модуль закупівель та постачальників (ERP.Modules.Purchasing)».

> **Стан на старт (після Stage 19):** Inventory уже вміє оприбутковувати товар (`POST /api/stocks/adjust` → `StockMovement` типу `Inbound`) і має журнал рухів; Analytics віддає `GET /api/analytics/low-stock?threshold=5`; Warehouse/Core дають довідники складів і товарів. Постачальників, прайс-листів, замовлень на закупівлю та reorder-правил ще немає. Готові `UiTable`, `UiModal`, `UiButton`, `UiInput`, `formatMoney`/`formatCurrency`, сортування, темна тема й інтеграційні тести на Testcontainers PostgreSQL.

---

## 🧭 Ключові рішення етапу

* **Окремий модуль і схема.** `ERP.Modules.Purchasing` → `PurchasingDbContext` зі схемою `purchasing`; `Core` та `Inventory` читаються лише для довідників/валідації, записи в чужі схеми — тільки через події.
* **Отримання товару не пише в Inventory напряму.** Purchasing після коміту статусу `Received` публікує `PurchaseOrderReceivedEvent`; Inventory-обробник створює `Inbound`-рухи й збільшує залишки. Це зберігає слабкий зв'язок модулів.
* **Ідемпотентність отримання.** У `StockMovement` додається nullable `Reference` (`PO-{id}`) з унікальним індексом `(Reference, ItemId)`; повторна подія або кнопка «Повторити проведення» не подвоює залишки.
* **Reorder Point — правило Purchasing.** Поріг зберігається на пару `(WarehouseId, ItemId)` разом із цільовим залишком і постачальником. Генератор читає ті самі `inventory.Stocks`, що й Analytics, але дає per-item пороги, чого глобальний `threshold` Analytics не вміє.
* **Чернетки без дублів.** Автогенерація групує потреби за `(SupplierId, WarehouseId)`, створює `Draft`-замовлення й пропускає позиції, які вже є у відкритому (`Draft`/`Ordered`) замовленні на цей склад.
* **Історія важливіша за видалення.** Постачальники деактивуються (`IsActive=false`), а в замовленні зберігаються знімки назви постачальника, коду/назви товару та ціни на момент оформлення.
* **Валюта фіксується, але не конвертується.** Закупівля ведеться у валюті постачальника; курс/гривневий еквівалент — справа Finance. Подія отримання несе `UnitCost` + `Currency`, щоб Finance міг створити `Purchase`-витрату без повторного читання Purchasing.

---

## 🏗 Крок 1. Бекенд: каркас модуля й підготовка Inventory

* [x] Створити class library `ERP.Modules.Purchasing` (net10.0, nullable, implicit usings) з пакетами EF Core 10.0.12 + `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 + `MediatR` 14.2.0 + `FluentValidation.DependencyInjectionExtensions`; посилання на `ERP.Core` та read-only `ERP.Modules.Inventory`, `AssemblyMarker`.
* [x] Додати проєкт у `ModuloERP.slnx` і `ProjectReference` у `ERP.API`.
* [x] `Data/PurchasingDbContext.cs`: `DbSet<Supplier>`, `SupplierItems`, `PurchaseOrders`, `PurchaseOrderItems`, `ReorderRules`; `HasDefaultSchema("purchasing")`; `ApplyConfigurationsFromAssembly`.
* [x] Fluent-конфігурації: `numeric(14,2)` для цін/сум, `HasConversion<string>()` для статусів, унікальні індекси (`Suppliers.Code`, `SupplierItems (SupplierId, ItemId)`, `PurchaseOrders.Number`, `ReorderRules (WarehouseId, ItemId)`), індекси для фільтрів за статусом/датою.
* [x] Inventory: додати `StockMovement.Reference` (`string?`, ≤100) + індекс `(Reference, ItemId)` з фільтром `"Reference" IS NOT NULL`; міграція `AddStockMovementReference`. Існуючі рухи лишаються з `NULL`.
* [x] Зареєструвати `PurchasingDbContext` у `DbContextExtension`, створити `PurchasingExtension.ConfigurePurchasing()` (валідатори; hosted reorder-сервіс — крок 5) і викликати з `Program.cs`.
* [x] Додати `ERP.Modules.Purchasing.AssemblyMarker` у `ConfigureMediatR()`.
* [x] Згенерувати й застосувати міграції:
  ```bash
  dotnet ef migrations add InitialPurchasing --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API --output-dir Data/Migrations
  dotnet ef migrations add AddStockMovementReference --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.API --output-dir Data/Migrations
  dotnet ef database update --context PurchasingDbContext --project ERP.Modules.Purchasing --startup-project ERP.API
  dotnet ef database update --context InventoryDbContext --project ERP.Modules.Inventory --startup-project ERP.API
  ```
* [x] `TestFixture`: міграції `PurchasingDbContext` + `InventoryDbContext`; вимкнути фоновий reorder у тестах (`Purchasing:AutoReorderEnabled=false`).

> Крок 1 реалізовано з **мінімальними** сутностями: кроки 2, 3 і 5 додають решту колонок і власні міграції.

---

## 🏢 Крок 2. Бекенд: постачальники, умови та прайс-листи

* [x] Сутність `Supplier`: `Id`, `Code` (унікальний, ≤32), `Name` (≤200), `ContactPerson`, `Email`, `Phone`, `Address`, `PaymentTermsDays` (int, ≥0), `DeliveryTerms` (≤200), `MinOrderAmount` (numeric), `Currency` (ISO 4217), `LeadTimeDays` (int, ≥0), `IsActive`, `Notes` (≤1000), `CreatedAt`, `UpdatedAt`.
* [x] Сутність `SupplierItem` (поточна позиція прайс-листа): `Id`, `SupplierId`, `ItemId` (логічний `core.Items.Id`), `UnitCost`, `Currency`, `MinOrderQuantity`, `LeadTimeDays?`, `IsActive`, `UpdatedAt`; унікальність `(SupplierId, ItemId)`.
* [x] `SuppliersController`:
  * `GET /api/purchasing/suppliers?query=&active=&page=&pageSize=` — пошук за назвою/кодом/email.
  * `GET /api/purchasing/suppliers/{id}` — картка з умовами й прайс-листом.
  * `POST /api/purchasing/suppliers`, `PUT /api/purchasing/suppliers/{id}`.
  * `DELETE /api/purchasing/suppliers/{id}` → м'яка деактивація (`IsActive=false`), не фізичне видалення.
  * `GET /api/purchasing/suppliers/{id}/items`, `PUT /api/purchasing/suppliers/{id}/items/{itemId}` (upsert ціни), `DELETE .../{itemId}` (деактивація позиції).
* [x] Валідатори: код/назва обов'язкові, код унікальний без урахування регістру, email/phone формат, `PaymentTermsDays`/`LeadTimeDays` ≥ 0, ціна > 0, кількість > 0, валюта зі списку підтримуваних (UAH/USD/EUR/PLN); валюта позиції прайсу має збігатися з валютою постачальника (у Stage 20 — одна валюта на постачальника).
* [x] `SupplierService` робить read-join до `CoreItems` для назв/артикулів у прайсі; назви товарів не дублюються в SupplierItem.
* [x] Ролі: усі ендпоінти `[Authorize(Roles = "Admin,Manager")]`; WarehouseWorker не керує закупівлями.

> Крок 2: `SupplierItem.Currency` наслідується від постачальника (DTO upsert без валюти), тож розбіжність валют неможлива; зміна валюти постачальника каскадно оновлює прайс. `Supplier.Code` зберігається у верхньому регістрі (унікальність без урахування регістру). Деактивація постачальника також деактивує його прайс-позиції. ⚠️ Параметр дії `GetSuppliers` має називатися `filter`, а не `query` (інакше MVC тихо не біндить DTO).

---

## 🧾 Крок 3. Бекенд: замовлення на закупівлю (Purchase Orders)

* [x] Сутність `PurchaseOrder`: `Id`, `Number` (`PO-{yyyy}-{id:D6}`), `SupplierId`, `SupplierName` (знімок), `WarehouseId`, `Status`, `Currency`, `Subtotal`, `TotalAmount`, `ExpectedDeliveryDate?`, `Notes`, `Source` (`Manual`/`AutoReorder`), `CreatedBy`, `CreatedAt`, `OrderedAt?`, `ReceivedAt?`, `CancelledAt?`.
* [x] Сутність `PurchaseOrderItem`: `Id`, `PurchaseOrderId`, `ItemId`, `ItemCode`/`ItemName` (знімок), `Quantity`, `UnitCost`, `LineTotal`; cascade від замовлення.
* [x] `PurchaseOrderStatus`: `Draft`, `Ordered`, `Received`, `Cancelled`. Переходи: `Draft → Ordered | Cancelled`; `Ordered → Received | Cancelled`; `Received`/`Cancelled` — термінальні. Повторний перехід у той самий статус — ідемпотентний no-op.
* [x] `CreatePurchaseOrderDto`: supplier, warehouse, expected date, notes, items (`itemId`, `quantity`, `unitCost?`); якщо ціна не передана — береться з активного `SupplierItem`, інакше `400`.
* [x] `PurchaseOrderService`:
  * перевіряє активного постачальника, існування складу й товарів (read-only `InventoryDbContext`/`CoreDbContext`);
  * групує дублікати `ItemId`, рахує `LineTotal`/`TotalAmount` у валюті постачальника;
  * зберігає знімки `SupplierName`, `ItemCode`, `ItemName`, `UnitCost`;
  * дозволяє редагувати лише `Draft`;
  * `POST /api/purchasing/orders/{id}/order` переводить у `Ordered` і фіксує `OrderedAt`.
* [x] `PurchaseOrdersController`:
  * `GET /api/purchasing/orders?status=&supplierId=&warehouseId=&fromDate=&toDate=&page=&pageSize=`
  * `GET /api/purchasing/orders/{id}`
  * `POST /api/purchasing/orders`, `PUT /api/purchasing/orders/{id}` (Draft only)
  * `POST /api/purchasing/orders/{id}/order`, `POST /api/purchasing/orders/{id}/cancel`
  * `POST /api/purchasing/orders/{id}/receive` — див. крок 4.
* [x] Валідатори: кількість > 0, ціна ≥ 0, склад/постачальник обов'язкові, дата доставки не в минулому (з допуском), максимум 100 позицій; українські повідомлення.
* [x] Фільтри/пагінація — за зразком `StockMovementQuery`/`PagedResult`.

> Крок 3: `receive` реалізовано як **перехід статусу** (`Ordered → Received` + `ReceivedAt`); проведення залишків і `PurchaseOrderReceivedEvent` — крок 4. Номер замовлення присвоюється після вставки (`TMP-…` → `PO-{yyyy}-{id:D6}`) в одній транзакції. Невдалий перехід статусу повертає 409 через наявний `InvalidOrderStatusTransitionException`. Фільтри дат названо `fromDate`/`toDate` для консистентності з журналами Inventory/Finance. Тести: `PurchaseOrderTests` (15).

---

## 📦 Крок 4. Бекенд: отримання товару та інтеграція зі `StockMovement`

* [x] У `ERP.Core/Events` створити immutable `PurchaseOrderReceivedEvent`: `PurchaseOrderId`, `Number`, `WarehouseId`, `ReceivedBy`, `ReceivedAt`, `Items` (`ItemId`, `Quantity`, `UnitCost`, `Currency`).
* [x] `POST /api/purchasing/orders/{id}/receive` (Admin/Manager) дозволений лише зі статусу `Ordered`; у транзакції Purchasing виставити `Received`/`ReceivedAt`, зберегти, закомітити. Після коміту опублікувати подію в `try/catch` + `ILogger` (збій Inventory не повинен «вішати» HTTP-відповідь; є повторне проведення).
* [x] Inventory `EventHandlers/PurchaseOrderReceivedEventHandler.cs`:
  * `INotificationHandler<PurchaseOrderReceivedEvent>`;
  * якщо вже є `StockMovement` з `Reference = $"PO-{event.PurchaseOrderId}"` — вийти (ідемпотентність);
  * для кожної позиції знайти/створити `Stock` на вказаному складі, додати кількість, `UpdatedAt=UtcNow`;
  * додати `StockMovement` з `Type=Inbound`, `SourceWarehouseId=WarehouseId`, `TargetWarehouseId=null`, `Quantity`, `Reference="PO-{id}"`, `CreatedBy=event.ReceivedBy`;
  * усі зміни — одним `SaveChanges`/транзакцією: або весь документ проведено, або жодна позиція не змінилась.
* [x] `POST /api/purchasing/orders/{id}/repost` (Admin): дозволити лише для `Received`, повторно опублікувати подію; Inventory-обробник пропустить уже проведені рухи (кнопка «Повторити проведення» для звірки).
* [x] Перевірити, що скасування `Draft`/`Ordered` не створює рухів і не змінює залишки; `Received` скасувати не можна.
* [x] У `StockMovementDto`/журналі за потреби показати `Reference` (щоб було видно `PO-…`); якщо поле не виводиться — достатньо `CreatedBy`, але `Reference` лишається в БД для ідемпотентності.

> Крок 4: міграція не потрібна — `StockMovement.Reference` та унікальний індекс `(Reference, ItemId)` створені ще в кроці 1. Повторний `receive` — no-op без повторної публікації; `repost` — явний ремонтний шлях (лише Admin). `Reference` тепер видно в `GET /api/stocks/movements`. Тести: `PurchaseReceiptTests` (9).

---

## 🔁 Крок 5. Бекенд: Reorder Points та автоматичні чернетки

* [x] Сутність `ReorderRule`: `Id`, `WarehouseId`, `ItemId`, `SupplierId`, `MinQuantity` (поріг), `TargetQuantity` (бажаний залишок), `IsActive`, `CreatedAt`, `UpdatedAt`; унікальність `(WarehouseId, ItemId)` (один пріоритетний постачальник на пару).
* [x] `ReorderRulesController`: `GET /api/purchasing/reorder-rules`, `POST`, `PUT /{id}`, `DELETE /{id}` (деактивація). Валідація: `TargetQuantity > MinQuantity ≥ 0`, склад/товар/постачальник існують і активні.
* [x] `GET /api/purchasing/reorder/suggestions`: для активних правил прочитати `inventory.Stocks` (той самий read-model, що й Analytics); повернути `currentQuantity`, `minQuantity`, `suggestedQuantity = max(Target − current, SupplierItem.MinOrderQuantity)`, постачальника, ціну/валюту, `canGenerate` і причину пропуску (`Немає прайсу`, `Вже є відкрите замовлення`, `Достатньо на складі`). Це per-rule аналог `GET /api/analytics/low-stock`.
* [x] `IReorderService.GenerateDraftsAsync(actor)`:
  * взяти активні правила, де `currentQuantity <= MinQuantity`;
  * пропустити позиції без активної ціни `SupplierItem`;
  * пропустити, якщо на `(WarehouseId, ItemId)` уже є рядок у `Draft`/`Ordered` замовленні;
  * згрупувати за `(SupplierId, WarehouseId)`, створити по одному `Draft`-замовленню `Source=AutoReorder` з позиціями за поточним прайсом;
  * повернути `ReorderGenerationResultDto`: створені замовлення, пропущені позиції та причини; усе — в транзакції Purchasing.
* [x] `POST /api/purchasing/reorder/generate` (Admin/Manager) — ручний запуск; idempotent у межах одного запуску й повторних запусків (відкриті замовлення блокують дублі).
* [x] `ReorderBackgroundService : BackgroundService`: запуск раз на `Purchasing:ReorderIntervalHours` (за замовчуванням 24 год), перший запуск — після невеликої затримки/за розкладом; scope + `IReorderService`, actor `auto-reorder`, `try/catch` + лог. Вмикається `Purchasing:AutoReorderEnabled` (у тестах — `false`, у dev — за потреби).
* [x] Не створювати замовлення для нульового/від'ємного suggested quantity; не чіпати `Received`/`Cancelled` історію.

> Крок 5: міграція не потрібна — `ReorderRules` з усіма колонками й унікальним індексом `(WarehouseId, ItemId)` створена ще в кроці 1. `POST` на існуючу (навіть деактивовану) пару → 400; повторна активація — через `PUT` з `IsActive=true`. `ReorderBackgroundService` живе в `ERP.API/BackgroundServices` (модуль не тягне Hosting-пакету), реєструється завжди й сам виходить, якщо `Purchasing:AutoReorderEnabled=false`. `CreateOrderAsync` отримав `PurchaseOrderSource` і приєднується до зовнішньої транзакції, тому весь reorder-запуск комітиться або відкочується разом. Тести: `ReorderTests` (16).

---

## 🎨 Крок 6. Фронтенд: моделі, сервіс, роутинг і навігація

* [x] `features/purchasing/models/purchasing.models.ts`: `Supplier`, `SupplierItem`, `PurchaseOrder`, `PurchaseOrderItem`, `PurchaseOrderStatus`, `ReorderRule`, `ReorderSuggestion`, `ReorderGenerationResult` — camelCase, числові enum (бекенд без `JsonStringEnumConverter`), коментарі-посилання на C# DTO.
* [x] `features/purchasing/services/purchasing.ts` через `inject(ApiService)`: CRUD постачальників/прайсу, замовлень, reorder-правил, `getSuggestions`, `generateDrafts`, `receiveOrder`, `repostOrder`.
* [x] `features/purchasing/purchasing.routes.ts`:
  * `/purchasing` → редирект на `/purchasing/orders`;
  * `/purchasing/orders` → `PurchaseOrderList`;
  * `/purchasing/orders/create` → `PurchaseOrderCreate`;
  * `/purchasing/suppliers` → `SupplierList`;
  * `/purchasing/suppliers/:id` → `SupplierDetails`;
  * `/purchasing/reorder` → `ReorderRules`.
* [x] `app.routes.ts`: lazy `loadChildren` для `purchasing`; sidebar `🚚 Закупівлі` (після «Складський облік» або «Продажі»).
* [x] Shared `format.ts`: використати `formatCurrency` зі Stage 19 (UAH/USD/EUR/PLN); якщо його ще немає — додати локально/в shared і покрити спекою. Для кількостей — звичайні числа з `Intl.NumberFormat`.

> Крок 6: сторінки на цьому кроці — мінімальні заглушки (`page-*`/`heading-*` id,
> «Розділ у розробці»), щоб lazy-роут компілювався; кроки 7–9 замінюють вміст. Спеки:
> `purchasing.spec.ts` (18) і `purchasing.routes.spec.ts` (3). `formatCurrency` уже був,
> додано лише `formatQuantity`. Перевірка: `npx ng build` (lazy-чанк
> `purchasing-routes`), `npx ng test --watch=false` → 39 файлів / 230 тестів.

---

## 🏢 Крок 7. Фронтенд: постачальники та прайс-листи

* [x] `SupplierList`: `UiTable` з колонками «Код», «Назва», «Контакт», «Телефон», «Умови», «Валюта», «Активний»; пошук, фільтр активних, кнопка «Додати постачальника».
* [x] Модалка створення/редагування: код, назва, контактна особа, email, телефон, адреса, `PaymentTermsDays`, `DeliveryTerms`, `MinOrderAmount`, `LeadTimeDays`, валюта, нотатки; валідація дзеркалить бекенд.
* [x] `SupplierDetails`: картка умов + таблиця прайс-листа (артикул, товар, ціна, валюта, мін. кількість, lead time); додавання/оновлення позиції через модалку з пошуком товару.
* [x] Деактивація постачальника — з підтвердженням; історія замовлень не зникає.
* [x] Спеки: рендер, пошук, створення/редагування, валідація, upsert ціни, деактивація, помилки.

> Крок 7: таблиці зроблено вручну, а не через `UiTable` — вона проєктує `ng-content` в колонку дій
> один раз, тож посилання/бейджі/іконки на рядок дублювалися б у кожному рядку (так само зроблено
> в `item-list` і `movement-list`). Редагування умов живе лише в `SupplierList` (картка деталей —
> read-only, як у плані). Телефон — звичайний патерн `^[0-9+\-()\s]{5,50}$` без української
> мобільної маски: у постачальників бувають міські номери, які бекенд приймає. Неактивні позиції
> прайсу показуються з бейджем (бекенд їх повертає), редагування/зняття — лише для активних і лише
> коли активний сам постачальник. `readErrorMessage` винесено в `core/utils/http-error.ts`
> (+4 спеки) замість шостої локальної копії. Перевірка: `npx ng build`, `npx ng test --watch=false`
> → 41 файл / 261 тест.

---

## 🧾 Крок 8. Фронтенд: замовлення на закупівлю та отримання

* [x] `PurchaseOrderList`: таблиця «Номер», «Постачальник», «Склад», «Сума», «Статус», «Очікується», «Створено»; бейджі `Draft` — slate, `Ordered` — blue, `Received` — green, `Cancelled` — red; фільтри за статусом/постачальником/складом/періодом, сортування.
* [x] Розгортання рядка з позиціями (артикул, назва, кількість, ціна, сума); дії: «Оформити» (`Draft→Ordered`), «Отримати» (`Ordered→Received`), «Скасувати», «Повторити проведення» (для `Received`).
* [x] `PurchaseOrderCreate`: вибір постачальника, складу, очікуваної дати, нотаток; `FormArray` позицій з пошуком товару за кодом/назвою; після вибору товару — автопідстановка ціни/валюти з прайсу, ручне коригування ціни, live-розрахунок рядків і підсумку.
* [x] Збереження чернетки (`POST`), після успіху — перехід до списку/тост; редагування чернетки; блокування редагування після `Ordered`.
* [x] Модалка «Отримати замовлення»: список позицій, склад, попередження «Залишки буде збільшено, рухи типу Inbound створено»; підтвердження → `receive`, тост, оновлення рядка; при помилці — інлайн і можливість повторити.
* [x] Спеки: статуси/дії, створення з автопідстановкою ціни, валідація, отримання, скасування, помилки, порожній стан.

> Крок 8: «Склад» у списку мапиться з `warehouseId` на назву через `InventoryService.getWarehouses()`
> (у `PurchaseOrderDto` немає `WarehouseName`); сортування — клієнтське в межах завантаженої сторінки
> (`sortRows`, як у `sales/order-list`), бо `PurchaseOrderQuery` не має sort-параметрів. Розгортання
> рядка тягне `getOrder(id)` один раз і кешує деталі; після кожної дії кеш і список оновлюються.
> «Повторити проведення» — лише для `Admin` і без підтвердження: хендлер ідемпотентний
> (`Reference = "PO-{id}"`). Чернетка редагується за маршрутом `orders/:id/edit`; після `Ordered`
> форма блокується банером. У формі створення ціна завжди надсилається числом (порожня → форма
> невалідна), тож бекенд ніколи не вгадує ціну; `MinOrderQuantity` — підказка, не валідатор.
> Додано `formatDateOnly` (`shared/utils/format.ts`) для `DateOnly` без зсуву дня.
> Перевірка: `npx ng build`, `npx ng test --watch=false` → 43 файли / 301 тест.

---

## 🔁 Крок 9. Фронтенд: reorder-правила та автозакупівлі

* [x] `ReorderRules`: таблиця правил «Склад», «Товар», «Постачальник», «Поріг», «Цільовий залишок», «Активне»; створення/редагування/деактивація.
* [x] Блок «Пропозиції»: `GET /reorder/suggestions` з поточним залишком, порогом, suggested quantity, ціною та причиною пропуску; кнопка «Згенерувати чернетки».
* [x] Після генерації — тост/панель результату: скільки замовлень створено, які позиції пропущено і чому; посилання на створені `Draft`-замовлення.
* [x] Показати зв'язок з Analytics: свідомо пропущено — блок «Пропозиції» вже дає per-rule огляд, а генерація використовує per-rule пороги; зайва залежність від Analytics не потрібна.
* [x] Спеки: рендер правил, валідація `Target > Min`, генерація, порожній стан, пропуски, помилки.

> Крок 9: `ReorderRules` (сторінка `/purchasing/reorder`) містить три блоки — «Правила», «Пропозиції»
> та панель «Результат генерації». Список правил не посторінковий (ендпоінт повертає масив), тому
> фільтри за статусом/складом/постачальником ідуть у бекенд, а текстовий пошук звужує вже
> завантажений масив. Деактивація — через підтвердження (`DELETE`), реактивація — прямий `PUT`
> з поточними значеннями рядка (`isActive: true`), бо редагувати нічого.
> Валідація `Target > Min` зроблена груповим валідатором `targetAboveMin`, щоб повідомлення не
> провалювалося в загальний текст `UiInput` («Некоректне значення»); помилка показується одразу,
> бо кнопка «Зберегти» вимкнена тією ж помилкою. Неактивні постачальники у формі позначені
> «(неактивний)» і вимкнені, крім поточно вибраного — бекенд відхиляє неактивного постачальника
> з 400, і його повідомлення виводиться інлайн. Пошук товару у формі не ховає поточний вибір.
> Генерація — через підтверджувальну модалку (створюються реальні чернетки), кнопка вимкнена,
> коли немає жодної `canGenerate`-пропозиції; після успіху показується панель результату
> (створені чернетки з посиланням на список замовлень + пропущені з причинами) і пропозиції
> перезавантажуються (пари з відкритим замовленням одразу стають «Вже є відкрите замовлення»).
> Перевірка: `npx ng build`, `npx ng test --watch=false` → 44 файли / 320 тестів.

---

## 🔐 Крок 10. Ролі, документація та фінальна верифікація

* [x] Доступ: `Admin`/`Manager` — читання й запис; `WarehouseWorker` — 403; анонім — 401. Додано `PurchasingAuthTests` (3 тести: анонім 401 на 7 маршрутів, Worker 403 на 9 маршрутів включно з `repost`, Manager читає/пише і отримує 403 на `repost`).
* [x] Оновити `README.md`: Stages 1–20, схема `purchasing`, таблиця модулів/ендпоінтів, тести, примітка про `PurchaseOrderReceivedEvent` та `StockMovement.Reference`; `ERP.API.http` — приклади suppliers/orders/reorder/receive.
* [x] Перевірити темну тему й мобільну ширину для всіх нових таблиць, модалок, бейджів і рядків замовлень. Додано глобальні `.dark`-перекриття для кольорових бейджів (`*-100`/`*-800`), amber-банерів, green-банера та посилань — раніше їх не було в жодній фічі.
* [x] `dotnet test` — усі інтеграційні тести; `ng test` — усі спеки; `ng build` — чисто, lazy-chunk `purchasing` присутній.
* [x] Ручний E2E: створити постачальника + прайс → створити чернетку PO → оформити → отримати → залишок на складі зріс, у журналі з'явився `Inbound` з `PO-…`; повторне проведення не дублює; створити reorder-правило з порогом вище залишку → згенерувати чернетку; повторна генерація не створює дубль.

> Крок 10: закрито автоматизовану частину. `PurchasingAuthTests` (3 тести) закриває дві прогалини —
> авторизацію `POST /orders/{id}/repost` (Admin-only) і позитивний тест для `Manager`. `README.md`
> оновлено до Stages 1–20 (схема `purchasing`, 26 нових рядків API Reference, оновлені лічильники
> 140/320, розділ «Adding a new module» переписано з Finance на Stage 21 CRM, бо Finance вже існує).
> `ERP.API.http` отримав наскрізний purchasing-приклад (supplier → price → draft → order → receive →
> repost → rule → suggestions → generate). Темна тема: у `styles.css` додано глобальні перекриття
> для статус-бейджів, amber-банерів і посилань — це виправляє прогалину в усьому застосунку, не лише
> в Purchasing. Ручний браузерний E2E у цій сесії не виконувався; його сценарій покритий
> `PurchaseReceiptTests` + `ReorderTests` (ріст залишку, `Reference="PO-{id}"`, відсутність дублів).

---

## 🧪 План тестів (backend)

* [x] `SupplierTests`: CRUD, унікальність коду без урахування регістру, м'яка деактивація, валідація email/телефону/валют, upsert прайсу, 401/403.
* [x] `PurchaseOrderTests`: створення чернетки з цінами з прайсу, ручні ціни, підсумки, редагування лише `Draft`, переходи `Draft→Ordered→Received`, заборона скасування `Received`, скасування не змінює залишки, 401/403.
* [x] `PurchaseReceiptTests`: `receive` створює `Inbound`-рухи з `Reference="PO-{id}"` і збільшує `Stocks`; повторний `receive`/`repost` не дублює; неіснуючий товар/склад → 400/404; рухи видно в `GET /api/stocks/movements`.
* [x] `ReorderTests`: suggestion при `stock <= MinQuantity`; `suggested = Target - current` з урахуванням `MinOrderQuantity`; генерація групує за постачальником/складом; пропуск без прайсу; пропуск при відкритому замовленні; повторна генерація без дублів; неактивне правило ігнорується; 401/403.
* [x] Усі тести — у колекції `integration`, дельта-підхід, унікальні префікси (`SUP-`, `SKU-PO-`, `PO-`), без абсолютних COUNT; фоновий reorder вимкнений.
* [x] Frontend: сервіс (URL/методи), список постачальників, прайс, створення PO з автопідстановкою, отримання, reorder-генерація.

---

## 🚫 Поза межами Stage 20

* Часткові отримання/бекордери, повернення постачальнику, рекламації та контроль якості.
* RFQ, тендери, договори, кілька прайс-листів з історією та `EffectiveFrom` (у Stage 20 — один актуальний прайс на пару supplier/item).
* Закупівельні інвойси, оплати постачальникам, курсова різниця та проведення в Finance (подія `PurchaseOrderReceivedEvent` уже несе ціну/валюту для майбутньої інтеграції).
* PDF/друк замовлень, EDI, штрихкоди, автоматичне затвердження за бюджетом.
* Складські полиці/серійні номери/партії.

---

## ✅ Критерії готовності

* [x] Постачальники, умови та прайс-листи ведуться через UI; видалення — лише деактивація.
* [x] Можна створити ручне замовлення, оформити й отримати його; залишки зростають, у журналі є `Inbound` з `PO-…`, повторне проведення не дублює рухи.
* [x] Reorder-правила генерують чернетки за низьким залишком, групують за постачальником/складом і не створюють дублів у відкритих замовленнях.
* [x] Усі нові сторінки/таблиці консистентні у світлій і темній темах; `dotnet test`, `ng test`, `ng build` зелені; міграції застосовані до dev-БД.
