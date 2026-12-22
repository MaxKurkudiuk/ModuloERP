# 📋 План: RabbitMQ + MassTransit — зовнішня шина подій (Stage 30)

Цей етап замінює in-process доставку міжконтекстних подій (`IMediator.Publish` + `OutboxProcessor`, Stage 23) на реальний брокер **RabbitMQ** через **MassTransit**, вводить окремий проєкт контрактів `ERP.Contracts` і бібліотеку `ERP.Messaging`. Моноліт залишається одним процесом, але вчиться публікувати/споживати події так, ніби сервіси вже розділені. Це фундамент для всіх наступних етапів виокремлення.

> **Стан на старт (після Stage 29):** `core."OutboxMessages"` + `OutboxProcessor` публікують через `IMediator.Publish` у новому scope. Події (`OrderCreatedEvent`, `OrderCommittedEvent`, `OrderCancelledCommittedEvent`, `OrderStatusChangedCommittedEvent`, `PurchaseOrderReceivedEvent`, `StockLevelChangedEvent`, `ItemChangedEvent`) описані в `ERP.Core/Events`. Обробники — `INotificationHandler<T>` у модулях. `docker-compose.yml` містить лише `erp_db`. Health Checks і `/metrics` уже є (Stage 29).

---

## 🧭 Ключові рішення етапу

* **MediatR лишається для команд/запитів усередині процесу.** `IMediator.Send` (CQRS, Stage 22) не змінюється. `IMediator.Publish` поступово витісняється шиною `IPublishEndpoint` для подій, що перетинають межі контекстів.
* **Окремі контракти.** Усі integration events живуть у `ERP.Contracts` (новий проєкт, без EF/MediatR-залежностей). Модулі посилаються на контракти, а не на типи інших модулів.
* **MassTransit як абстракція над RabbitMQ.** Топологія (exchanges/queues/DLQ) створюється автоматично через `ConfigureEndpoints`, retry-політики — декларативно. Версію MassTransit зафіксувати в `Directory.Packages.props` і перевірити ліцензійні умови (у новіших major-версіях MassTransit умови ліцензування змінювалися); за потреби — `RabbitMQ.Client` + власна тонка обгортка.
* **Outbox стає bus-outbox.** `OutboxMessage` більше не викликає `IMediator.Publish` сам — він публікує через `IPublishEndpoint` (MassTransit EF Outbox), а `OutboxProcessor` стає аварійним/backfill-механізмом на час перехідного періоду.
* **Dual-publish на час міграції.** Прапорець `Messaging:Mode = InProcess | Broker | Dual` дозволяє публікувати і в MediatR, і в RabbitMQ, доки всі обробники не переїдуть на consumers.
* **At-least-once + ідемпотентність.** Кожен consumer отримує EF Inbox; бізнес-обробники перевіряють природні ключі (наприклад, `Invoices.OrderId`, `(WarehouseId, ItemId)`, `StockMovements.Reference`).
* **Українські тексти, доступи, світла тема.** Повідомлення про помилки — українською; адмін-перегляд черг — лише `Admin`; жодних змін у дизайні наявних сторінок.

---

## 🏗 Крок 1. Інфраструктура RabbitMQ

* [x] Додати в `docker-compose.yml` сервіс `rabbitmq`:
  <!-- Виконано (2026-12-21): сервіс розташований після erp_db; образ rabbitmq:4-management-alpine, container erp_rabbitmq, RABBITMQ_DEFAULT_USER/PASS/VHOST за планом; замість голих портів — loopback-біnds 127.0.0.1:5672/15672 (конвенція Stage 29); healthcheck rabbitmq-diagnostics -q ping (10s/5s/10). depends_on у erp_api свідомо відкладено — API не під'єднується до брокера до Кроку 3. Перевірено: docker compose config OK; контейнер healthy за ~10 с; ping exit 0; AMQP 5672 з хоста — TCP OK. -->
  ```yaml
  rabbitmq:
    image: rabbitmq:4-management-alpine
    container_name: erp_rabbitmq
    environment:
      RABBITMQ_DEFAULT_USER: erp
      RABBITMQ_DEFAULT_PASS: ${RABBITMQ_PASSWORD:-erp_dev_password}
      RABBITMQ_DEFAULT_VHOST: /
    ports:
      - "5672:5672"   # AMQP
      - "15672:15672" # Management UI
    volumes:
      - rabbitmqdata:/var/lib/rabbitmq
    healthcheck:
      test: ["CMD", "rabbitmq-diagnostics", "-q", "ping"]
      interval: 10s
      timeout: 5s
      retries: 10
  ```
* [x] Додати `rabbitmqdata` у `volumes:`; оновити `.gitignore`/`.env.example` (пароль не комітити; значення за замовчуванням у compose — лише для локальної розробки).
  <!-- Виконано (2026-12-21): rabbitmqdata додано до volumes; .env раніше НЕ ігнорувався (існуючий пропуск — README зі Stage 29 уже радив перевизначати налаштування через .env) → додано в .gitignore; створено .env.example з трьома перевизначеннями compose (JWT_SECRET, GRAFANA_ADMIN_PASSWORD, RABBITMQ_PASSWORD) та dev-дефолтами. Пароль брокера — ${RABBITMQ_PASSWORD:-erp_dev_password} (той самий патерн dev-фолбеку, що й JWT_SECRET/GRAFANA_ADMIN_PASSWORD). До речі: .env уже був у обох .dockerignore (Stage 29). -->
* [x] Додати `RabbitMq`-секцію в `appsettings.json` (без пароля) і User Secrets для пароля:
  <!-- Виконано (2026-12-21): секцію додано після Outbox — усі поля за планом (Host localhost, Port 5672, VirtualHost /, Username erp, Password "" — порожній згідно з конвенцією репо (реальне значення лише у User Secrets), PrefetchCount 16, RetryLimit 5, Enabled true); user-secrets ERP.API встановлено RabbitMq:Password = erp_dev_password (синхронізовано з compose-дефолтом). Секція поки нічим не читається — споживач з'явиться в Кроці 3. -->
  ```json
  "RabbitMq": {
    "Host": "localhost",
    "Port": 5672,
    "VirtualHost": "/",
    "Username": "erp",
    "Password": "",
    "PrefetchCount": 16,
    "RetryLimit": 5,
    "Enabled": true
  }
  ```
* [x] Увімкнути management-плагін (входить в `-management` образ) і перевірити `http://localhost:15672`.
  <!-- Виконано (2026-12-21): плагін вбудований у rabbitmq:4-management-alpine; UI http://localhost:15672/ → HTTP 200; rabbitmqctl list_users → erp [administrator]; list_vhosts → /; volume modularerp_rabbitmqdata створено автоматично. -->
