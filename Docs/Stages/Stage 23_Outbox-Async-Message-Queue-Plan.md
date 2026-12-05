# 📋 План: Transactional Outbox та гарантована доставка повідомлень (Stage 23)

Цей етап вирішує проблему надійності побічних процесів (події, повідомлення, інтеграції), які зараз виконуються всередині однієї транзакції БД із бізнес-записом. Якщо обробник події падає, вся транзакція — включаючи замовлення — скасовується. Для залишків на складі це бажано, але для надсилання Email, звірки з Finance, оновлення read models і інших побічних процесів це неприйнятно. Розв'язок — Transactional Outbox Pattern: повідомлення зберігаються у тій самій транзакції, що й бізнес-дані, і публікуються після коміту окремою проєкцією.

> Джерело вимог: `Docs/Project upgrade plan_01.txt`, п. 2 «Асинхронна черга повідомлень (Outbox Pattern)»:
> * зараз обробники подій MediatR виконуються в межах однієї транзакції БД (падіння обробника скасовує замовлення). Це добре для залишків на складі, але погано для побічних процесів (надсилання Email);
> * рішення — впровадження Transactional Outbox Pattern для гарантованої доставки повідомлень (наприклад, через капсульований MassTransit + RabbitMQ/Postgres Box).

> **Стан на старт (після Stage 22):** події публікуються через `IMediator.Publish` всередині транзакцій Sales/Inventory (`SalesService.CreateOrderAsync`, `UpdateOrderStatusAsync`, `CatalogService.CreateItemAsync`, `InventoryService.AdjustStockAsync`/`TransferStockAsync`). `AuditNotificationPublisher` (Stage 12.1) вже логуватиме всі нотифікації, але не гарантує доставки після коміту. `ReadModelProjectionWorker` (Stage 22) читає події через чергу, яка втрачається при рестарті. Усі тексти UI — українською; таблиці консистентні у світлій і темній темах.

---

## 🧭 Ключові рішення етапу

* **Outbox у тому ж модулі, що й бізнес-дадані.** Повідомлення пишуться у таблицю `core."OutboxMessages"` в одній транзакції із замовленням/залишком/товаром. Це гарантує атомарність: або комміт і повідомлення, або нічого.
* **MediatR залишається в-process шиною.** Повідомлення з Outbox публікуються через `IMediator.Publish` після коміту, щоб існуючі обробники (`INotificationHandler`) працювали без змін. Масштабування на MassTransit/RabbitMQ — це Stage 24+ (впровадження зовнішнього брокера замість polling), а не Stage 23.
* **Окремий background-процесор (OutboxProcessor).** Читає неприйняті рядки Outbox, публікує кожен через MediatR, позначує як `ProcessedAt` або пише помилку з лічильником спроб. Переповнення/повторні спроби не блокують HTTP-запит.
* **Ідемпотентність обробників обов'язкова.** Оскільки одночаме повідомлення може бути доставлено більше одного разу (наприклад, після помилки мережі/повторного публікування), усі обробники подій роблять upsert/no-op за природними ключами (OrderId, MovementId, ItemId тощо). Це доповнює Stage 22.
* **Не всі події йдуть через Outbox.** Ставка залишається на `mediator.Publish` всередині транзакції для критичних до цілісності операцій (залишки на складі — списання відкочується разом із замовленням). Outbox використовується для надійних побічних процесів: finance-інвойси, CRM-метрики, read-model проєкції, нотифікації. Це уникає непотрібного затримання важливих для цілісності даних операцій.
* **Українські тексти, доступи, темна тема.** Помилки Outbox — українською; адмін-ендпоінти перегляду/очистки Outbox — лише `Admin`; вигляд таблиць не змінюється.

---

## 🏗 Крок 1. Інфраструктура Outbox у `ERP.Core`

