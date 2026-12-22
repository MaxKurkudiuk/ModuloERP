# 📋 План: Sales-сервіс і Saga оформлення замовлення (Stage 33)

Виокремлення Sales — найризикованіша частина міграції, бо оформлення замовлення зачіпає склад і фінанси. Замість розподіленої транзакції вводиться **`OrderFulfillmentSaga`** (MassTransit State Machine): Sales публікує команду резервування, Inventory відповідає `StockReserved`/`StockReservationFailed`, saga фіксує стан, а компенсації звільняють резерв. Sales отримує власну БД `erp_sales`, власний хост і маршрут `/api/orders/*` через gateway.

> **Стан на старт (після Stage 32):** `ERP.Gateway` працює, Inventory-сервіс має власну БД і споживає події замовлень. Sales досі в монолозі: `SalesService.CreateOrderAsync` відкриває транзакцію, зберігає `Order`/`OrderItem`, публікує `OrderCreatedEvent` (Inventory списує залишок синхронно/через подію), потім `OrderCommittedEvent` (Finance виставляє інвойс). `PaymentStatus` оновлюється Sales-консьюмером подій Finance (Stage 31).

> **📌 Вхідні зобов'язання з Stage 30 (рішення D5, 2026-12-22):** цей етап несе Фазу 2
> плану `Docs/plans/2026-12-22-d5-broker-switchover.md` — перемикання `Messaging:Mode=Broker`,
> видалення 15 міжконтекстних MediatR-хендлерів і доля `InProcess`. Виконувати після того,
> як сага (Крок 2–3) прибере in-tx `ERP.Modules.Inventory/EventHandlers/OrderCreatedEventHandler.cs`.
> Деталі та чек-лист — у секції «🔁 Вхідні зобов'язання Stage 30 — D5 Phase 2».

---

## 🧭 Ключові рішення етапу

* **Saga замість транзакції на кілька БД.** `OrderFulfillmentSaga` зберігає стан у `sales."SagaStates"` і керує кроками: submit → reserve → commit → (payment) → ship/cancel. Кожен крок — команда/подія з ідемпотентним обробником.
* **Сумісність поведінки.** Історично залишок зменшувався під час створення замовлення. Резерв **одразу конфіксується** в межах кроку submit, тому для користувача нічого не змінюється; резерв потрібен, щоб мати що компенсувати при збої саги.
* **`Idempotency-Key` на `POST /api/orders`.** Повторний запит з тим самим ключем повертає те саме замовлення (унікальний індекс `(UserId, IdempotencyKey)`), а не створює дубль.
* **Синхронний UX, асинхронна реалізація.** API чекає результату резервування до 5 с (request/response), повертає `201` або `409`; якщо Inventory повільний — `202` + `orderId`, UI опитує статус.
* **Таймаути й компенсації.** Сага має `SubmitTimeout` (30 с) → `ReleaseStockCommand` + `Cancelled`. Скасування paid-замовлення ініціює `RefundRequested` для Finance (окремо від сторно інвойсу).
* **Гроші — не в Sales.** `PaymentStatus` у Sales — це проєкція подій Finance (`InvoicePaid`/`InvoiceVoided`), а не джерело істини.
* **Українські тексти, доступи, світла тема.** Повідомлення про 409 — українською, як зараз; `PATCH status` — лише `Admin`/`Manager`; UI «Продажі» не змінюється.

---

## 🏗 Крок 1. `ERP.Services.Sales` і власна БД

* [ ] Створити web-проєкт `ERP.Services.Sales`; посилання: `ERP.Modules.Sales`, `ERP.Contracts`, `ERP.Messaging`; без `ERP.Core.Data` та інших модулів.
* [ ] `Program.cs`: `ConfigureSales()`, `ConfigureDbContext<SalesDbContext>` з `ConnectionStrings:Sales`, `AddErpMessaging()`, `AddHealthChecks()`, Swagger.
* [ ] `SalesDbContext` → `Database=erp_sales`, `HasDefaultSchema("sales")`; додати `SagaStates`, `IdempotencyRecords`.
* [ ] Перенести `OrdersController` (list/details/create/PATCH status) у сервіс; зберегти маршрути та коди відповіді.
* [ ] Перенести `SalesService`, валідатори (`CreateOrderValidator`, `UpdateOrderStatusValidator`) і DTO (`OrderDetailsDto`, `OrderQuery`).
* [ ] `ICatalogReader`: HTTP-реалізація до Core/моноліту на перехідний період; ціна фіксується на момент створення (`OrderItem.BasePrice`), як зараз.
* [ ] Перенести `sales`-дані: `pg_dump --schema=sales modulo_erp_db | psql erp_sales`; перевірити кількості/суми, `Orders.TotalAmount = sum(OrderItems.LineTotal)`.