* [x] Описати в `README.md` запуск брокера і скидання volume (`docker compose down -v`).
  <!-- Виконано (2026-12-21): README.md + дзеркальний README.ua.md — мапа репозиторію (erp_rabbitmq), prerequisites, §7 (коментар до `docker compose up -d` тепер перераховує erp_rabbitmq + новий bullet RabbitMQ: Management UI, облікові дані erp/erp_dev_password, AMQP 5672, скидання volume лише брокера через docker volume rm modularerp_rabbitmqdata та повне down -v). -->

---

## 📦 Крок 2. Проєкт контрактів `ERP.Contracts`

* [x] Створити class library `ERP.Contracts` (net10.0, без EF Core / MediatR / MassTransit-залежностей, лише `System.Text.Json` за потреби).
  <!-- Виконано (2026-12-21): створено net10.0 (ImplicitUsings/Nullable — як в ERP.Core); нуль PackageReference/ProjectReference — навіть System.Text.Json не знадобився (record-и серіалізує те, що внесе MassTransit у Кроці 3). Збірка ModuloERP.slnx — 0 errors. -->
* [x] Додати структуру за контекстами:
  <!-- Виконано (2026-12-21): папки Common/Core/Inventory/Sales/Finance/Purchasing + namespaces за папками. Analytics-папку свідомо опущено: за каталогом роадмапи Analytics лише споживає події (проєкції), не публікує; git і так не тримає порожніх каталогів. -->
  ```text
  ERP.Contracts/
    Common/IntegrationEvent.cs   // базовий record: MessageId, OccurredAt, CorrelationId?, CausationId?
    Core/{ItemChangedIntegrationEvent, CustomerRegisteredIntegrationEvent, ...}
    Inventory/{StockReservedIntegrationEvent, StockLevelChangedIntegrationEvent, ...}
    Sales/{OrderSubmittedIntegrationEvent, OrderCommittedIntegrationEvent, ...}
    Finance/{InvoiceIssuedIntegrationEvent, InvoicePaidIntegrationEvent, ...}
    Analytics/...
  ```
* [x] Визначити базовий контракт:
  <!-- Виконано (2026-12-21): Common/IntegrationEvent.cs — abstract record за фрагментом коду з плану (MessageId/OccurredAt/CorrelationId?/CausationId?). Рішення: доменні мітки часу legacy-подій (CancelledAt/PaidAt/IssuedAt/ChangedAt/ReceivedAt/RegisteredAt/CreatedAt) мапляться на базовий OccurredAt — один момент факту, жодних дубльованих timestamp-полів (ризик розбіжності publisher-ів). Для Stage 31: її sketch PaidAt/VoidedAt → OccurredAt (зауважено в XML-docs InvoicePaid/Voided). -->
  ```csharp
  public abstract record IntegrationEvent
  {
      public Guid MessageId { get; init; } = Guid.NewGuid();
      public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
      public string? CorrelationId { get; init; }
      public string? CausationId { get; init; }
  }
  ```
* [x] Перенести/продублювати наявні події як integration-контракти (immutable `record`, лише примітиви та власні DTO, жодних EF-сутностей).
  <!-- Виконано (2026-12-21): 16 контрактів + OrderLineSnapshot DTO + 2 enums (ItemChangeType, WarehouseChangeType) + базовий IntegrationEvent. Усі 9 legacy-подій ERP.Core/Events mapped: ItemChanged, StockLevelChanged, WarehouseChanged (уключено попри пропуск у каталозі роадмапи — на ньому тримаються Analytics-проєкції), OrderCreated→OrderSubmitted, OrderCommitted (повний payload, legacy CustomerInfo залишено з XML-doc), OrderCancelledEvent+OrderCancelledCommittedEvent→один OrderCancelledIntegrationEvent (post-commit факт; обидва споживачі покриті), OrderStatusChangedCommitted→OrderStatusChanged, PurchaseOrderReceived. Нові з каталогу роадмапи: StockReserved/StockReservationFailed (сага — Stage 33), PaymentStatusChanged, CustomerRegistered, StockMovementRecorded (поля-проєкції StockMovement; Type — string), InvoiceIssued (subset Invoice), InvoicePaid/InvoiceVoided (payload за Stage 31-планом). DTO: OrderLineSnapshot (superset OrderStockItem/OrderInvoiceItem — один снапшот для трьох Sales-подій), PurchaseOrderReceivedItem (дзеркало legacy); enums ItemChangeType/WarehouseChangeType відтворюють legacy. Статуси/типи — string за конвенцією legacy-подій (чужий enum не витікає). -->
* [x] Зафіксувати правило версіонування: зворотносумісні зміни — додавання полів; несумісні — новий тип `...V2IntegrationEvent` і паралельна робота publisher/consumer.
  <!-- Виконано (2026-12-21): правило зафіксовано в XML-doc коментарі базового IntegrationEvent.cs (додавання полів = сумісні зміни; новий V2-тип + паралельна робота = несумісні). -->
* [x] Додати `ERP.Contracts` у `ModuloERP.slnx` і як `ProjectReference` до `ERP.Core`/модулів, яким потрібні контракти (без циклів).
  <!-- Виконано (2026-12-21): у slnx додано (після ERP.Core) — solution build зелений. ProjectReference свідомо відкладено до перших споживачів: Крок 3 (ERP.Messaging) і Кроки 4–6 (модулі-публікери/консьюмери); зараз контракти ще не імпортує жоден проєкт, тож референси були б мертвими навантаженням. Цикли неможливі конструктивно: ERP.Contracts не має жодних посилань. -->

---

## 🔌 Крок 3. Бібліотека `ERP.Messaging`

* [x] Створити `ERP.Messaging` (class library) з пакетами `MassTransit.RabbitMQ`, `MassTransit.EntityFrameworkCore` (версія — у `Directory.Packages.props`).
  <!-- Виконано (2026-12-21): версія 8.5.13, а НЕ 9.x — nuspec-ліцензії: 9.3.1 = Massient commercial
       (massient.com/license, підписка/платіж), 8.5.13 = Apache-2.0 (license expression); водночас
       MassTransit.EntityFrameworkCore 8.5.13 залежить від EF Core Relational ≥ 10.0.16 — NuGet
       unification піднімає ВЕСЬ граф ERP.API до EF 10.0.16 (project.assets.json перевірено:
       EntityFrameworkCore/Relational/Abstractions = 10.0.16, Design лишається 10.0.12); patch-рівень,
       тести зелені; явний пінінг EF-стека на 10.0.16 — окреме chore-рішення (carry-over). RabbitMQ.Client
       7.3.0 (той самий, що в 9.x). Directory.Packages.props у репо НЕ існує (знахідка
       Кроку 2) → версії запінені в csproj. Додатково explicit: RabbitMQ.Client 7.3.0 (health-check),
       Microsoft.Extensions.Diagnostics.HealthChecks 10.0.16, Configuration.Binder + Options.ConfigurationExtensions 10.0.12.
       ProjectReference на ERP.Contracts — згідно з нотаткою Кроку 2 (перший споживач); перший using — Крок 4. -->
