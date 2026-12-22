# 📋 План: D5 — перемикання на `Mode=Broker` (Stage 30, відкладено)

**Статус рішення:** ухвалено 2026-12-22 — варіант **B+C** (див. нижче).
**Реалізація:** пізніше, **Stage 33** (разом із reservation saga), після окремого go-ahead.
**Статус Фази 1:** ✅ виконано 2026-12-22 — пін `TestFixture` (коміт `30.9.1`; сюїт
395/395 з і без секрету `Messaging:Mode=Dual`); dev-стабілізація в `Dual` перевірена
сценаріями A–D (результати — в апендиксі внизу). Критерій «`/metrics` містить
метрики черг» не виконано: метрики MassTransit не експортуються в Prometheus —
виноситься на Stage 37 (Observability); стан черг спостерігається через
`/api/core/messaging/queues`.
**Контекст:** `Docs/Stages/Stage 30_RabbitMQ-Event-Bus-Plan.md` (D5-нотатка біля чекбокса
«Після стабілізації в тестах і dev — перемкнути `Mode=Broker`…»), `Docs/STATE.md`.

---

## 🧭 Рішення (B+C)

1. **`Messaging:Mode=InProcess` лишається дефолтом** у `ERP.API/appsettings.json`.
2. **Хендлери НЕ видаляються зараз**: 16 міжконтекстних MediatR-хендлерів у
   `ERP.Modules.*/EventHandlers/` лишаються InProcess/аварійним шляхом.
3. **Стабілізація в dev — `Messaging:Mode=Dual`** (обидві половини: MediatR-хендлери +
   bus-консюмери; захищено business-level dedup за природними ключами). Тільки через
   user-secrets, не в репо.
4. **`TestFixture` явно пінить `Messaging:Mode=InProcess` (+ `RabbitMq:Enabled=false`)** —
   обов'язково першим кроком, бо `WebApplicationFactory` працює в `Development` і читає
   user-secrets `ERP.API` (той самий механізм, через який фікстур уже оверрайдить
   `DatabaseSettings:Password`/`JwtSettings:Secret`).
5. **Сам switchover** (drain журналу → `Broker`-дефолт → видалення хендлерів) —
   **Stage 33**, коли reservation saga прибере in-tx `OrderCreated` і потоки подій
   переписуватимуться.

### Чому не зараз (підстави)

1. **Тестовий сюїт.** Спільний інтеграційний фікстур працює `InProcess`, і всі
   side-effect перевірки 385 тестів спираються на синхронні MediatR-хендлери
   (`ContractDispatcherTests`: «the shared fixture host runs Messaging:Mode=InProcess…
   every side-effect assertion in the suite relies on»). Видалення хендлерів змусить
   весь сюїт переїхати на Broker: брокер-контейнер для всіх класів, async-polling у
   кожному асертіоні, повільніше і флакі.
2. **Система все одно «мішана».** In-tx `Inventory/EventHandlers/OrderCreatedEventHandler.cs`
   (списання стоку в транзакції замовлення) лишається на MediatR до Stage 33
   reservation saga — частковий switchover не дає чистого «все через брокер».
3. **Суперечність із критерієм готовності.** Stage 30 план L596: «`Mode=Broker` працює;
   `InProcess` лишається як аварійний перемикач», тоді як D5-нотатка визнає, що після
   видалення хендлерів `InProcess` більше не є валідним поверненням. Відкладення знімає
   суперечність.
4. **Stage 32/33 переписують event flow** (екстракція сервісів + сага) — видалені зараз
   хендлери довелося б переробляти вдруге.
5. **«`Mode=Broker` працює» вже доведено**: 10 брокерних інтеграційних тестів
   (retry/DLQ, publish, consume, health) + dispatcher matrix (`ContractDispatcherTests`,
   `MessagingPublishTests`, `MessagingRetryTests`, `MessagingHealthTests`).

---

## Фаза 1 — стабілізація dev у `Dual` (можна виконувати зараз)

### 1.1 Пін тестового фікстура — ПЕРШИМ (`test-writer`, лише тестові файли)