---

## 🔄 Крок 2. Команди та події Inventory для саги

* [ ] Додати в `ERP.Contracts/Inventory`:
  ```csharp
  public sealed record ReserveStockCommand(Guid CorrelationId, int OrderId, int WarehouseId, IReadOnlyList<ReservedLine> Lines);
  public sealed record ReleaseStockCommand(Guid CorrelationId, int OrderId, string Reason);
  public sealed record StockReservedIntegrationEvent(int OrderId, Guid ReservationId, DateTime ReservedAt);
  public sealed record StockReservationFailedIntegrationEvent(int OrderId, string Reason, IReadOnlyList<UnavailableLine> Lines);
  ```
* [ ] У `ERP.Services.Inventory`: `Reservations` (`ReservationId`, `OrderId`, `WarehouseId`, `Status`, `ExpiresAt`, `CreatedAt`) + `ReservationLines`; унікальність `(OrderId, Status='Active')`.
* [ ] `ReserveStockConsumer`: у транзакції перевіряє доступну кількість (`Quantity - active reservations`), створює резерв, **одразу** списує залишок і пише `StockMovement` (`Outbound`, `Reference=ORDER-{id}`) — поведінка, сумісна з поточною.
* [ ] `ReleaseStockConsumer`: якщо резерв активний — звільняє; якщо вже сконфікований і замовлення скасовано — повертає залишок (`Inbound`, `Reference=CANCEL-{id}`); ідемпотентно за `(OrderId, Reason)`.
* [ ] Публікувати `StockReserved`/`StockReservationFailed` після коміту (bus outbox).
* [ ] Оновити `StockLevelChangedIntegrationEvent`, щоб Analytics бачив і резерви/звільнення.

---

## 🧩 Крок 3. `OrderFulfillmentSaga`

* [ ] Додати `OrderFulfillmentSaga : MassTransitStateMachine<OrderFulfillmentState>` у `ERP.Services.Sales/Sagas`.
* [ ] Стани:
  ```text
  Submitted → StockReserving → StockReserved → AwaitingPayment → Paid → Shipped → Completed
                            ↘ StockReservationFailed → Cancelled
                                     (timeout) → Cancelled
  ```
* [ ] Події: `OrderSubmitted`, `StockReserved`, `StockReservationFailed`, `InvoiceIssued`, `InvoicePaid`, `InvoiceVoided`, `OrderShipped`, `OrderCancelled`, `SubmitTimeout`.
* [ ] Поведінка:
  * `Initially(When(OrderSubmitted)` → `Send(ReserveStockCommand)` → `StockReserving`);
  * `StockReserved` → `Send` команда коміту/підтвердження (або одразу `AwaitingPayment`) + публікація `OrderCommittedIntegrationEvent` для Finance/Analytics/CRM;
  * `StockReservationFailed` → `Cancelled` + українська причина для API;
  * `OrderCancelled` у станах до `Shipped` → `ReleaseStockCommand` + `Cancelled`; після `Paid` — `RefundRequested` для Finance;
  * `SubmitTimeout` → `ReleaseStockCommand` + `Cancelled` + лог/алерт.
* [ ] Персистенція: EF saga repository (`AddSagaStateMachine<OrderFulfillmentSaga, OrderFulfillmentState>().EntityFrameworkRepository(...)`), таблиця `sales."SagaStates"`, індекси `CorrelationId`, `CurrentState`, `UpdatedAt`.
* [ ] `CorrelationId` саги = `OrderId`; `MessageId`/`CausationId` — для трасування.
* [ ] Сага не виконує бізнес-логіку сама: лише оркеструє команди/події.