* [x] Реалізувати `RabbitMqOptions` + `AddErpMessaging(this IServiceCollection, IConfiguration)`:
  <!-- Виконано (2026-12-21): за snippetом (Host/PrefetchCount/UseMessageRetry.Exponential/ConfigureEndpoints);
       відхилення: AddConsumers відкладено до Кроку 5 — у 8.5.13 AddMassTransit можливий ЛИШЕ ОДИН
       раз на контейнер (другий виклик кидає ConfigurationException, верифіковано за тегом v8.5.13),
       тож консьюмери модулів Кроку 5 реєструються ВСЕРЕДИНІ ЄДИНОГО виклику (механізм — params
       Assembly[] або contributor-патерн — вирішується там); на Кроці 3 консьюмерів ще немає.
       Дефолт Mode=InProcess + kill-switch RabbitMq:Enabled → автобус НЕ реєструється, MediatR-потік
       і тести лишаються незмінними. -->
  ```csharp
  services.AddMassTransit(x =>
  {
      x.SetKebabCaseEndpointNameFormatter();
      x.AddConsumers(typeof(Program).Assembly);
      x.AddEntityFrameworkOutbox<SalesDbContext>(o => { o.UsePostgres(); o.UseBusOutbox(); });
      x.UsingRabbitMq((ctx, cfg) =>
      {
          cfg.Host(options.Host, options.Port, options.VirtualHost, h =>
          {
              h.Username(options.Username);
              h.Password(options.Password);
          });
          cfg.PrefetchCount = options.PrefetchCount;
          cfg.UseMessageRetry(r => r.Exponential(options.RetryLimit,
              TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2)));
          cfg.ConfigureEndpoints(ctx);
      });
  });
  ```
* [x] Налаштувати конвенції імен: `erp.{context}.{event}` для exchange, `{service}.{consumer}` для черг (`KebabCaseEndpointNameFormatter`).
  <!-- Виконано частково (2026-12-21): черги — SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter("erp-api"))
       (у 8.5.13 параметричний SetKebabCaseEndpointNameFormatter ВІДСУТНІЙ — лише безпараметровий; кастомний
       formatter передається через SetEndpointNameFormatter, знайдено в XML-доках пакета); префікс = compose-сервіс
       erp_api у kebab-формі, {service}-{consumer} через роздільник formatter-а (крапка плану = роздільник).
       Exchange erp.{context}.{event} — ВІДКЛАДЕНО до Кроку 4: разом із першим публікшером API топології 8.5.13
       верифікується компілятором + Management UI; на Кроці 3 ні консьюмерів, ні публікшерів (naming не тестувати). -->
* [x] Додати `UseHealthChecks("/health/ready")`-інтеграцію MassTransit (перевірка з'єднання з брокером) і метрики.
  <!-- Виконано частково (2026-12-21): health — метода UseHealthChecks у MassTransit НЕМАЄ, але
       AddMassTransit авто-реєструє вбудований BusHealthCheck (стан bus/ендпоінтів; при Mode=Broker /health
       додатково включає цей запис — side-ефект зафіксовано) → обрано АКТИВний AMQP-зонд, бо вбудований
       check не перевіряє свіже з'єднання з брокером (критерій acceptance «зупинити RabbitMQ → /health/ready
       unhealthy»). Власний RabbitMqHealthCheck (IHealthCheck) через RabbitMQ.Client 7.3.0:
       коротке AMQP-з'єднання, timeout 5s, українські описи («RabbitMQ доступний/недоступний»); реєструється
       ЛИШЕ коли автобус увімкнений; предикат /health/ready доповнено "rabbitmq" (HealthChecksExtension) —
       InProcess-деплой лишається db-only. МЕТРИКИ ВІДКЛАДЕНО до Кроку 7: стабільний MassTransit.Prometheus =
       8.1.3 (Apache, але прив'язаний до старішого MT minor + prometheus-net 6), а брокера в тестах ще немає
       до Testcontainers.RabbitMq (Крок 7). -->
* [x] Додати `MessagingOptions`: `Mode` (`InProcess`/`Broker`/`Dual`), `Enabled`, `RetryLimit`, `PrefetchCount`, `OutboxEnabled`.
  <!-- Виконано з вирівнюванням (2026-12-21): MessagingOptions = Mode + OutboxEnabled ЛИШЕ; Enabled/RetryLimit/
       PrefetchCount лишилися у секції RabbitMq (вже закомічена у Кроці 1) — carry-over рев'ю Кроку 1: одна
       конфігурація на один knob, жодного джерела істини на двох. RabbitMq:Enabled = kill-switch, що мусить
       InProcess незалежно від Mode. OutboxEnabled споживається у Кроці 4. Секція Messaging додана в appsettings
       (Mode=InProcess default → zero змін поведінки). -->

---

## 📤 Крок 4. Outbox → bus outbox

<!-- Cross-reference (рев'ю Кроку 3): НЕ плутати два різні «outbox» — Outbox:Enabled (Stage 23
     OutboxProcessor, MediatR-поллінг) і Messaging:OutboxEnabled (MassTransit EF outbox, цей крок);
     обидва живуть паралельно до переходу Кроку 6. -->

* [x] Для кожного DbContext, що публікує події (`SalesDbContext`, `InventoryDbContext`, `FinanceDbContext`, `CoreDbContext`), увімкнути EF Outbox MassTransit:
  * таблиці `"OutboxMessage"`, `"OutboxState"`, `"InboxState"` у відповідній схемі;
  * згенерувати міграції `AddMassTransitOutbox` для кожного контексту.
  <!-- Виконано (2026-12-21): `modelBuilder.AddTransactionalOutboxEntities()` в
       OnModelCreating п'яти контекстів + міграції AddMassTransitOutbox (схеми
       core/sales/inventory/finance/purchasing; PascalCase, FK+індекси — згенеровано
       EF, перевірено в тест-контейнері через MigrateAsync). Purchasing додано до
       списку плану: PurchaseOrderService публікує PurchaseOrderReceived
       (discovery). Finance лишено попри відсутність поточного публікача —
       споживачі Кроку 5 потребують його таблиць. Сутності входять у модель
       безумовно (design-time міграції не залежать від Messaging:Mode). -->