`ERP.IntegrationTests/TestFixture.cs`, у `WithWebHostBuilder`, після наявних `UseSetting`:

```csharp
// D5: the shared suite must stay on the MediatR flow regardless of a
// developer's dev-stabilization override in ERP.API user secrets
// (WebApplicationFactory runs in Development and loads them).
builder.UseSetting("Messaging:Mode", "InProcess");
builder.UseSetting("Messaging:OutboxEnabled", "false");
builder.UseSetting("RabbitMq:Enabled", "false");
```

- Перевірка: `dotnet test ERP.IntegrationTests` → **395/395** як без, так і з
  `Messaging:Mode=Dual` у user-secrets (пін гарантує друге).
- `MessagingTestSupport.CreateBrokerFactory` не чіпати — він явно ставить `Broker`.

### 1.2 Dev-перемикач (не комітити; лише user-secrets)

```bash
docker compose up -d                                  # erp_db + erp_rabbitmq
dotnet user-secrets set "Messaging:Mode" "Dual" --project ERP.API
dotnet run --project ERP.API --launch-profile https
```

`appsettings.json` і `appsettings.Development.json` **не змінювати**.
`Messaging:OutboxEnabled` лишається `false` (доставка — через журнал +
`DualOutboxContractDispatcher`; EF-outbox заглушки не потрібні).

### 1.3 Сценарії прогріву (через UI або Swagger)

1. Створити замовлення → коміт → оплата: сток списано in-tx (`OrderCreated`),
   invoice створено (Finance `OrderCommitted`), CRM/Analytics проєкції оновлено.
2. Скасувати замовлення: повернення стоку (dedup за `Reference` — D2 guard),
   Analytics-проєкція скасування.
3. Purchase order received: склад + Analytics.
4. Зміни item / warehouse: Analytics (`ItemChanged`, `WarehouseChanged`).
5. Delivery status changed: CRM/Finance/Analytics.

### 1.4 Критерії виходу зі стабілізації

- Логи `[Audit]`: для кожного journaled-контракту — **обидві половини**:
  `AuditNotificationPublisher` (`ERP.Core/Behaviors/`) і broker-аудит
  `BrokerAuditLog` («`[Audit] Publishing {Contract} to broker (MessageId=…,
  CorrelationId=…, TraceId=…) …`»); немає «застряглих» рядків журналу.
- Немає дублікатів бізнес-артефактів: 1 інвойс на замовлення, 1 рух стоку на
  `Reference`, проєкції відповідають очікуваним, без подвійних нарахувань.
- `/admin/outbox`: pending/failed = 0; `/admin/messaging`: немає зростання `_error`,
  DLQ порожні; `/health/ready` healthy; ~~`/metrics` містить метрики черг~~ —
  **перенесено на Stage 37** (метрики MassTransit не експортуються в Prometheus;
  стан черг — через `/api/core/messaging/queues`).
- Rollback: `dotnet user-secrets remove "Messaging:Mode" --project ERP.API` — миттєво;
  InProcess-шлях не змінювався, записані консюмерами дані узгоджені за природними ключами.

---

## Фаза 2 — switchover (Stage 33)

> Відстеження: `Docs/Stages/Stage 33_Sales-Service-Saga-Plan.md` → секція
> «🔁 Вхідні зобов'язання Stage 30 — D5 Phase 2» (там же — у «Критеріях готовності»).

### Передумови (усі обов'язкові)

- [ ] Stage 33 reservation saga замінює in-tx `OrderCreatedEventHandler`.
- [ ] Фаза 1 пройдена без аномалій (після останньої релевантної зміни).
- [ ] Ухвалено рішення щодо тестового сюїту і долі `InProcess` (див. «Відкриті питання»).

### Чек-лист перемикання (перенесено з D5-нотатки Stage 30)

- [ ] **1. Drain журналу:** усі рядки `core."OutboxMessages"` мають
      `ProcessedAt IS NOT NULL` (або видалені / дооброблені). Інакше перемикання
      втратить MediatR-половину для недоставлених рядків. Перевірка: `/admin/outbox`
      (pending = 0) або SQL.