* [x] Створити сутність `OutboxMessage` у `ERP.Core/Entities/OutboxMessage.cs`:
  * `Id` (Guid, PK), `OccurredAt` (UTC), `ProcessedAt?` (UTC), `Type` (≤200, зберігається повне ім'я CLR-типу, напр. `ERP.Core.Events.OrderCommittedEvent`), `Payload` (text/JSON), `Error?` (≤2000), `Retries` (int, default 0), `MaxRetries` (int, default 5).
* [x] Створити `DbSet<OutboxMessage>` у `CoreDbContext` та конфігурацію у `ERP.Core/Data/Configurations/OutboxMessageConfiguration.cs`:
  * індекс на `ProcessedAt` (DESC) для швидкого вибору неприйнятих (у PostgreSQL DESC ставить NULL першими);
  * індекс на `OccurredAt` для cleanup-архіву;
  * без cross-schema FK.
* [x] Додати абстракцію `IOutbox` у `ERP.Core/Services/IOutbox.cs`:
  ```csharp
  public interface IOutbox
  {
      Task EnqueueAsync(string type, object payload, CancellationToken ct = default);
  }
  ```
* [x] Реалізувати `Outbox` (scoped), що пише у `CoreDbContext.OutboxMessages` у контексті поточної транзакції (`SaveChanges`/`SaveChangesAsync` того ж контексту). Повідомлення додається до того ж `ChangeTracker`, що й бізнес-сутності, тому коммітиться атомарно. Payload серіалізується з `JsonSerializerDefaults.Web` (`OutboxJson`).
* [x] Зареєструвати `IOutbox → Outbox` у `DbContextExtension` / `CoreExtension` і викликати з `Program.cs` — додано `CoreExtension.ConfigureCore()`.
* [x] Згенерувати міграцію `AddOutboxMessages` для `CoreDbContext` і застосувати її (`20261204100641_AddOutboxMessages`, dev DB).
* [x] `TestFixture`: додати `CoreDbContext` міграцію (вже є), але переконатися, що `OutboxMessages` створюється перед будь-якими тестами, що використовують Outbox — Core міграція виконується першою; додано `OutboxInfrastructureTests` (2/2), який перевіряє запис і відкат.

---

## ⚙️ Крок 2. Обробник та планувальник Outbox

* [x] Створити `OutboxProcessor : BackgroundService` у `ERP.Core/Services/OutboxProcessor.cs`:
  * періодичний таймер (5 с за замовчуванням, конфігурується через `Outbox:PollIntervalSeconds`, мінімум 1 с);
  * бере топ N неприйнятих рядків (`ProcessedAt IS NULL` і `Retries < MaxRetries`), сортує за `OccurredAt`;
  * для кожного: десеріалізує тип (за `Type`, з пошуком по завантажених збірках), публікує через `IMediator.Publish` у новому scope;
  * при успіху ставить `ProcessedAt = UtcNow`; при помилці — інкрементує `Retries`, записує `Error` (≤2000), продовжує роботу (не падає);
  * `MaxRetries` досягнуто — рядок залишається з помилкою, але не блокує інші; адмін може перевірити через `/api/core/outbox`.
  * `RunOnceAsync()` публічний (для тестів і майбутнього `process-now`); `SemaphoreSlim` серіалізує цикли, щоб polling і ручний запуск не дублювали батч.
* [x] Додати `OutboxOptions` (`Outbox` у `appsettings.json`): `PollIntervalSeconds`, `BatchSize`, `MaxRetries`, `Enabled`; `MaxRetries` також записується в нові рядки.
* [x] Зареєструвати `OutboxProcessor` як `IHostedService` у `Program.cs` після `builder.Services.AddHostedService<...>` — через `CoreExtension.ConfigureCore()` (singleton + hosted service, один екземпляр).
* [x] Додати закриття/доповнення: при зупинці процесора поточний батч завершується (перевірка між повідомленнями, in-flight повідомлення не скасовується), незавершені рядки лишаються pending і підхоплюються після рестарту.
* [x] Тести: `OutboxProcessorTests` (3) — публікація + `ProcessedAt`, невідомий тип → `Retries = 1` + `Error`, вичерпаний рядок не блокує інші. Повний `dotnet test` — 257/257.

---

## 🔗 Крок 3. Інтеграція Outbox у шляхи запису (write paths)

* [x] `SalesService`:
  * `CreateOrderAsync`: після коміту `OrderCommittedEvent` ставиться в `IOutbox` (Finance/CRM/Analytics), а не публікується напряму; помилка enqueue логується і не робить 500.
  * `UpdateOrderStatusAsync` (скасування): після коміту в Outbox ставляться `OrderCancelledCommittedEvent` і `OrderStatusChangedCommittedEvent`; кожен enqueue в окремому try/catch.
  * Пряме `mediator.Publish(OrderCreatedEvent)` / `OrderCancelledEvent` залишається для залишків (транзакційна цілісність), а Outbox — для побічних процесів (Finance/CRM/Analytics).
* [x] `InventoryService`:
  * `AdjustStockAsync`/`TransferStockAsync`: `StockLevelChangedEvent` ставиться в Outbox після коміту для Analytics read-model; `WarehouseChangedEvent` (create/update/delete) — так само.
  * `IMediator` більше не потрібен сервісу: усі публікації замінені на `IOutbox`.
* [x] `CatalogService.CreateItemAsync`: `ItemChangedEvent` ставиться в Outbox після коміту.
* [x] `PurchaseOrderService` (Stage 20): `PurchaseOrderReceivedEvent` ставиться в Outbox після коміту отримання/повторного проведення.
* [x] CRM-читачі не мають власних publish-сайтів: `OrderCommittedEvent`/`OrderStatusChangedCommittedEvent` тепер надходять до `INotificationHandler`-ів CRM через `OutboxProcessor`, черга формується в `SalesService`.
* [x] Усі `EnqueueAsync` обгорнуті в `try/catch` + `ILogger`: бізнес-запис уже закомічений, тому збій Outbox не повертає клієнту 500.
* [x] `AuditNotificationPublisher` (Stage 12.1) продовжує логувати всі публікації, а `OutboxProcessor` додає забезпечення доставки після коміту.
* [x] Тести: `OutboxEnqueueTests` (3) — замовлення створює `OrderCommittedEvent` і процесор доводить його до Finance; невдале замовлення (немає залишку) не лишає Outbox-рядка; скасування ставить обидві committed-події. `TestFixture` дренує Outbox після кожного HTTP-запису, тому існуючі Stage 22 перевірки проєкцій лишилися детермінованими. Повний `dotnet test` — 260/260.

---

## 🔁 Крок 4. Ідемпотентність обробників подій

* [x] Перевірити/додати ідемпотентність усіх `INotificationHandler`, що споживають події через Outbox:
  * Finance `OrderCommittedEventHandler`: пропускати, якщо інвойс із таким `OrderId` уже є (унікальний індекс `Invoices.OrderId`). Заголовок і позиції тепер створюються в одній транзакції: збій між двома `SaveChanges` більше не лишає інвойс без `InvoiceItems`, які replay уже пропустив би.
  * CRM `OrderCommittedEventHandler` / `OrderStatusChangedCommittedEventHandler`: `EnsureCustomerOrderAsync` — не перезаписувати існуючий `CustomerOrder`, резервувати бали одноразово.
  * Analytics `OrderCommittedEventHandler` / `OrderCancelledCommittedEventHandler`: upsert `OrderReadModels` за `OrderId`; `StockLevelReadModels` за `(WarehouseId, ItemId)`.
  * Inventory `OrderCreatedEventHandler`/`OrderCancelledEventHandler` залишаються транзакційними (список/повернення залишків) — вони й так ідемпотентні за станом залишків, а повторне публікування `PurchaseOrderReceivedEvent` через Outbox не подвоює рухи завдяки перевірці `Reference = "PO-{id}"`.
* [x] Стійкість проєкцій до рестарту забезпечує сам Outbox: рядок лишається неприйнятим, доки `OutboxProcessor` не доставить його в проєктор, а після втрати/переповнення черги read-side відновлюється наявними `POST /api/analytics/read-models/rebuild` і `/reconcile`. Окремий другий шлях «проєктор читає `core.OutboxMessages`» свідомо не додано, щоб не дублювати відповідальність за доставку.
* [x] Додати у `ReadModelStatus` інформацію про неопрацьовані рядки Outbox: `ReadModelStatusDto.Outbox` (`pending`, `failed`, `lastProcessedAt`) у `GET /api/analytics/read-models/status`.

---

## 🎛 Крок 5. Адмін-ендпоінти та моніторинг Outbox

* [x] `OutboxesController` (`/api/core/outbox`, `[Authorize(Roles = "Admin")]`):
  * `GET /api/core/outbox?processed=&page=&pageSize=` — список повідомлень із типом, статусом, датою, помилкою (payload включно; `pageSize` обмежений 100);
  * `GET /api/core/outbox/status` — кількість неприйнятих (`pending`), кількість з помилками (`failed`), оброблених (`processed`) і остання обробка (`lastProcessedAt`);
  * `POST /api/core/outbox/{id}/retry` — примусовий повтор публікації одного рядка (скидає `ProcessedAt`/`Error`/`Retries`; повтор обробленого рядка безпечний, бо всі споживачі ідемпотентні);
  * `POST /api/core/outbox/process-now` — примусовий запуск одного циклу `OutboxProcessor` (повертає `attempted`);
  * `DELETE /api/core/outbox/processed?olderThanDays=7` — очищення архіву оброблених (за замовчуванням 7 днів, `0` — усі; від'ємне значення → 400).
* [x] Swagger описує ендпоінти, query-параметри й DTO (`OutboxMessageDto`/`OutboxStatusDto`/`OutboxProcessNowDto`/`OutboxCleanupDto`); 404 для невідомого `id` і 400 для від'ємного `olderThanDays` мають український текст.
* [x] `Manager`/`WarehouseWorker` отримують 403, анонім — 401 на всіх ендпоінтах (перевірено тестами).

---

## 🎨 Крок 6. Frontend (мінімальне)

* [ ] Не змінювати існуючі сторінки продажів/складів/дашборду: контракти API не змінюються.
* [ ] Опційно: адмін-сторінка «Outbox / черга повідомлень» у `ERP.API` (як планується в «Розширення інтерфейсу адміністратора»), де можна переглядати неприйняті повідомлення і повторити їх. Це можна віднести до наступного етапу Admin UI.
* [ ] Перевірити темну тему для будь-яких нових таблиць.

---

## 🧪 План тестів (backend)

* [ ] `OutboxEnqueueTests`:
  * створення замовлення через API → рядок у `core."OutboxMessages"` з типом `OrderCommittedEvent` і payload;
  * відкат транзакції (недостатньо товару) → жодного Outbox-рядка не створюється;
  * публікація помилки не робить HTTP 500.
* [ ] `OutboxProcessorTests`:
  * неприйнятий рядок публікується через MediatR і позначується `ProcessedAt`;
  * повторне публікування того ж обробника ідемпотентно (read-model не подволюється);
  * рядок з `Retries >= MaxRetries` не блокує інші рядки;
  * `GET /api/core/outbox/status` повертає коректні лічильники.
* [ ] `OutboxReadModelTests` (Stage 22 + 23):
  * після рестарту API/App читаємо неприйняті Outbox-рядки і проєктуємо їх у read models (delivery survives restart).
* [ ] `OutboxAuthTests`: анонім → 401; `WarehouseWorker`/`Manager` → 403 на `/api/core/outbox/*`; `Admin` → 200.
* [ ] Оновити існуючі інтеграційні тести, якщо вони сповнюються на миттєву публікацію подій (тепер доставка асинхронна через OutboxProcessor); у тестах можна викликати `process-now` або очікувати polling.
* [ ] Усі тести — в колекції `integration`, дельта-підхід, унікальні префікси, без абсолютних COUNT.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: Stages 1–23, таблиця `core."OutboxMessages"`, сервіс `IOutbox`, `OutboxProcessor`, ендпоінти `/api/core/outbox/*`, гарантія доставки після коміту, відношення до Stage 22 (CQRS read models).
* [ ] Оновити `ERP.API.http`: приклади `GET /api/core/outbox`, `POST /api/core/outbox/{id}/retry`, `POST /api/core/outbox/process-now`.
* [ ] Зафіксувати, що Stage 23 не вводить MassTransit/RabbitMQ (це внесок Stage 24+); поточна реалізація — PostgreSQL Outbox + polling + MediatR.
* [ ] Ручний E2E:
  1. створити замовлення → Outbox-рядок з'явився у `core."OutboxMessages"` одною транзакцією;
  2. почекати polling (або викликати `process-now`) → обробник Finance/CRM/Analytics виконався, рядок позначений `ProcessedAt`;
  3. викликати `/api/core/outbox/{id}/retry` для рядка з помилкою → повторна спроба публікації;
  4. перевірити темну тему й консистентність таблиць.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені; зафіксувати фактичний baseline після Stage 22.

---

## 🚫 Поза межами Stage 23

* Впровадження зовнішнього брокера повідомлень (MassTransit + RabbitMQ, Azure Service Bus, Kafka) — Stage 24+.
* Постачальники повідомлень (email/SMS) і шаблони листів — функціональне розширення, не інфраструктура.
* Розподілений saga/orchestrator між модулями.
* Збезпечення доставки «до прид attained» (exactly-once) зовнішнім системам — лише at-least-once з ідемпотентними обробниками.
* Чистка архіву Outbox через фонове завдання без адмін-ендпоінта (може бути додано пізніше).
* Резервне копіювання/відновлення Outbox таблиці окремо від основних даних.

---

## ✅ Критерії готовності

* [ ] Створено `core."OutboxMessages"`, сервіс `IOutbox`/`Outbox`, `OutboxProcessor` background-сервіс; міграція застосована.
* [ ] Бізнес-запис і Outbox-повідомлення коммітяться атомарно (одна транзакція); відкат бізнесу — жодного повідомлення.
* [ ] Повідомлення публікуються через MediatR після коміту; неопрацьовані рядки переприймаються після рестарту API.
* [ ] Усі обробники подій, що споживають Outbox-повідомлення, ідемпотентні; повторне публікування не подвоює дані.
* [ ] Є адмін-ендпоінти перегляду/повтору/очистки Outbox, лише для `Admin`.
* [ ] `SalesService`, `InventoryService`, `CatalogService` надсилають побічні події через `IOutbox`.
* [ ] Усі існуючі та нові backend-тести зелені; `dotnet test` проходить.
* [ ] `README.md` та `ERP.API.http` оновлено; Stage 23 не обіцяє зовнішній брокер повідомлень.