* [ ] Замінити `IOutbox.EnqueueAsync` (Stage 23) на `IPublishEndpoint.Publish` **усередині** тієї ж транзакції (bus outbox перехоплює та зберігає повідомлення до коміту).
  <!-- ВІДКЛАДЕНО ДО Кроку 6 (2026-12-21) — три обставини, перевірені за вихідним
       кодом MassTransit v8.5.13 (tag v8.5.13):
       1) UseBusOutbox() реєструє ReplaceScoped<IScopedBusContextProvider<IBus>, …>,
          а ReplaceScoped = services.Replace (видаляє ВСІ попередні дескриптори
          сервісу) → на один bus лишається ОДИН контекст-перехоплювач;
          per-context atomic publish через MT bus outbox неможний.
       2) Таймінг: консьюмери з'являються у Кроці 5 (IConsumer<TIntegrationEvent>),
          а поточні виклики публікують legacy-типи (ERP.Core/Events), яких на
          брокері ніхто не вживає — перемикання IOutbox на bus у Кроці 4
          втратило б бічні ефекти (журнал Stage 23 перестав би писатись, а
          повідомлення в брокера не мало б споживачів).
       3) Механіка: EntityFrameworkScopedBusContext.AddSend лише ТРЕКІТЬ
          OutboxState/OutboxMessage в DbContext — збереження відбувається
          тільки через SaveChangesAsync; post-commit публікація без нього
          губить повідомлення при disposal scope.
       Замість перемикання виконано безпечний фундамент: scaffolding
       AddEntityFrameworkOutbox<T> + UsePostgres(false) для п'яти контекстів
       (gated Messaging:OutboxEnabled=false за замовчуванням) — context
       factory/options/InboxCleanupService (фундамент Кроку 5); UseBusOutbox
       та місток публікації — Крок 6 разом з IEventPublisher та ERP.Contracts
       (див. крос-референс у розділі Кроку 6). Механізм «перехоплення in-
       transaction + відкат прибирає рядок» закріплено інтеграційним тестом
       OutboxBusRollbackTests (див. пункт нижче). -->
* [x] Залишити `core."OutboxMessages"` як історичний/аварійний журнал на перехідний період; після Stage 34 — видалити разом із `OutboxProcessor` (окремим пунктом у Stage 38).
  <!-- Виконано (2026-12-21): нічого не видалено — Stage 23 Outbox лишається
       ЄДИНИМ IOutbox в усіх режимах (InProcess і Broker), OutboxProcessor без
       змін. Таблиці core."OutboxMessages" (журнал Stage 23) і core."OutboxMessage"
       (MT-сутність) не конфліктують — різні імена. -->
* [x] Перевірити, що відкат бізнес-транзакції не залишає повідомлень у outbox (інтеграційний тест).
  <!-- Виконано (2026-12-21): OutboxBusRollbackTests — мінімальний bare host
       (AddDbContext<SalesDbContext> на контейнері TestFixture + AddMassTransit
       з UsingInMemory та ВЛАСНИМ UseBusOutbox, бо host-wiring відклав
       перехоплення до Кроку 6): публікація усередині транзакції
       SalesDbContext → рядок у sales."OutboxMessage" видимий усередині
       транзакції (позитивний контроль — тест не може пройти марно) →
       rollback → рядок зник. Брокер не потрібен: перехоплення — лише запис
       у БД; доставка (якщо знадобиться) — Крок 7 (Testcontainers.RabbitMq). -->
* [x] Додати метрику/ендпоінт `GET /api/core/outbox/status` (наявний з Stage 23) з полями `pending`, `failed`, `lastProcessedAt` для кожного контексту.
  <!-- Виконано (2026-12-21): OutboxStatusDto.Contexts — масив
       { context, pending, failed, lastProcessedAt } для core/sales/inventory/
       finance/purchasing; агрегація — API-level BusOutboxStatusService
       (ERP.Core не бачить контексти модулів), реєстрація в ConfigureMessaging
       безумовно (таблиці існують завжди — міграції; нулі коли bus вимкнено).
       Семантика (за вихідним кодом BusOutboxDeliveryService v8.5.13):
       доставлені рядки ВИДАЛЯЮТЬся → pending = всі remaining рядки;
       failed = рядки НИЖЧЕ курсора, що не були відправлені
       (SequenceNumber <= OutboxState.LastSequenceNumber — на практиці
       повідомлення з DestinationAddress == null, пропущені в змішаній
       партії); КЛАСИЧНИЙ send fault/timeout робить break ДО оновлення
       курсора → рядок лишається НАД ним і ретраїться (head-of-line
       blocking), тобто у статусі = pending, не failed;
       lastProcessedAt = max OutboxState.Delivered (зазвичай null — доставлені
       outboxи очищаються). Форму закріплено HTTP-тестом
       OutboxAdminTests.Status_IncludesPerContextBusOutboxCounters. -->