- [ ] **2. Дефолт:** `Messaging:Mode = Broker` у `ERP.API/appsettings.json`
      (`RabbitMq:Enabled=true` лишається; `OutboxEnabled` не потрібен для доставки —
      MT outbox/inbox-таблиці лишаються на потім, D1).
- [ ] **3. Dev-перевірка в Broker:** усі сценарії 1.3 → side effects рівно один раз;
      `[Audit]` — лише broker-half; `/admin/messaging` — черги; `/health/ready` healthy.
- [ ] **4. Видалити 15 міжконтекстних MediatR-хендлерів** (16-й,
      `ERP.Modules.Inventory/EventHandlers/OrderCreatedEventHandler.cs`, лишається до
      саги; після саги — і його):
      - CRM: `OrderStatusChangedCommittedEventHandler`, `OrderCommittedEventHandler`
      - Finance: `OrderStatusChangedCommittedEventHandler`, `OrderCommittedEventHandler`,
        `OrderCancelledCommittedEventHandler` (log-only; bus-консюмера свідомо немає)
      - Inventory: `PurchaseOrderReceivedEventHandler`, `OrderCancelledEventHandler`
      - Delivery: `OrderStatusChangedCommittedEventHandler`
      - Analytics: `OrderCommittedEventHandler`, `OrderStatusChangedCommittedEventHandler`,
        `OrderCancelledCommittedEventHandler`, `PurchaseOrderReceivedEventHandler`,
        `StockLevelChangedEventHandler`, `ItemChangedEventHandler`,
        `WarehouseChangedEventHandler`

      (14 з 15 мають 1:1 bus-консюмерів у `ERP.Modules.*/Consumers/`; 14 консюмерів
      зареєстровано в `MessagingExtension.ConfigureMessaging`.)
- [ ] **5. Доля `InProcess`:** після видалення хендлерів `BridgeOutboxContractDispatcher`
      (`ERP.Core/Messaging/`), `IntegrationEventBridge`, `DualOutboxContractDispatcher`
      і `MessagingMode.InProcess` втрачають сенс — або видалити разом із режимом, або
      лишити режим як «лише команди/запити». Оновити `MessagingExtension`,
      `MessagingOptions` doc, критерій L596 плану.
- [ ] **6. Документація:** D5-чекбокс у Stage 30 плані (закрити), `STATE.md`,
      `ARCHITECTURE.md` (потік подій), Stage 33 план.

### Відкриті питання (вирішити на старті Stage 33)

- **Як інтеграційний сюїт житиме без MediatR-хендлерів** — головна ціна D5:
  (a) перевести спільний fixture на Broker + polling у всіх side-effect асертіонах
      (великий рефактор тестів, `test-writer`);
  (b) лишити InProcess як direct-dispatch без MediatR (диспетчер викликає ті самі
      shared-сервіси, що й консюмери — ~15 мапінгів контракт→сервіс);
  (c) гібрид: нові тести — Broker, старі — direct.
- **Доля `InProcess`** після видалення хендлерів (видалити enum-член чи лишити
  kill-switch без подій).
- **D1 + MessageId-inbox dedup:** у Broker-only без InProcess-половини бізнес-дедуп
  лишається єдиним захистом від дублікатів до Stage 33+ (не блокер D5).

---

## 📂 Файли

**Фаза 1:** `ERP.IntegrationTests/TestFixture.cs` (пін; `test-writer`) + dev user-secret
(поза репо). Більше нічого в репо не змінюється.

**Фаза 2:** `ERP.API/appsettings.json`; 15 файлів `ERP.Modules.*/EventHandlers/*.cs`
(видалення; + `OrderCreatedEventHandler` після саги); `ERP.API/Extensions/MessagingExtension.cs`,
`ERP.Core/Messaging/BridgeOutboxContractDispatcher.cs`, `ERP.Core/Messaging/IntegrationEventBridge.cs`,
`ERP.Messaging/Dispatchers/{DualOutboxContractDispatcher,BusOutboxContractDispatcher}.cs`
(доля InProcess); `ERP.IntegrationTests/*` (стратегія сюїту); доки (план + `STATE.md` +
`ARCHITECTURE.md`).

