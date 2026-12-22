# 📋 План: межі сервісів і розв'язання модулів (Stage 31)

Перед фізичним виокремленням сервісів треба прибрати код, який тримає модулі разом: прямі посилання Finance → Sales (запис `Order.PaymentStatus`), Analytics → `CoreDbContext`/`InventoryDbContext`/`SalesDbContext`, Inventory/Sales → `CoreDbContext`, а також in-process обробники, що змінюють чужі дані. Цей етап фіксує **context map**, переводить усі міжконтекстні взаємодії на контракти + шину і вводить архітектурні тести, які не дадуть зв'язності повернутися.

> **Стан на старт (після Stage 30):** RabbitMQ + MassTransit працюють; `ERP.Contracts` і `ERP.Messaging` існують; міжконтекстні події йдуть через outbox/inbox. Але `InvoiceService` досі інжектить `SalesDbContext`/`ISalesService` і напряму оновлює `sales."Orders"."PaymentStatus"`; `AnalyticsService` інжектить три DbContext-и й робить read-joins; `InventoryService`/`SalesService` читають `core."Items"` напряму.

---

## 🧭 Ключові рішення етапу

* **Один контекст = один власник даних.** Кожен модуль читає/пише лише свою схему. Чужі дані — через API-контракт або локальну проєкцію, наповнену подіями.
* **Finance більше не пише в Sales.** Оплата інвойсу публікує `InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent`; Sales-консьюмер оновлює `PaymentStatus`. UI отримує `202 Accepted` або оптимістичний статус і перечитує інвойс; остаточна узгодженість — за секунди.
* **Analytics — тільки read models.** Жодних `CoreDbContext`/`InventoryDbContext`/`SalesDbContext` у `AnalyticsService`. Усі KPI та low-stock рахуються з `analytics`-проєкцій, які наповнюються подіями (Stage 22 + 30).
* **Каталог — через абстракцію.** `ICatalogReader` (контракт) з in-process реалізацією зараз і HTTP-реалізацією після Stage 32/34. Додатково — локальна проєкція `ItemSnapshot` для тих, кому потрібні назви/ціни без синхронного виклику.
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
⚠ Прогалина плану (flagged, рішення за користувачем): Крок 5 (arch-тести
«жодного ModuleA → ModuleB») та критерії готовності забороняють УСІ
міжмодульні посилання, але Крок 2–4 деталізують лише Finance/Analytics/
каталог. Посилання CRM → Sales, Delivery → Sales, Purchasing → Inventory не
покриті жодним кроком — потрібне уточнення плану (новий крок або розширення
Крок 2–4) перед Кроком 5. Зафіксовано в Context-Map.md (debt table + gap note).
Gap-нотатка для Кроку 2: `FiscalService` (Finance) інжектить `ISalesService`
— не винесено окремим чекбоксом Кроку 2 (зафіксовано в debt table
Context-Map.md).
-->

---

## 🔗 Крок 2. Розв'язання Finance ↔ Sales

* [ ] Прибрати з `InvoiceService` залежності `SalesDbContext` і `ISalesService`.
* [ ] Публікувати події в тій самій транзакції, що й зміна інвойсу (bus outbox):
  * `InvoicePaidIntegrationEvent { InvoiceId, OrderId, PaidAt, Amount, Currency }`;
  * `InvoiceVoidedIntegrationEvent { InvoiceId, OrderId, VoidedAt, Reason }`.
* [ ] Додати в `ERP.Services`/Sales-консьюмер `InvoicePaidConsumer` і `InvoiceVoidedConsumer`:
  * `Paid` → `Order.PaymentStatus = Paid`;
  * `Voided`/`Refunded` → `Unpaid` (або `Refunded`, якщо додано в enum);
  * ідемпотентність за `(OrderId, InvoiceId, EventType)`.