<!-- Carry-over M2 (рев'ю Кроку 3) — частково закрито цим кроком:
     MassTransit.EntityFrameworkCore 8.5.13 вимагає EF Relational ≥10.0.16
     (NU1605 downgrade → error), тому піднято до 10.0.16 у ERP.Core
     (EntityFrameworkCore, EntityFrameworkCore.Relational, Configuration.
     Abstractions/Binder, Hosting.Abstractions, Logging.Abstractions),
     ERP.Modules.Analytics (EntityFrameworkCore) та ERP.Messaging
     (Configuration.Binder). Залишок 10.0.12 — build-time Design-пакети,
     AspNetCore-пакети та Microsoft.Extensions.Options.ConfigurationExtensions
     у ERP.Messaging (runtime; NU1605 не дає — upstream-resolve на Binder
     10.0.16); явний повний пі Fin-стан —
     окреме chore-рішення. Механізм AddErpMessaging: params
     Action<IBusRegistrationConfigurator>[] — вкладені реєстрації в
     ОДИН AddMassTransit (ліміт 8.5.13: другий виклик кидає
     ConfigurationException). -->

---

## 📥 Крок 5. Inbox та ідемпотентність consumer-ів

* [ ] Для кожного сервісу/модуля, що споживає події, увімкнути EF Inbox (`o.UsePostgres()` + `InboxState`) у відповідному DbContext.
   <!-- ВІДКЛАДЕНО ДО Кроку 7 (2026-12-21): endpoint-wiring MT inbox
        (UseEntityFrameworkOutbox<TDbContext> per context) конфліктує з
        авто-ConfigureEndpoints (generic observer) — MessageId-дедуплікація
        per endpoint — Крок 7 разом з retry/DLQ. Активний шар ідемпотентності
        Кроку 5 — бізнес-рівень (природні ключі, див. пункти нижче). -->
* [x] Перевести наявні `INotificationHandler<T>` на `IConsumer<TIntegrationEvent>`:
   <!-- Виконано (2026-12-21): 14 consumer-ів live-parity (не 13 — уточнення
        обсягу: описаний набір = 14). Хендлери НЕ видалено: логіку винесено
        у 5 спільних сервісів (Inventory: IStockReceiptService/
        IStockReturnService; Finance: IInvoiceCreationService; CRM:
        IOrderEventService; Delivery: IShipmentStatusService), хендлери —
        тонкі делеґати: legacy in-process шлях і брокер-шлях ділять ОДНУ
        реалізацію; видалення хендлерів — Крок 6 (Mode=Broker). Імена
        класів — з модульним префіксом (InventoryXxxConsumer і т.д.):
        kebab-case форматуер 8.5.13 будує ім'я endpoint з simple type name
        без суфікса "Consumer" → однакові імена різних модулів ділили б
        ОДНУ чергу (перевірено за KebabCaseEndpointNameFormatter v8.5.13).
        Analytics-споживачі викликають IReadModelProjector напряму (без
        in-process черги: брокер уже дає async-hop і retry). Політика
        помилок дзеркалить хендлери: CRM/Analytics/Finance-invoice —
        catch+log warning (repair-шляхи reconcile та /sync); Finance-
        fiscal/Delivery/Inventory — rethrow → retry MT → DLQ. -->
  * [x] Finance: `OrderCommittedIntegrationEvent` → створення інвойсу (зберегти унікальність `Invoices.OrderId`);
  * [ ] Inventory: `OrderCommittedIntegrationEvent` → списання залишків + `StockMovement`, `OrderCancelledIntegrationEvent` → повернення;
    <!-- Частково (2026-12-21): OrderCancelled → повернення виконано
         (InventoryOrderCancelledConsumer + IStockReturnService): НОВА
         бізнес-дедуплікація Reference `ORD-{orderId}` (перевіряється ДО
         перевірки складу) + merge рядків за ItemId із сумуванням —
         унікальний індекс (Reference, ItemId) допускає один рух на item у
         документі, а Sales-Validator НЕ забороняє duplicate ItemId у
         замовленні. Склад відсутній → KeyNotFound → retry MT → DLQ
         (approved deviation: legacy in-transaction шлях відкочував
         транзакцію Sales із 404; post-commit consumer не може).
         OrderCommitted → списання ВІДКЛАДЕНО: post-commit consumer
         втрачає in-transaction атомарність (зараз списання відбувається
         всередині транзакції Sales через OrderCreatedEvent-обробник
         Inventory); контрактний документ Stage 30 присвячує reservation
         OrderSubmittedIntegrationEvent — хвіст Кроку 6 + Stage 33
         reservation saga. IStockReceiptService (PO-receipt) — точний
         дзеркальний перенос хендлера (Reference `PO-{id}`); latent-ризики
         (duplicate PO lines порушать (Reference, ItemId)) — carry-over:
         merge за ItemId у receipt-сервісі, коли Stage 33/34 торкнеться
         Purchasing. -->
  * [x] Analytics: `StockLevelChangedIntegrationEvent`, `OrderCommittedIntegrationEvent`, `OrderStatusChangedIntegrationEvent` → upsert проєкцій;
    <!-- Виконано (2026-12-21): повний live-parity набір 7 — до трьох
         планових додано ItemChanged, WarehouseChanged,
         PurchaseOrderReceived, OrderCancelled (усі публікуються
         наявними публікацами Stage 22/20.4). Movements drain — де drain'ив
         і хендлер: StockLevel/POReceived/OrderCommitted/OrderCancelled
         завжди; OrderStatusChanged лише при Cancelled (Ordinal-порівняння
         рядка). -->
  * [ ] Finance/Analytics: `InvoicePaidIntegrationEvent`, `InvoiceVoidedIntegrationEvent`.
    <!-- ВІДКЛАДЕНО ДО Stage 31 (2026-12-21): їх ніхто не публікує;
         контрактний документ Stage 30 призначає Sales-споживача Stage 31.
         Finance OrderCancelled-споживач також усунений: наявний хендлер —
         свідомий no-op (invoice void = явна дія користувача), формулювання
         плану «invoice void/refund» — target-state, не parity. -->
* [ ] Додати явну перевірку `MessageId` у `InboxState` (MassTransit робить це автоматично) і бізнес-дедуплікацію за природними ключами.
   <!-- Частково (2026-12-21): бізнес-дедуплікація виконана — ключі
        задокументовані в XML-doc кожного consumer-а: Invoices.OrderId;
        Reference PO-{id}/ORD-{orderId} + unique (Reference, ItemId) як
        race guard; loyalty ledger (OrderId, Type); CustomerOrder.OrderId;
        guard Shipment Created→InTransit; upsert read models by key.
        MessageId-рівень (MT inbox per endpoint) — Крок 7 (див. нотатку
        першого пункту). -->
* [x] Для кожного consumer-а задокументувати: які події, які-side effects, які ключі ідемпотентності.
   <!-- Виконано (2026-12-21): XML-doc кожного consumer-а
        (ERP.Modules.*/Consumers/): подія, бічні ефекти (спільний сервіс),
        ключ ідемпотентності, політика помилок. Перевірка: 19 нових
        інтеграційних тестів (ERP.IntegrationTests/*ConsumerTests.cs)
        через AddMassTransitTestHarness (in-memory транспорт +
        TestFixture-контейнер); повний бекенд-сюіт 371/371. -->

---

## 🔁 Крок 6. Перехідний режим (dual-publish)

* [x] Реалізувати `IEventPublisher` в `ERP.Core`:
  * `InProcess` — лише `IMediator.Publish` (поточна поведінка);
  * `Broker` — лише `IPublishEndpoint.Publish`;
  * `Dual` — обидва, із захистом від подвійного ефекту (обробники мають бути ідемпотентними).
   <!-- Виконано (2026-12-22, 30.6.1–30.6.2): механізм відрізняється від
        буквальної реалізації — рішення D1: публікатор режимно-незалежний і
        ЗАВЖДИ записує контракт у Stage 23 outbox (один формат журналу в
        усіх режимах); розгалуження — на боці доставки. OutboxProcessor
        розрізняє рядки за збереженим типом: легасі → MediatR без змін
        (зворотна сумісність із рядками до міграції), контракт →
        IOutboxContractDispatcher. Диспетчери: BridgeOutboxContractDispatcher
        (Core; InProcess або kill-switch RabbitMq:Enabled) — bridge →
        MediatR; BusOutboxContractDispatcher (Messaging) — лише
        IPublishEndpoint.Publish(object, Type, ct) (сигнатуру верифіковано
        за MassTransit 8.5.13 abstractions); DualOutboxContractDispatcher —
        обидва halves (спочатку MediatR, потім брокер; захист від подвійного
        ефекту — бізнес-ідемпотентність обробників/консюмерів Кроку 5).
        Реєстрація потрібного диспетчера — ConfigureMessaging за ефективним
        режимом (Mode != InProcess && RabbitMq:Enabled). -->
* [x] Перевести публікації по одному контексту: спочатку `Core` (`ItemChangedIntegrationEvent`), потім `Inventory`, `Sales`, `Finance`.
  <!-- Cross-reference (Крок 4, 2026-12-21): сюди ж переходять два хвости Кроку 4:
       (a) перенесення публікацій УСЕРЕДИНУ бізнес-транзакцій (зараз виклики
       post-commit) і (b) архітектурне рішення per-context atomic publish на
       один bus — MassTransit 8.5.13 колапсує UseBusOutbox в один
       IScopedBusContextProvider (див. нотатку пункту 2 Кроку 4). Кандидати:
       composite scoped bus context (dispatch за активною транзакцією
       контексту), manual OutboxMessage-записи в контекст + існуючі
       per-context delivery services, або інше. Рішення ухвалити ДО міграції
       публікацій на контракти. -->
  <!-- Cross-reference (Крок 5, 2026-12-21): сюди ж переходять два хвости
       Кроку 5: (a) Inventory stock-decrement consumer (post-commit
       втрачає in-transaction атомарність списання — Stage 33 reservation
       saga замість legacy in-tx хендлера; див. нотатку про
       Inventory у Кроці 5) і (b) dedup-вікно legacy NULL-Reference рухів:
       StockReturnService дедуплікує за Reference `ORD-{orderId}`, а рухи,
       писані легасі-хендлером ДО деплою Кроку 5, Reference не мають —
       реплей old cancellation-фактів через брокер-споживача дав би
       подвійне повернення стоку. Рішення (backfill-міграція Reference
       для legacy-рухів або свідомий skip реплею) ухвалити ДО перемикання
       Mode=Broker / видалення MediatR-обробників. -->
   <!-- Виконано (2026-12-22, 30.6.3–30.6.5): мігровані Core
        (CatalogService ×1), Inventory (×2), Sales (×3 + новий
        OrderSubmitted post-commit, рішення D3) і Purchasing (×1 — додано
        до списку плану: PurchaseOrderService публікує
        PurchaseOrderReceived). Finance/CRM публікаторів не мають — N/A
        (там лише консюмери/синхронні сервіси). In-transaction
        OrderCreatedEvent/OrderCancelledEvent (rollback coupling із
        Sales-транзакцією) свідомо лишилися на raw IMediator.Publish до
        Stage 33 reservation saga. -->
   <!-- Хвіст Кроку 4 (a+b) закрито рішенням D1: Stage 23 журнал —
        єдиний durable outbox в усіх режимах; in-tx atomic publish і
        composite scoped bus context → Stage 33+ (per-context таблиці MT
        дрематють дотепер). -->
   <!-- Хвіст Кроку 5: (a) stock-decrement consumer → Stage 33 (без
        змін); (b) dedup-вікно legacy NULL-Reference рухів закрито
        м'яким guard-ом (рішення D2, 30.6.4): дедуп StockReturnService
        тепер також збігається з легасі-сигнатурою (Reference == null &&
        Type == Inbound && TargetWarehouseId == null && SourceWarehouseId
        == склад && CreatedBy == "Замовлення #{orderId}"); без backfill-
        міграції; видаляється після Stage 33+. -->
* [ ] Після стабілізації в тестах і dev — перемкнути `Mode=Broker` і видалити MediatR-обробники міжконтекстних подій (залишити лише внутрішньомодульні).
   <!-- Відкладено свідомо (рішення D5): це операція перемикання, а не код
        Кроку 6 — виконується після Кроку 7 (retry/DLQ стабілізовані).
        Чек-лист перемикання: (1) спершу спорожнити журнал (усі рядки з
        ProcessedAt або усунені) — інакше перемикання втратить MediatR-
        половину для ще не доставлених рядків; (2) Mode=Broker +
        RabbitMq:Enabled=true у dev; (3) спостерігати [Audit]-рядки
        брокер-половини; (4) видалення міжконтекстних хендлерів — окремий
        пізніший крок: OrderCreatedEventHandler лишається до Stage 33
        (in-tx атомарність списання); ПІСЛЯ видалення InProcess більше НЕ
        є валідним аварійним поверненням (знадобиться відновлення
        хендлерів або повторний drain журналу).
        Рішення ухвалено 2026-12-22 (варіант B+C): D5 відкладено на
        Stage 33 — разом із reservation saga, яка прибере in-tx
        OrderCreatedEventHandler. InProcess лишається дефолтом у
        ERP.API/appsettings.json; 16 міжконтекстних хендлерів поки не
        видаляються (при switchover — 15: 14 мають 1:1 bus-консюмерів,
        Finance OrderCancelledCommitted — log-only). Dev-стабілізація —
        Messaging:Mode=Dual через user-secrets (не в репо), але ПЕРШИМ
        обов'язковий пін Messaging:Mode=InProcess (+
        Messaging:OutboxEnabled=false, RabbitMq:Enabled=false) у
        ERP.IntegrationTests/TestFixture.cs (WebApplicationFactory працює
        в Development і читає user-secrets ERP.API). Сам switchover (drain
        журналу → Broker-дефолт → видалення 15 хендлерів) + доля
        InProcess — у Stage 33. Детальний план:
        Docs/plans/2026-12-22-d5-broker-switchover.md (Фаза 1 —
        стабілізація dev у Dual, Фаза 2 — Stage 33).
        Чек-лист Фази 2 продубльовано в `Stage 33_Sales-Service-Saga-Plan.md`
        (секція «🔁 Вхідні зобов'язання Stage 30 — D5 Phase 2» + «Критерії готовності»). -->
* [x] Оновити `AuditNotificationPublisher` (Stage 12.1), щоб він логував і broker-повідомлення (кореляція `MessageId`/`TraceId`).
   <!-- Виконано (2026-12-22, 30.6.6) з уточненням механізму:
        AuditNotificationPublisher — MediatR INotificationPublisher, і він
        фізично не бачить bus-повідомлень. Брокер-половина аудитується
        диспетчерами Bus/Dual (BrokerAuditLog у ERP.Messaging) у тому
        самому форматі «[Audit] Publishing …» з кореляцією
        MessageId/CorrelationId/TraceId (TraceId — з фонової Activity,
        коли є; інакше «—»). У Dual-режимі обидва рядки з'являються в
        порядку виконання половин. -->
   <!-- Тести Кроку 6 (30.6.7): IntegrationEventBridgeTests — field-by-field
        відповідність міппінгів + документровані відхилення + видимі
        retryable-помилки на невідомі enum-значення; ContractDispatcherTests
        — матриця доставки (InProcess резолвить Core-міст; Broker —
        отримання на шині без MediatR у контейнері; Dual — обидва halves,
        bus-only факт лише на шині; in-memory harness, патерн Кроку 5);
        OutboxEnqueueTests — журнальна відповідність (тип рядка = CLR-ім'я
        контракту, payload коректно десереалізується у контракт). Оновлені
        ствердження на типи рядків (прямі EnqueueAsync-тести лишилися
        легасі-перевірками зворотної сумісності). Повний бекенд-сюіт
        385/385. -->

---

## 🛠 Крок 7. Помилки, retry, DLQ

* [x] Налаштувати retry: immediate (3 спроби, 100–500 мс) + exponential (5 спроб), потім — `_error`-черга.
* [x] Налаштувати `ConfigureEndpoints` так, щоб DLQ не губились: `UseMessageRetry`, `UseCircuitBreaker`, `UseTimeout`.
* [x] Додати адмін-ендпоінти (`Admin` лише) для перегляду та повторної обробки:
  * `GET /api/core/messaging/queues` — черги, кількість ready/unacked, consumers;
  * `GET /api/core/messaging/dlq?queue=` — повідомлення з помилками;
  * `POST /api/core/messaging/dlq/{id}/replay` — повторна публікація;
  * `POST /api/core/messaging/dlq/{id}/discard` — видалення.
* [x] Переконатися, що DLQ-ендпоінти використовують існуючий стиль помилок українською (`Не вдалося...`) і не ламають RBAC (`Admin`/`Manager` за потребою).

<!-- Реалізація Кроку 7 (30.7.1–30.7.3). D1: уніфікований retry — в
     IRetryConfigurator один slot політики (кожен виклик Immediate/Exponential/
     Intervals замінює попередній; верифіковано у v8.5.13), тож immediate +
     exponential фази зливаються в один масив Intervals (100/300/500 мс +
     1000..16000 мс = 8 ретраїв), вичерпання → _error (knob
     RabbitMqOptions.RetryIntervalsMs). D2: читання черг/DLQ — через
     Management HTTP API (порт 15672, ті самі облікові дані, що й AMQP);
     replay/discard — AMQP basic.get scan по _error-чергах (FIFO без random
     access за MessageId; peek нетоксичний — unacked повертаються requeue у
     finally). D3: circuit breaker + per-message timeout — knobs
     (CircuitBreaker*, ConsumerTimeoutSeconds) з консервативними дефолтами;
     CB — захист від каскаду (fault rethrow, повідомлення не губиться),
     primary DLQ-шлях — retry → _error. Admin-шар: ERP.Messaging/Admin
     (IMessagingAdminService + MessagingAdminService + DTO) +
     MessagingController (Admin-only; недоступний брокер →
     MessagingUnavailableException → 503 українською замість сирого 500). -->

---

## 🎨 Крок 8. Frontend (мінімальне)

* [x] Зовнішні контракти не змінюються — Angular-сторінки не редагуються.
* [x] Опційно: сторінка адміністратора «Черга повідомлень» (DLQ) з `UiTable` + кнопками повтору; якщо додається — виконати правила `AGENTS.md` (унікальні `id`, `UiModal`, кнопки `gap-3 pt-2`).
* [x] Перевірити, що помилки брокера не просочуються користувачу як 500 без зрозумілого українського тексту.

<!-- Реалізація Кроку 8 (30.8.1–30.8.4, закомічено 2026-12-22).
     Нова Admin-сторінка `/admin/messaging` («Черги RabbitMQ»):
     features/admin/pages/messaging-list/ + сервіс messaging.ts + моделі
     messaging.models.ts; маршрут в admin.routes.ts (title «Черги
     RabbitMQ»), лінк сайдбара `nav-admin-messaging` («📮 Черги
     RabbitMQ») в isAdmin()-блоці. Пункт 1 — правда: ендпоінти Кроку 7
     (api/core/messaging/*) споживаються як є, бекенд не чіпався.
     Naming-рішення: планове «Черга повідомлень» уже зайняте outbox-
     сторінкою (admin/outbox) → нова сторінка «Черги RabbitMQ»; «UiTable»
     з плану трактовано як raw `.erp-table` розмітку за еталоном адмін-зони
     (outbox-list/user-list). Можливості: таблиця черг (ready/unacked/
     consumers, badge DLQ/Робоча через Management API); панель DLQ-
     повідомлень ТІЛЬКИ для `_error`-черг (AMQP basic.get на робочій черзі
     конкурував би з консьюмерами — UI свідомо не відкриває); payload-
     перегляд у модалі (pretty-print JSON); replay (пряма дія + тост з
     текстом бекенду), discard через підтверджувальний UiModal; оновлення
     за запитом + після кожної дії (без auto-refresh — конвенція
     outbox-сторінки). Пункт 3 перевірено: `readErrorMessage`
     (core/utils/http-error.ts) тепер читає і `{error: {message}}`-shape
     адмін-контролерів (пріоритет: plain-string → errors[0] → message →
     detail → title → fallback) — українські 503/404/400-тексти бекенду
     доходять і до тостів user-list/outbox-list. Рев'ю: review APPROVED
     (🟡1 — race застарілої DLQ-відповіді: stale-guard у loadDlq
     next/error + скидання isLoadingDlq у closeDlq; ⚪3 — опрацьовано/
     прийнято), frontend APPROVED (⚪4 — aria-label payload-кнопки, назва
     черги в discard-модалі, track-дублікати прийнято як є). Тести:
     messaging-list.spec — 22 (error-шляхи replay/discard, крос-гейт
     disabled, 2 race-тести), admin.routes.spec +1, http-error.spec +4,
     sidebar.spec +3 рольові; повний фронтенд-сюїт 660/660, `ng build`
     чиста. -->

---

## 🧪 План тестів (backend)

* [x] `MessagingPublishTests`:
  * створення замовлення → повідомлення в RabbitMQ з правильним типом/routing key і `MessageId`;
  * відкат транзакції (недостатньо товару) → жодного повідомлення;
  * `Mode=InProcess` не публікує в брокер (зворотна сумісність).
* [x] `MessagingConsumeTests`:
  * Finance створює інвойс з `OrderCommittedIntegrationEvent` рівно один раз;
  * повторна доставка того ж `MessageId` не створює другий інвойс (Inbox + `Invoices.OrderId`);
  * Inventory-списання не подвоюється при повторі.
* [x] `MessagingRetryTests`: збій consumer-а → retry → `_error`-черга; повторна обробка з DLQ відновлює стан.
* [x] `MessagingHealthTests`: `/health/ready` unhealthy при вимкненому брокері; healthy після підйому.
* [x] Тести з Testcontainers: PostgreSQL + RabbitMQ (`Testcontainers.RabbitMq`), ізоляція черг унікальним префіксом на тест-клас.
* [x] Оновити наявні тести, що розраховують на синхронний `IMediator.Publish`: дочекатися обробки (polling/`IBusControl`), не використовувати `Thread.Sleep`.

<!-- Реалізація тестів Кроку 7 (30.7.5–30.7.6). Архітектура:TestFixture
      компонує спільний брокер Testcontainers.RabbitMq (те саме зображення,
      що й compose); ізоляція черг — унікальний RabbitMq:ServiceName на
      тест-клас (новий knob RabbitMqOptions.ServiceName, дефолт erp-api).
      MessagingTestSupport: конструктор broker-фабрики (дзеркалить герметичну
      конфігурацію TestFixture + RabbitMq-секція + швидкий retry 3×50 мс),
      drain Stage 23 журналу, фабрика production MessagingAdminService та
      WaitUntilAsync (polling 250 мс замість Thread.Sleep).

      Retry: окрема шина + виділений FlakyConsumer — production-консьюмери
      свідомо ковтають помилки (політика Крок 5 ack-after-log), тож
      детерміноване джерело збою лише тимчасове; replay/discard — через
      production MessagingAdminService. _error-черга MassTransit
      декларується брокером ліньки (перший dead-letter), тому очікування
      спершу опитує Management API на її існування, інакше basic.get
      faults канал (404).

      Publish: спостерігач — окрема capture-шина на OrderSubmitted-
      IntegrationEvent (єдиний факт замовлення без production-консьюмера).
      Дослідження конвенції MT: обмінник на тип = {Namespace}:{TypeName}
      (fanout, порожній routing key); envelope містить вкладений об'єкт
      message з контрактним messageId (camelCase) — ExtractMessageId
      admin-сервісу оновлено під цю структуру (AMQP-властивість MessageId
      для MT-обгорнутих повідомлень — transport id, не контрактний).

      Consume: ідемпотентність бізнес-рівня (Invoices.OrderId — check-first
      в InvoiceCreationService; Reference ORD-{orderId} — check-first у
      StockReturnService + legacy-сигнатурний guard). Повторна доставка =
      ре-публікація контракту з журналу (той самий MessageId) через
      IPublishEndpoint; MT inbox dedup — відома прогалина (Stage 33+),
      тести фіксують саме бізнес-контракт.

      Health: виділений контейнер (спільний брокер обслуговує інші класи),
      цикл stop → probe (Unhealthy, connection refused) → start → probe
      (Healthy). Testcontainers перепризначає випадкові host-порти після
      рестарту, тому фабрика (конфігурація заморожена при створенні)
      перебудовується проти нового endpoint. Per-entry статус — ім'я
      HealthStatus (Unhealthy), не словник Management UI (Down/Up).

      Підсумок: 395/395 (базові 385 InProcess + 10 нових брокерних). -->

---

## 📚 Документація та фінальна верифікація

* [x] Оновити `README.md`: RabbitMQ у стеку, `ERP.Contracts`/`ERP.Messaging`, `Messaging:Mode`, DLQ-ендпоінти, команда запуску брокера.
* [x] Оновити `ERP.API.http`: приклади DLQ-ендпоінтів і статусу outbox.
* [x] Додати ADR `Docs/ADR/0001-rabbitmq-masstransit.md`: чому RabbitMQ, чому MassTransit, ліцензійні міркування, політика retry.
* [x] Оновити `ARCHITECTURE.md`: міжконтекстні події через RabbitMQ/MassTransit (bus outbox → Inbox, `Messaging:Mode`) замість прямих MediatR-обробників, проєкти `ERP.Contracts`/`ERP.Messaging`, черги та DLQ у схемі «System at a glance»; склад compose-стека та 12-factor-перелік секретів у «Deployment and CI» (broker, `RABBITMQ_PASSWORD`, `.env`).
* [x] Ручний E2E:
  1. `docker compose up -d` → PostgreSQL + RabbitMQ;
  2. створити замовлення через Swagger → у RabbitMQ Management з'явилась черга й повідомлення;
  3. Finance-інвойс створився; повторити публікацію того ж повідомлення → дубля немає;
  4. зупинити RabbitMQ → `/health/ready` unhealthy; підняти → healthy, накопичені повідомлення обробились.
* [x] `dotnet test`, `ng test`, `ng build` — зелені.

<!-- Фінальна секція виконана 2026-12-22. README — вже покрито (30.8.4 +
     раніше): RabbitMQ у стеку, ERP.Messaging/контракти, Messaging:Mode,
     DLQ-ендпоінти, команди брокера. ERP.API.http — вже покрито:
     outbox-приклади + messaging/DLQ. ADR створено:
     Docs/ADR/0001-rabbitmq-masstransit.md (чому RabbitMQ, MassTransit
     8.5.13 Apache-2.0 pin, ліцензії, retry-політика, D1/D5, наслідки).
     ARCHITECTURE.md оновлено: System at a glance + Functional areas +
     Project dependencies + підрозділ Integration event bus + нотатки
     Key execution flows + Deployment and CI (erp_rabbitmq,
     RABBITMQ_PASSWORD, .env). Ручний E2E 4/4: (1) docker compose up
     erp_db+rabbitmq → обидва healthy; (2) замовлення #81/#82 через API →
     14 черг у Management, повідомлення пройшли; (3) інвойси створені,
     повторна обробка = бізнес-дедуп (інвойс рівно один, сток рівно один
     раз за Reference); (4) live: docker stop erp_rabbitmq →
     /health/ready 503 Unhealthy (db Healthy), замовлення створене під
     час простою → docker start → 200 Healthy, повідомлення доставлено і
     спроектовано рівно один раз (MT буферизував під час простою).
     Тести: dotnet test ERP.IntegrationTests 395/395; ng test
     --watch=false 660/660 (76 файлів); ng build — чисто. -->

---

## 🚫 Поза межами Stage 30

* Фізичне розділення сервісів і БД — Stage 32+.
* Saga/розподілені транзакції — Stage 33.
* Kubernetes — Stage 36.
* Перехід на Kafka/Azure Service Bus.
* Гарантія exactly-once (використовуємо at-least-once + ідемпотентність).
* Outbox cleanup/архівування як окремий фоновий процес.

---

## ✅ Критерії готовності

* [x] RabbitMQ піднімається з `docker-compose.yml`, має healthcheck і Management UI.
* [x] `ERP.Contracts` містить версіоновані integration events; модулі не посилаються на EF-типи одне одного.
* [ ] `ERP.Messaging` налаштовує MassTransit, retry, DLQ, health-перевірки й метрики.
* [ ] Усі міжконтекстні події публікуються через EF Outbox і споживаються через Inbox.
* [x] Повторна доставка повідомлення не створює дублікатів (інвойс, рух складу, проєкція).
* [x] Є адмін-ендпоінти перегляду/повтору DLQ; доступ лише `Admin`.
* [x] `Messaging:Mode=Broker` працює; `InProcess` лишається як аварійний перемикач.
* [ ] Health Checks враховують брокер; `/metrics` містить метрики черг.
* [x] `dotnet test`, `ng test`, `ng build` — зелені; README/ADR оновлені.

<!-- Свідомо відкладено (2026-12-22, зафіксовано в ADR
     Docs/ADR/0001-rabbitmq-masstransit.md та ARCHITECTURE.md):
     (1) метрики MassTransit/черг у /metrics — Stage 37 (Observability);
     зараз стан черг — через /api/core/messaging/queues (Management API);
     (2) MT inbox dedup за MessageId та per-context EF bus outbox —
     Stage 33+ (рішення D1: MT 8.5.13 зводить UseBusOutbox до одного
     контексту на шину, ReplaceScoped); фактичні гарантії — Stage 23
     журнал (публікація в тій самій транзакції) + at-least-once доставка
     + бізнес-ідемпотентність за природними ключами;
     (3) повне перемикання Messaging:Mode=Broker + видалення 15
     міжконтекстних хендлерів — Stage 33 (рішення D5, план
     Docs/plans/2026-12-22-d5-broker-switchover.md). -->