---

## 🌐 Крок 4. API створення замовлення

* [ ] `POST /api/orders`:
  * приймає `Idempotency-Key` (обов'язковий для нових клієнтів, опційний для старих — генерується на сервері);
  * валідація `CreateOrderValidator` (як зараз);
  * створює `Order` (`Pending`) + `OrderItem` в одній транзакції, зберігає `IdempotencyRecord`, стартує сагу;
  * чекає `StockReserved`/`StockReservationFailed` до 5 с;
  * успіх → `201` + `OrderDetailsDto` (`Pending`/`New`); нестача → `409` з українським текстом і переліком позицій; таймаут → `202` + `Location: /api/orders/{id}`.
* [ ] `GET /api/orders` і `GET /api/orders/{id}` — з `erp_sales`; фільтри/пагінація без змін.
* [ ] `PATCH /api/orders/{id}/status` — валідація переходів (як зараз), публікація `OrderStatusChangedIntegrationEvent`; скасування → `OrderCancelledIntegrationEvent` + сага.
* [ ] Захист від гонок: два замовлення на останню одиницю → одне `201`, одне `409`; перевірити під навантаженням.
* [ ] Повернення `PaymentStatus` — з проєкції подій Finance (Stage 31), з `paymentSyncPending` для UI, якщо подія ще в дорозі.

---

## 💳 Крок 5. Оплата, скасування, повернення

* [ ] Sales-консьюмери `InvoicePaidIntegrationEvent`/`InvoiceVoidedIntegrationEvent` оновлюють `PaymentStatus` (ідемпотентно за `MessageId`).
* [ ] Скасування:
  * `New`/`Pending` → звільнити резерв, `Cancelled`;
  * `Paid` → `RefundRequested` (команда Finance) + `Cancelled` після підтвердження `RefundCompleted`;
  * `Shipped` → заборонено (як зараз, `409`).
* [ ] Не торкатися залишків під час оплати інвойсу (правило з попереднього рефакторингу зберігається): рухи — лише на commit/cancel замовлення.
* [ ] Додати `OrderCancellationReason` (укр. текст) для відображення в UI, якщо скасування ініційоване сагою.

---

## 🔀 Крок 6. Cutover

* [ ] Запустити Sales-сервіс (5201) поряд із монолітом; gateway-маршрут `/api/v1/orders/*` → Sales.
* [ ] Паритетний тест: створити замовлення через старий і новий шлях на однакових даних — порівняти `Order`, `OrderItems`, рухи складу, інвойс.
* [ ] Увімкнути маршрут для 5% користувачів (feature flag/header), потім 100%.
* [ ] Прапорець відкату: маршрут на моноліт + пауза саги (`Sales:SagaEnabled=false`), нові замовлення не стартують.
* [ ] Після стабілізації — вимкнути Sales-контролери в монолозі; код лишається до Stage 38.
* [ ] Reconciliation-job: порівнює `Orders` у `erp_sales` і `sales`-схемі моноліту за період cutover; алерт на розбіжність.

## 🔁 Вхідні зобов'язання Stage 30 — D5 Phase 2

Деталі та повний чек-лист: `Docs/plans/2026-12-22-d5-broker-switchover.md` (Фаза 2,
Stage 33). Рішення D5 ухвалено 2026-12-22 — варіант B+C (див. D5-нотатку в плані Stage 30).

* [ ] Передумова: reservation saga (Крок 2–3) замінює in-tx списання стоку —
      legacy-хендлер `ERP.Modules.Inventory/EventHandlers/OrderCreatedEventHandler.cs`
      більше не потрібен.
* [ ] Drain журналу: усі рядки `core."OutboxMessages"` мають `ProcessedAt IS NOT NULL`
      (перевірка через `/admin/outbox`).
* [ ] Дефолт `Messaging:Mode = Broker` у `ERP.API/appsettings.json`.
* [ ] Видалити 15 міжконтекстних MediatR-хендлерів (`ERP.Modules.*/EventHandlers/`;
      перелік — у плані D5).
* [ ] Вирішити долю `InProcess` (видалити чи лишити kill-switch) і стратегію
      інтеграційного сюїту без MediatR-хендлерів (відкрите питання в плані D5).
* [ ] Dev-перевірка в `Broker`: `[Audit]` лише broker-half, side effects рівно один раз,
      `/admin/messaging`, `/health/ready`; оновити D5-чекбокс у плані Stage 30,
      `STATE.md`, `ARCHITECTURE.md`.

---

## 🧪 План тестів

* [ ] `OrderSagaTests` (MassTransit Test Harness):
  * happy path: submit → reserve → committed → invoice issued;
  * `StockReservationFailed` → `Cancelled`, резерв не залишився;
  * timeout → `ReleaseStockCommand` + `Cancelled`;
  * скасування до оплати → звільнення; після оплати → `RefundRequested`;
  * повторна доставка кожної події не змінює стан.
* [ ] `OrderApiTests`: `201`/`409`/`202`, idempotency key, валідація, RBAC (`WarehouseWorker` не може `PATCH status`).
* [ ] `ConcurrencyTests`: N паралельних замовлень на 1 одиницю → рівно одне успішне.
* [ ] `PaymentProjectionTests`: `InvoicePaid` → `Paid`; `InvoiceVoided` → `Unpaid`; повтор не дублює.
* [ ] `SalesMigrationParityTests`: кількості/суми після копіювання збігаються.
* [ ] E2E через gateway: створити замовлення → з'явилось у списку → склад списав → інвойс створився.

---

## 📚 Документація та фінальна верифікація

* [ ] Оновити `README.md`: Sales-сервіс, сага, `Idempotency-Key`, схема `SagaStates`, порти, прапорці.
* [ ] Оновити `ERP.API.http`: `POST /api/v1/orders` з `Idempotency-Key`, приклади `202`/`409`.
* [ ] ADR `Docs/ADR/0007-order-saga.md`: чому оркестрація (а не хореографія), стани, компенсації, таймаути.
* [ ] Оновити `ARCHITECTURE.md`: `ERP.Services.Sales` з БД `erp_sales`, `OrderFulfillmentSaga` (стан, компенсації, таймаути), `Idempotency-Key` у потокі оформлення замовлення.
* [ ] Ручний E2E:
  1. створити замовлення → `201`, залишок зменшився, інвойс з'явився;
  2. замовити більше, ніж є → `409` з українським текстом, залишок не змінився;
  3. скасувати `Paid`-замовлення → запит на повернення коштів, залишок повернувся;
  4. повторити POST з тим самим `Idempotency-Key` → те саме замовлення, без дубля.
* [ ] `dotnet test`, `ng test`, `ng build` — зелені.

---

## 🚫 Поза межами Stage 33

* Розподілений 2PC/XA — використовуємо saga.
* Автоматичний арбітраж «завислих» саг без адмін-інструмента (базовий timeout є, повний UI — Stage 38).
* Виокремлення Finance/Analytics — Stage 34.
* Повноцінний BFF/агрегація відповідей для UI.
* Повернення коштів через платіжні провайдери (лише статус/подія).

---

## ✅ Критерії готовності

* [ ] `ERP.Services.Sales` працює з `erp_sales`; міграції й дані перенесені та перевірені.
* [ ] `OrderFulfillmentSaga` керує резервуванням, комітом і компенсаціями; стан зберігається в БД і переживає рестарт.
* [ ] `POST /api/orders` підтримує `Idempotency-Key`, повертає `201`/`202`/`409` з українськими текстами.
* [ ] Повторна доставка будь-якої події не створює дублів замовлень/рухів/інвойсів.
* [ ] Оплата/сторно інвойсу синхронізують `PaymentStatus` через події; залишки не змінюються.
* [ ] UI «Продажі» працює через gateway без змін; є прапорець відкату.
* [ ] Stage 30 D5 Phase 2 виконано (Mode=Broker дефолт, 15 хендлерів видалено,
      доля InProcess/сюїту вирішена) або свідомо перевідкладено з записаним рішенням.
* [ ] Усі тести (сага, конкурентність, паритет) зелені; README/ADR оновлені.