* [ ] `PATCH /api/finance/invoices/{id}/status`: повертати `200` з оновленим інвойсом, але **не** гарантувати синхронне оновлення замовлення; додати в DTO поле `paymentSyncPending` (або еквівалент), щоб UI міг показати «Синхронізація…».
* [ ] Прибрати з `InvoiceService` прямий виклик `UpdateOrderPaymentStatusAsync`; метод у `ISalesService` залишити для внутрішнього використання Sales (або видалити, якщо не потрібен).
* [ ] Оновити тест `CancelPendingOrder_InvoiceBecomesVoid` та інші тести оплати: перевіряти подію + стан після обробки консьюмером.

---

## 📊 Крок 3. Analytics без чужих DbContext

* [ ] Прибрати з `AnalyticsService` ін'єкції `CoreDbContext`, `InventoryDbContext`, `SalesDbContext` і `using ERP.Modules.Sales.Entities`.
* [ ] Перевести `GET /api/analytics/summary` і `GET /api/analytics/low-stock` на `AnalyticsDbContext`:
  * KPI: кількість товарів/складів/активних замовлень — з `ItemReadModels`, `WarehouseReadModels`, `OrderReadModels`;
  * low-stock — з `StockLevelReadModels`.
* [ ] Переконатися, що проєкції оновлюються подіями (`ItemChangedIntegrationEvent`, `StockLevelChangedIntegrationEvent`, `OrderCommittedIntegrationEvent`, `OrderStatusChangedIntegrationEvent`) і після рестарту відновлюються (replay).
* [ ] Додати `GET /api/analytics/rebuild` (лише `Admin`) для повного перерахунку проєкцій з журналу подій/джерел — інструмент для перевірки узгодженості.
* [ ] Прибрати з `ERP.Modules.Analytics.csproj` посилання на `ERP.Modules.Inventory` і `ERP.Modules.Sales`; залишити лише `ERP.Core` (для спільних примітивів) і `ERP.Contracts`.

---

## 📚 Крок 4. Каталог і залишки через контракти

* [ ] Визначити в `ERP.Contracts`:
  ```csharp
  public interface ICatalogReader
  {
      Task<CatalogItemSnapshot?> GetItemAsync(int itemId, CancellationToken ct = default);
      Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(IEnumerable<int> ids, CancellationToken ct = default);
  }

  public sealed record CatalogItemSnapshot(int Id, string Code, string Name, decimal BasePrice);
  ```
* [ ] Додати in-process реалізацію `CoreCatalogReader` (зараз) і HTTP-реалізацію `HttpCatalogReader` (після Stage 32/34) з Polly-політиками (timeout 2 с, retry 2, circuit breaker).
* [ ] Додати `ItemSnapshot`-проєкцію в Inventory/Sales (опційно), щоб уникнути синхронного виклику під час створення замовлення: наповнюється `ItemChangedIntegrationEvent`, використовується для назв і цін, а «свіжість» перевіряється при коміті.
* [ ] Замінити прямі `CoreDbContext`-запити в `InventoryService.GetStocksByWarehouseAsync` та `SalesService.CreateOrderAsync` на `ICatalogReader`/проєкцію.
* [ ] Задокументувати, які дані каталогу є «довідниковими» (name/code/price snapshot) і як обробляється зміна ціни під час оформлення (історична ціна знімається на момент створення замовлення).

---

## 🧱 Крок 5. Архітектурні тести та заборонні правила

* [ ] Додати проєкт `ERP.ArchitectureTests` (xUnit + `NetArchTest.Rules`):
  * `ERP.Modules.*` не посилаються на інші `ERP.Modules.*`;
  * `ERP.Modules.*.Services` не залежать від `DbContext` інших модулів;
  * `ERP.Contracts` не залежить від EF Core, MediatR, MassTransit;
  * усі integration events успадковують `IntegrationEvent`;
  * контролери не містять бізнес-логіки (лише виклик сервісу/валідатора).
* [ ] Додати перевірку в CI: `dotnet test ERP.ArchitectureTests` як окремий крок (швидкий, без Testcontainers).
* [ ] Задокументувати правило в `AGENTS.md`/`README.md`: новий міжмодульний виклик — лише через `ERP.Contracts` + шину або HTTP-клієнт, ніколи через `ProjectReference` на сусідній модуль.

---

## 🔢 Крок 6. Версіонування API та карта маршрутів