---

## ✅ Верифікація

- **Фаза 1:** `dotnet test ERP.IntegrationTests` → 395/395 (пін працює навіть з `Dual` у
  user-secrets); ручні сценарії 1.3 + критерії 1.4. `ng test`/`ng build` не зачіпаються.
- **Фаза 2:** `dotnet test ERP.IntegrationTests` (зелений у новій стратегії сюїту),
  `ng test`, `ng build`; ручні сценарії 3 у dev; рев'ю `review` + `architect` + `security`
  (DI/конфігурація/видалення обробників), за зміни DI — `architect`.

---

## 📝 Апендикс — результати Фази 1 (2026-12-22)

**1.1 Пін:** коміт `30.9.1` (`TestFixture.cs` + коментар у `ContractDispatcherTests.cs`).
Сюїт: 395/395 без піна, 395/395 з піном, 395/395 з піном + `Messaging:Mode=Dual` у
user-secrets. Рев'ю `review`: APPROVED (🔴0/🟠0/🟡0/⚪1 — коментар оновлено тим самим комітом).

**1.2 Dev-перемикач:** `Messaging:Mode=Dual` через user-secrets `ERP.API`; `erp_db` +
`rabbitmq` піднято (`docker compose up -d erp_db rabbitmq`); API на хості (:5001),
шина активна — 14 ендпоінтів зареєстровано + `Bus started: rabbitmq://localhost/`.

**1.3 Сценарії (side effects перевірені через DB + логи):**

| # | Сценарій | Результат |
|---|------|--------|
| A | Замовлення #81: створити → скасувати | Сток 49→47→49 (повернення рівно один раз, `Reference=ORD-81` — 1 запис, **D2-дедуп працює**); журнал `OrderCancelled` + `OrderStatusChanged` processed, retries=0; `[Audit]` обидві половини |
| B | Замовлення #82: створити → оплатити | Сток 49→48; інвойс для #82 — 1 запис до і після оплати (**без дублікатів**); CRM рівно один раз (OrdersCount 1→2, TotalSpent +25479.02, Pipeline→1600); `[Audit]` обидві половини |
| C | Створення item + warehouse | `ItemChanged`/`WarehouseChanged` — журнал processed; `[Audit]` обидві половини (0ms/1ms + broker MessageId); Analytics read models оновлено (item #9, warehouse #8) |
| D | PO #6: Draft→Ordered→Receive | Сток 18→28 (рівно +10, 1 запис `Reference=PO-6` — **дедуп працює**); журнал processed; `[Audit]` обидві половини |
| E | Замовлення #82 → Shipped (+ життєвий цикл доставки) | Перехід статусу + реакція CRM/Finance підтверджені (без подвійного нарахування); Delivery-консюмер — no-op (без shipment). Повний життєвий цикл доставки зі стабом перевізника на хості не ганявся (ключі перевізників у appsettings порожні; реальні API заборонені) — механізм уже доведено на 6 типах контрактів |

**1.4 Критерії виходу:**
- `[Audit]` обидві половини — ✅ для всіх сценаріїв (`AuditNotificationPublisher` +
  `BrokerAuditLog` з MessageId).
- Немає дублікатів бізнес-артефактів — ✅ (сток, інвойси, CRM-проєкції — рівно один раз).
- `/admin/outbox`: pending=0, failed=0 (processed=35) — ✅.
- `/admin/messaging`: 0 error-черг, ready=0, unacked=0, 14 черг × 1 консюмер — ✅.
- `/health/ready` (потрібна авторизація): **Healthy** — db + rabbitmq — ✅.
- Метрики черг у `/metrics` — ❌ не експортуються (MassTransit не підв'язано до
  Prometheus) → **виноситься на Stage 37**.

**Тестові дані в dev-БД:** замовлення #81 (Cancelled), #82 (Shipped), item #9
`SKU-D5-STAB`, warehouse #8 `WH-D5-STAB`, PO #6 (Received, +10 стоку item #4).
Шкідливих немає; за бажанням можна почистити.
