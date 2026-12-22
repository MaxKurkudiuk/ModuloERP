# 📋 План: D5 — перемикання на `Mode=Broker` (Stage 30, відкладено)

**Статус рішення:** ухвалено 2026-12-22 — варіант **B+C** (див. нижче).
**Реалізація:** пізніше, **Stage 33** (разом із reservation saga), після окремого go-ahead.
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
  DLQ порожні; `/health/ready` healthy; `/metrics` містить метрики черг.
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