* [ ] Додати версію API: `/api/v1/...` (сумісний аліас `/api/...` на перехідний період), щоб gateway міг маршрутизувати за префіксом.
* [ ] Створити `Docs/Architecture/Api-Route-Ownership.md`:

| Маршрут | Майбутній сервіс | Поточний модуль |
|---|---|---|
| `/api/auth/*`, `/api/profile/*`, `/api/items/*` | Core | `ERP.Core` / Controllers |
| `/api/warehouses/*`, `/api/stocks/*` | Inventory | `ERP.Modules.Inventory` |
| `/api/orders/*` | Sales | `ERP.Modules.Sales` |
| `/api/finance/*` | Finance | `ERP.Modules.Finance` |
| `/api/analytics/*` | Analytics | `ERP.Modules.Analytics` |
| `/api/purchasing/*` | Purchasing | Stage 20 |
| `/api/crm/*` | CRM | Stage 21 |

* [ ] Зафіксувати єдині формати помилок (`ProblemDetails` або поточний `ValidationProblem`) і коди: `400`, `401/403`, `404`, `409` (конфлікт стану/залишку), `422` (валідація бізнес-правил), `503` (недоступний downstream).
* [ ] Додати заголовок `X-Correlation-Id` (генерується gateway/клієнтом, протягується в логи й повідомлення).

---

## 🧪 План тестів

* [ ] `ArchitectureTests`: усі правила Кроку 5 зелені.
* [ ] `FinanceSalesDecouplingTests`:
  * оплата інвойсу → подія `InvoicePaidIntegrationEvent` → `Order.PaymentStatus = Paid` (після обробки);
  * сторно → `Unpaid`; повторна подія не змінює стан;
  * Finance не має `SalesDbContext` (перевірка рефлексією/компіляцією).
* [ ] `AnalyticsReadModelTests`: KPI/low-stock рахуються лише з проєкцій; після `rebuild` цифри збігаються з еталоном.
* [ ] `CatalogContractTests`: `ICatalogReader` повертає актуальні name/price; HTTP-реалізація коректно деградує при таймауті.
* [ ] Регресія: усі наявні інтеграційні тести зелені після прибирання прямих залежностей.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: context map, правило «модулі не посилаються один на одного», нові події, `ICatalogReader`.
* [ ] Оновити `Docs/Architecture/Context-Map.md` і ADR після фактичної реалізації.
* [ ] Оновити `ARCHITECTURE.md`: правило «модулі не посилаються один на одного» (arch-тести), Finance→Sales через події, Analytics — лише власні проєкції, каталог через `ICatalogReader`, карта «маршрут → майбутній сервіс».
* [ ] Ручний E2E:
  1. оплатити інвойс → замовлення отримує `Paid` (перевірити в UI «Продажі»);
  2. сторнувати інвойс → `PaymentStatus` повертається;
  3. dashboard показує ті самі KPI, що й до змін;
  4. `dotnet test` (включно з architecture tests) зелений.
* [ ] `ng test`, `ng build` — без змін (фронтенд не редагується).

---

## 🚫 Поза межами Stage 31

* Фізичне створення окремих БД і хостів сервісів — Stage 32+.
* Saga оформлення замовлення — Stage 33.
* Резервування залишків — Stage 33.
* Міграція даних між БД — Stage 32/33.
* Повний перехід на `ProblemDetails` (лише фіксація формату).

---

## ✅ Критерії готовності

* [ ] Жоден модуль не посилається на інший модуль (лише `ERP.Core`, `ERP.Contracts`, `ERP.Messaging`).
* [ ] Finance не має `SalesDbContext`/`ISalesService`; оплата/сторно синхронізують Sales через події.
* [ ] Analytics працює виключно з `AnalyticsDbContext`; жодних read-joins у чужі схеми.
* [ ] Inventory/Sales отримують дані каталогу через `ICatalogReader`/проєкцію.
* [ ] Architecture tests проходять у CI.
* [ ] Є context map, ADR і карта маршрутів «маршрут → майбутній сервіс».
* [ ] Усі наявні тести зелені; зовнішні API-контракти не зламані.
