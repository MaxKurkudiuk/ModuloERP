# Session state

## Current work: Stage 32 — API Gateway & Inventory-сервіс (гілка `features/stage-32_Api-Gateway-Inventory-Extraction` від master `04d314a`, Stage 31 змерджено PR #21)
Крок 1 «`ERP.Gateway` (YARP)» та Крок 2 «`ERP.Services.Inventory`» закомічено 2026-12-30 (32.1.1–32.2.7); Крок 3 «окремий БД `erp_inventory`» реалізовано та закомічено 2026-12-30 (32.3.1–32.3.4, HEAD `5b89bc7`); Крок 4 «Події та інтеграційні межі» реалізовано та закомічено 2026-12-31 (32.4.1 + follow-ups `8cc4085`, `c19ad87`); Крок 5 «Перемикання трафіку (cutover)» реалізовано та закомічено 2026-12-31 (32.5.1–32.5.5, HEAD `ee14612`). Stage-final docs-блок і ручний E2E-чекліст виконано 2026-12-31 — зміни **не закомічено** — очікують схвалення користувача (коміт 32.6.x). **Stage 32 технічно завершено** (Крок 1–5 + фінальна верифікація); після коміта — мердж у master (PR) і закриття стадії.

### Stage final — docs-блок + ручний E2E (2026-12-31; uncommitted, готово до коміту 32.6.x)

- Docs-блок (docs-keeper + батьківська сесія): ADR `0005-yarp-gateway.md` (чому YARP, таблиця маршрутів з Order-значеннями, JWT/default claim mapping + downstream re-validation, rate-limit/CORS/correlation/forwarded headers + SNAT best-effort limitation, 502 Ukrainian ProblemDetails, rollback-прапорець, порти, implementation notes) і `0006-inventory-extraction.md` (чому Inventory перший — спільний DI-point `AddInventoryModule`; межі сервісу; `erp_inventory` + перенесення pg_dump FK-порядок/setval/freeze до Stage 33/38; `StockReadService`/`HttpCatalogReader`; bus-outbox + flush `BusEventPublisher`; консьюмери без stock-ефекту на `OrderCommitted`; parity-gate + прийняті артефакти; критерії відкату); `ARCHITECTURE.md` — схема «System at a glance» з gateway + сервісом, Stage 32-секція, Deployment/CI port-layout, Observability (jobs + reconciliation-скрипт), constraint 5101; `Docs/Architecture/Context-Map.md` — статус Кроку 5, Related + 0005/0006, нотатка gateway/rollback/parity-gate; README.md/README.ua.md — синхронна компактна схема «Request flow (Stage 32)»; `ERP.API/ERP.API.http` — хедер gateway (`5001`/`7001` host dev, `5010` compose) + `@InventoryHostAddress`, секція «Inventory service via the gateway (Stage 32)» (warehouses CRUD, adjust/transfer, `/api/v1` + correlation, прямі запити сервісу, health обох хостів), застарілі коментарі «from the read models» для stocks/movements уточнено; чекбокси плану 185–197 — усі `[x]` з нотатками.
- Ручний E2E — скриптований прогон на живому compose-стеку через `http://localhost:5010` (PowerShell 5.1), **17/17 green, exit 0**: логін через gateway; склад create/update + adjust +5/−3 + transfer + журнал рухів + export csv/xlsx; замовлення → Outbound `ORDER-{id}` (сток −1), overstock → 409 без зміни стоку, скасування → Inbound `ORD-{id}` (сток повернуто); PO receive → рівно один Inbound `PO-{id}` через шинного консьюмера (async, poll до появи) + repost без дублю; rollback-прапорець — ті самі 12 складів через моноліт + відновлення; `dotnet test` — architecture 101/101, gateway 50/50, integration 500/500; `ng test` — Vitest 660/660 (76 файлів); `ng build` — green.
- Ревʼю: Крок 5 — `review` APPROVED, `security` SECURE, `devops` NEEDS_FIXES → всі findings закрито, `frontend` APPROVED; фінальний docs-блок — docs-only, доменні ревʼю не потребує.
- Carry-over (задокументовано, не блокує мердж): `postgres_exporter` скрапить лише `modulo_erp_db` (не `erp_inventory`); прямий шлях `:5010` без nginx — anonymous rate-limit best-effort (SNAT у довірений діапазон); конфликт порту `5101` compose/host-dev; TLS/HSTS — Stage 35; прибрати legacy-схему `modulo_erp_db.inventory` + дубль-контролери `ERP.API` — Stage 33/38.
- Наступний крок: схвалення на коміт 32.6.x (docs-only: ADR 0005/0006, ARCHITECTURE/Context-Map, README×2, `ERP.API.http`, план, STATE), далі мердж гілки у master (PR) — Stage 32 закрито.

### Крок 5 — Перемикання трафіку (cutover) (2026-12-31; committed 32.5.1–32.5.5)

- Cutover-компоновка (compose): публічний вхід — `erp_gateway` на `127.0.0.1:5010` (порт, що до cutover належав `erp_api`); `erp_api` — лише internal; `erp_inventory` опубліковано на `127.0.0.1:5101` для прямого зондування; nginx `erp_frontend` (:4300) проксує `/api/` на `erp_gateway`. Host dev без змін (моноліт 5100, inventory 5101, gateway 7001/5001). **CONFLICT:** host-dev `dotnet run --project ERP.Services.Inventory` також біндиться на `5101` — compose-контейнер і host-запуск не можуть працювати одночасно (задокументовано в README×2 та AGENTS.md).
- Forwarded headers: gateway довіряє `X-Forwarded-For/Proto` лише коли `ForwardedHeaders:Enabled=true` з явним allowlist `KnownProxies`/`KnownNetworks` (compose: Docker-мережа `172.16.0.0/12`) і `ForwardLimit=1` — споживається лише запис, який додав вхідний nginx, тож спуфований клієнтський заголовок не зсуває партицію anonymous rate-limit; fail-fast на старті, якщо Enabled без allowlist. Host dev лишає `Enabled=false` — middleware не підключається взагалі (клієнтські forwarded-заголовки ігноруються end-to-end). **Відома обмеженість (security review Medium, carry-over):** на прямому опублікованому шляху `127.0.0.1:5010` (без nginx) Docker port-publishing SNAT-ить піра у довірений діапазон, тому партиціювання anonymous rate-limit там — best-effort; захищений шлях — nginx (:4300).
- Rollback-прапорець `Gateway:Routes:inventory:Enabled` (compose-енв `GATEWAY_INVENTORY_ENABLED` — env не reloadable, застосовується після перестворення контейнера; host dev — live reload `appsettings.json`). E2E перевірено: `false` → Inventory-шляхи обслуговує моноліт на тих самих даних `erp_inventory` (помітна лише різниця Location-заголовка: `/api/v1/Warehouses/{id}` у моноліту проти `/api/Warehouses/{id}` у сервісу).
- Моніторинг: усі prometheus-job-и `erp_api`/`erp_gateway`/`erp_inventory`/`erp_rabbitmq`/`postgres` — up; плагін `rabbitmq_prometheus` увімкнено новим wrapper-образом `docker/rabbitmq/Dockerfile` (метрики на внутрішньому порту 15692); новий тимчасовий reconciliation-job `scripts/reconcile-inventory-cutover.ps1` — паритет стоків `erp_inventory` проти Analytics `StockLevelReadModels` (пари з активністю запасів у межах вікна `-LagSeconds` — очікуване відставання проєкції, «визрілі» — дрейф), legacy-freeze `modulo_erp_db.inventory` після `-CutoverAt`, outbox lag сервісу, глибина черг/DLQ RabbitMQ через Management API; exit 0/1 для алертингу; файл мусить лишитись з UTF-8 BOM (Windows PowerShell 5.1).
- Паритетний набір (тести): новий `InventoryServiceParityTests` (11 facts) + `CatalogApiStubServer` (стаб `api/v1/items` із реальними рядками `core."Items"`) — повний паритет warehouses/stocks/movements/export/adjust/transfer між обома хостами, включно з українськими текстами помилок. Прийняті артефакти (не розбіжності): префікс Location-заголовка (`/api/v1/Warehouses/` проти `/api/Warehouses/`); insufficient stock на adjust/transfer = 400 `InvalidOperationException` на **обох** хостах (409 `InsufficientStockException` — це шлях Sales, а не сервісних ендпоінтів); volatile `traceId`/`instance` у `ValidationProblemDetails`.
- Верифікація: `ERP.Gateway.Tests` 50/50 (нові: fail-fast без allowlist + санітизація спуфу на enabled-шляху); `ERP.ArchitectureTests` 101/101; `ERP.IntegrationTests` 500/500 (Docker up). E2E на живому compose-стеку: логін/маршрутизація через `:5010` і `:4300`, rollback-прапорець, створення замовлення → Outbound-рух у `erp_inventory` (reference `ORDER-{id}`, сток 48→47) і скасування → Inbound-рух (reference `ORD-{id}`, сток повернуто); reconciliation-скрипт — OK.
- Наступний крок: (1) схвалення на коміт 32.5.x (cutover-інфра + forwarded headers + тести + скрипт + документи); (2) stage-final docs-блок (README×2 архітектурна схема, `ERP.API.http`, ADR 0005+0006, `ARCHITECTURE.md` + `Docs/Architecture/Context-Map.md`); (3) ручний E2E-чекліст Кроку 5 (план, «Ручний E2E» — ручний PO/UI-прохід). Carry-over: `postgres_exporter` досі скрапить лише `modulo_erp_db` (не `erp_inventory`); best-effort nota про rate-limit на прямому `:5010`; конфликт порту `5101` compose/host-dev.

### Крок 4 — Події та інтеграційні межі (2026-12-31; committed 32.4.1)

- Production-код НЕ змінювався (крок «без зміни бізнес-семантики») — верифіковано по коду: (a) консьюмери модуля реєструються обома хостами з різними префіксами черг (`RabbitMq:ServiceName`: `erp-api` проти `erp-inventory`), обидва пишуть у `erp_inventory`, natural-key ідемпотентність (`ORD-`/`PO-` + унікальний індекс `(Reference, ItemId)`) робить другу обробку того самого event no-op; (b) каскад фактів закритий ще Stage 31 Крок 3 — receipt-факти публікує `StockReceiptService` після commit, return-факти публікує КОЖЕН виклик (`InventoryOrderCancelledConsumer` + `OrderCancelledCommittedEventHandler` → спільний `OrderStockFactsPublisher.PublishCancellationFactsAsync`), свідомо не всередині `StockReturnService` (ним ділить legacy in-tx `OrderCancelledEventHandler`; рішення D1 — in-tx публікації заборонені, rollback лишив би фантомні факти), in-tx списання `OrderCreatedEventHandler` — факти через post-commit каскад `OrderCommitted`; `InventoryOrderCommittedConsumer` публікує ЛИШЕ факти Analytics і не зачіпає `Stocks`/`StockMovements` — подвійного списання немає; (c) `InsufficientStockException`: 409-шлях моноліту не змінено (title "Insufficient stock."), middleware сервісу мапить той самий виняток паритетно; (d) MessageId-рівневий inbox не підключено ані в сервісі, ані в моноліті (рішення Stage 30 — Stage 33+), `UsePostgres(false)` залишено як є.
- Єдина production-правка: застарілий XML-коментар контракту `StockLevelChangedIntegrationEvent` («Consumers: Analytics, Purchasing» → споживач — лише Analytics; Purchasing читає live-залишки через `IInventoryReader`) — comment-only, жоден шлях виконання не зачіпається (impact-аналіз GitNexus: риск CRITICAL через широту використання контракту, але дельта — коментар).
- Тести (test-writer, +4 facts): `InventoryServiceOutboxFlushTests` — `PostReceipt_ThroughServiceGraph_PersistsLevelAndMovementFacts`, `CancelOrderFacts_ThroughServiceGraph_PersistLevelAndMovement`, `CancelOrderFacts_Redelivery_DoesNotDuplicateStockOrMovements` (service graph = `AddInventoryModule()` + production `BusEventPublisher` + EF bus-outbox на спільному контейнері); `InventoryServiceHostSmokeTests` — `ConsumerQueues_AreDeclaredOnTheBroker_AfterHostStart` (імена черг виводяться через `KebabCaseEndpointNameFormatter.Consumer<TConsumer>()` — той самий виклик, що робить `ConfigureEndpoints`; `QueueName(Type)` у MassTransit 8.5.13 не існує).
- Документація: `Docs/Architecture/Context-Map.md` оновлено (два хости Inventory, `erp_inventory`, власний bus-outbox сервісу замість core-журналу, ідемпотентність консьюмерів після cutover, inbox-defer); `Docs/Architecture/Api-Route-Ownership.md` оновлено (Inventory-маршрути обслуговують обидва хости, gateway cutover — Крок 5, rollback-прапорець; footnote ¹ — сервіс має власний `StockReadService`, а не шлях через Analytics).
- Верифікація: `dotnet build` — 0 errors (3 warnings — наявні); `ERP.ArchitectureTests` 101/101; `ERP.Gateway.Tests` 48/48; `ERP.IntegrationTests` 489/489 (485 база + 4 нові; Docker up).
- Рев'ю: `review` APPROVED (🔴0/🟠0/🟡0/⚪1) + `architect` APPROVED (🔴0/🟠0/🟡0/⚪1; усі 5 верифікаційних висновків Кроку 4 підтверджені по коду з file:line — dual consumption безпечна через ORD-/PO- guards + унікальний частковий індекс `(Reference, ItemId)` + атомарність сток+рух в одному `SaveChanges`; каскад фактів повний по 5 шляхах зміни стоку; `InventoryOrderCommittedConsumer` read-only; 409-паритет; inbox-defer). Обидва ⚪-Low виправлені в тестовому коді: (1) review — queue-тест зберігає знімок останнього УСПІШНОГО poll замість `Clear()` перед try (transient-збій Management API не стирає доказ); (2) architect — non-success статус Management API (401/404) фейлиться одразу з текстом статусу замість 10-секундного ретраю як «warming up». Перевірка після фіксів: `InventoryServiceHostSmokeTests` 7/7 (два прогони), решта верифікації без змін.
- Наступний крок: схвалення на коміт 32.4.x (production-comment + тести + документи; дроблення за потреби), далі Крок 5 — cutover (паритетний набір, gateway-трафік, моніторинг).

### Крок 3 — окремий БД `erp_inventory` та перенесення даних (2026-12-30; committed 32.3.1–32.3.4)

- Нова БД `erp_inventory`: init-скрипт `docker/postgres/init/01-databases.sql` (idempotent `\gexec`-створення, монтується read-only у `erp_db`; postgres виконує init-скрипти **лише** на порожньому `pgdata` — для існуючого dev-тому БД створюють вручну: `docker exec erp_postgres_db psql -U erp_admin -d postgres -c "CREATE DATABASE erp_inventory;"`; команду задокументовано в README та хедері скрипта).
- Усі 4 міграції `InventoryDbContext` (включно з `20261221145138_AddMassTransitOutbox`) застосовано до нової БД командою плану з `--startup-project ERP.Services.Inventory` — спрацювала; історія `__EFMigrationsHistory` нової БД = рівно ці 4.
- Дані перенесено з `modulo_erp_db.inventory` (dev-БД, коротке вікно заморозки записів): 7 `Warehouses` / 11 `Stocks` / 46 `StockMovements` (data-only pg_dump по таблицях у порядку FK); рядки MassTransit outbox/inbox свідомо **не** копіювались (були порожніми); identity-послідовності піднято через pg_dump `setval` (наступне = max+1) — ручний `RESTART` не знадобився.
- Перевірка: `scripts/verify-inventory-migration.sql` (один і той самий скрипт проти **обох** БД, порівняння виводу) — повний паритет кількостей / max Id / сум Quantity / агрегатів рухів / послідовностей між `modulo_erp_db` і `erp_inventory`. Стару схему `modulo_erp_db.inventory` свідомо лишено до Stage 33/38 (безпека відкату) — вона має припинити отримувати записи.
- Перехідне підключення моноліту: `ERP.API/Extensions/DbContextExtension` реєструє `InventoryDbContext` з `ConnectionStrings:Inventory` (fail-fast, якщо ключ відсутній); `ERP.API/appsettings.json` отримав шаблон `erp_inventory`; compose-енви `erp_api` і `erp_inventory` → `erp_inventory`; перехідний Development-override `modulo_erp_db` у `ERP.Services.Inventory/appsettings.Development.json` **видалено** (базовий конфіг уже цільовий). Обидва процеси ділять одну БД/схему; реєстрацію Inventory у моноліті знято після Stage 33/38.
- Тести: `TestFixture` + `MessagingTestSupport` виставляють `ConnectionStrings:Inventory` на тест-хості (обидва ключі → один тестовий контейнер); новий `InventoryMigrationParityTests` (3 facts: bus-таблиці `OutboxMessage`/`OutboxState`/`InboxState` існують, бізнес-таблиці мають identity-послідовності, read-only запити verify-скрипта виконуються). Обмеження задокументовано в класі: тест-контейнер будує схему через `MigrateAsync`, тож справжній паритет даних перевіряється вручну скриптом на dev-БД.
- Верифікація: `ERP.IntegrationTests` 481/481 green (478 база + 3 нові parity facts; Docker up); один раз спостерігався відомий pre-existing flake (disposal-race) у `MessagingHealthTests` — окремо і на rerun пройдено.
- Рев'ю: `db-migrations` APPROVED (M1 — застарілі рядки `modulo_erp_db.inventory` у спільній історії задокументовано в хедері verify-скрипта + нотатка прибирання Stage 38; M2 — документація виправлена); `devops` APPROVED (Lows: каталог `docker/` мусить бути в коміті — підтверджено; `postgres_exporter` досі скрапить лише `modulo_erp_db` — відома обмеженість dev-стека / carry-over; коментар compose виправлено); `review` APPROVED (M1 — fail-fast `ConnectionStrings:Inventory` у `Program.cs` сервісу + `IsNullOrWhiteSpace` в обох хостах — виправлено, перевірено за кодом; L2 — регресійний тест DI-в'язок додає test-writer зараз; L3 — уточнення відкату — див. нижче).
- Відкат (review L3): штатний шлях — прапорець шлюзу `Gateway:Routes:inventory:Enabled=false`: Inventory-маршрути повертаються на моноліт, який уже читає `erp_inventory` (ті самі дані, перезбірка не потрібна). Поворот на рівні коду (моноліт назад на `modulo_erp_db.inventory`) вимагав би зворотного копіювання даних `erp_inventory` → `modulo_erp_db.inventory` (той самий pg_dump data-only у зворотному порядку FK) — саме тому стара схема тримається до Stage 33/38.
- Наступний крок: (1) регресійний тест DI-в'язок (L2) — виконано та закомічено у 32.3.3 «Inventory connection wiring and migration parity tests» (`InventoryConnectionWiringTests`, 4 facts); (2) Крок 4 — події та інтеграційні межі — реалізовано 2026-12-31, див. секцію вище.

### Крок 2 — `ERP.Services.Inventory` (2026-12-30; committed 32.2.1–32.2.7)

- Новий web-проєкт `ERP.Services.Inventory` (`net10.0`; host dev `http://localhost:5101`, compose-internal `8080`): посилання лише на `ERP.Modules.Inventory`/`ERP.Contracts`/`ERP.Messaging` — без `CoreDbContext`, без sibling-модулів і `ERP.API` (заборону закріплено новим `ERP.ArchitectureTests/InventoryServiceBoundaryTests`); проєкт додано в `ModuloERP.slnx` і в restore-COPY кореневого `Dockerfile`.
- Спільний composition point: `ERP.Modules.Inventory/InventoryServiceCollectionExtensions.AddInventoryModule()` — і моноліт (`ERP.API/Extensions/InventoryExtension.cs` тепер делегує), і сервіс реєструють сервіси/валідатори з одного місця. `Program.cs` сервісу: fail-fast на JWT-секрет <32 байт і `DatabaseSettings:Password`; лише `InventoryDbContext` з `ConnectionStrings:Inventory` (спільний `UserSecretsId` з `ERP.API`); жодних чужих контекстів.
- Шина обов'язкова (`Messaging:Mode != InProcess` + `RabbitMq:Enabled`, інакше startup-кидок): MassTransit EF outbox `AddEntityFrameworkOutbox<InventoryDbContext>` + `UseBusOutbox` (таблиці `inventory."OutboxMessage"/"OutboxState"` з міграції `AddMassTransitOutbox`); консьюмери модуля — `AddConsumers(typeof(AssemblyMarker).Assembly)` (усі 3: OrderCancelled/PurchaseOrderReceived/OrderCommitted); `RabbitMq:ServiceName=erp-inventory` → черги `{service}-{consumer}` не збігаються з монолітом (`erp-api`). Локальний `BusEventPublisher` (`IEventPublisher`): stamping кореляції, publish, **потім flush `InventoryDbContext.SaveChangesAsync`** — MassTransit лише track-ить outbox-рядки, без flush посткомітний publish мовчки губиться при dispose скоупу (фікс рев'ю C1); збої лишаються в warning-log-патерні викликів.
- HTTP-поверхня: контролери на bare-маршрутах `/api/warehouses` і `/api/stocks` (gateway переписує `/api/v1/...` → `/api/...`), ролі дзеркалять моноліт (`Admin,Manager` / `Admin,Manager,WarehouseWorker`), валідатори → `ValidationProblem`; анонімні `/health`, `/health/ready` (db + rabbitmq), `/health/live`, `/metrics`; заголовок `X-Service-Version`; correlation middleware (allowlist/echo/log scope/`CorrelationContext`); exception-мапінг 404/400/409/503 (`MessagingUnavailableException`) з генеричним 500 detail — без тексту хоста/схеми (фікс security); JWT re-validation (defense in depth, той самий issuer/audience/secret, default claim mapping); Swagger з `ERP.Services.Inventory.xml`.
- Власні read-запити: `StockReadService` — `GET /api/stocks/{warehouseId}` (404 для невідомого складу), `GET /api/stocks/movements` (фільтр по обох боках трансферу, `Page` ≥1, `PageSize` clamp 1..100, `EnsureUtc` межі, сортування `CreatedAt DESC, Id DESC`); паритет із вилученими Analytics-запитами, включно з фолбеком «—» для відсутніх назв каталогу/складу (фікс рев'ю M1); export/adjust/transfer — наявні сервіси модуля (`ICatalogReader` замість `CoreDbContext` — уже з Stage 31 Крок 4).
- Каталог: `HttpCatalogReader` (`Catalog:BaseUrl`, timeout 2с / retry 2 / circuit breaker, проброшує bearer-токен викликача, деградує в empty при збої — фолбек «—» у місцях виклику); кешування не реалізовано (в плана — опція «за потреби»).
- Gateway (правки Кроку 2): default inbound claim mapping — `ERP.API` емітує `ClaimTypes.Role`/`ClaimTypes.Name`, тож `MapInboundClaims=false`/`RoleClaimType`/`NameClaimType` прибрано (`ERP.Gateway.Tests/TestTokens` вирівняно); партиціювання rate-limit — `ClaimTypes.NameIdentifier` (+fallback `sub`); `ERP.Gateway/appsettings.Development.json`: кластер `inventory` → `http://localhost:5101`.
- Інфра: `ERP.Services.Inventory/Dockerfile` (multi-stage SDK→aspnet, EXPOSE 8080); compose `erp_inventory` — internal-only (без host-порту; host dev запускає сервіс через `dotnet run` на 5101), перехідний енв `ConnectionStrings__Inventory` → `modulo_erp_db` (до Кроку 3), `Catalog__BaseUrl=http://erp_api:8080`, `Messaging__Mode=Broker`; кластер `inventory` gateway → `erp_inventory:8080`; prometheus job `erp_inventory`; CI-шаг збірки inventory-образу (фікс devops).
- Перехідний період до Кроку 3: сервіс і моноліт працюють зі схемою `inventory` БД `modulo_erp_db` (Development-override сервісу і compose-контейнер); обидва процеси споживають інтеграційні події Inventory з різних черг (`ServiceName`-префікс), ідемпотентність — natural keys `Reference` (`ORD-`/`PO-`). Окрему БД `erp_inventory` створює Крок 3.
- Тести сервісу написані та виконані: 4 нові класи в `ERP.IntegrationTests` — `InventoryServiceOutboxFlushTests` (4), `InventoryReadQueryTests` (11), `HttpCatalogReaderDegradationTests` (13), `InventoryServiceHostSmokeTests` (6) = 34 facts; у `ERP.IntegrationTests.csproj` додано aliased `ProjectReference` на `ERP.Services.Inventory` (`Aliases="inventorysvc"` — обидва хости оголошують `global::Program`).
- Верифікація: `dotnet build ModuloERP.slnx` — 0 errors/0 warnings; `ERP.ArchitectureTests` 101/101 (99 база + 2 нові boundary-тести); `ERP.Gateway.Tests` 48/48; `ERP.IntegrationTests` 478/478 (Docker up, повний набір включно з 34 новими); рев'ю `review`/`architect`/`security`/`devops` — APPROVED після фіксів (C1 — outbox flush у `BusEventPublisher`, M1 — паритет «—», security — генеричний 500 detail, devops — CI image step + Development DB override).
- Документація: README.md/README.ua.md оновлено (run-інструкція `5101`, compose `erp_inventory`, CI-образ, порти/Configuration Notes, дерево репозиторію); `ERP.API.http` без змін (застарілих портів немає; хедер-коментар про proxy уточнюється у фінальному docs-блоці Stage 32); AGENTS.md (repository map + run-команда) оновлено паралельно.
- Закрито: (1) закомічено як `32.1.6` + `32.2.1..32.2.7`; (2) Крок 3 реалізовано — див. вище.

### Крок 1 — `ERP.Gateway` (YARP) (2026-12-30; committed 32.1.1–32.1.6)

- Новий web-проєкт `ERP.Gateway` (`net10.0`; YARP 2.3.0, JwtBearer 10.0.12, prometheus-net.AspNetCore 8.2.1, `Microsoft.Bcl.Cryptography` 10.0.16 для NU1903) без `ProjectReference`/DbContext/бізнес-логіки; новий `ERP.Gateway.Tests` (48 тестів, in-process WebApplicationFactory + фейкові downstream, без Docker); `ERP.ArchitectureTests/GatewayBoundaryTests` (заборонені бізнес-/data-посилання, відсутність `ProjectReference` у csproj, паритет Inventory-ролей із контролерами); проєкти додано в `ModuloERP.slnx`.
- `Program.cs`/`appsettings.json`: YARP-маршрути з явним `Order` — `POST /api[/v1]/orders` (`orders-write`), Inventory `/api/warehouses|stocks/*` і `/api/v1/... → /api/...` (`inventory`), auth `/api[/v1]/auth/*` (`Anonymous` — YARP reserved), catch-all `/api/v1/{**}`/`/api/{**}` на `monolith` (`GatewayAuthenticated`); усі з CORS `Frontend`. Startup-валідація `AuthorizationPolicy`/`RateLimiterPolicy` (`GatewayConfigurationValidator`) закриває fail-open одруківки.
- JWT bearer: `MapInboundClaims=false`, роль `role`, імʼя `unique_name`, issuer/audience/secret з конфіга; fail-fast на секрет <32 байт; 401/403/429/500/502 — українські `application/problem+json`; `UseAuthentication` перед `UseRateLimiter`.
- Rate limiting партиційований (`sub` авторизованого користувача, інакше remote IP): `api` 50/1с, `orders-write` 10/10с, окремий `auth` 20/60с на `/api[/v1]/auth/*`, значення в `Gateway:RateLimiting`.
- `CorrelationIdMiddleware` (allowlist `^[A-Za-z0-9._-]{1,128}$`, generate/echo/Items/Activity/scope) + YARP request transform проброшує id і перезаписує клієнтські `X-Forwarded-For/Proto/Host` значеннями gateway; клієнтський `X-Forwarded-Prefix` видаляється.
- Rollback `Gateway:Routes:inventory:Enabled` (`InventoryRouteRollbackFilter`): при `false` Inventory-маршрути йдуть на `monolith`; live reload у host dev (тест із reloadable-провайдером), у compose env `GATEWAY_INVENTORY_ENABLED` застосовується після перестворення контейнера; health-ready враховує прапорець.
- Health/metrics: анонімні `/health/live`, `/health/ready` (TCP-перевірка кластерів, кеш 5с, без внутрішніх host:port у публічній відповіді) і `/metrics`; `ClusterDestinationsHealthCheck` зареєстровано singleton — кеш 5с, lock оновлення та дедуплікація warning-логу живуть між пробами (тест `GatewayHealthTests.Ready_ResultIsCached_AcrossProbes_SoInventoryOutageInsideTtlIsNotReprobed`); prometheus job `erp_gateway`; `ERP.API` `/health*` лишаються `Admin/Manager`-захищеними.
- Порти host dev: gateway `https://localhost:7001;http://localhost:5001`; `ERP.API` — `http://localhost:5100` (профіль http) і `http://localhost:5100;https://localhost:7100` (профіль https); Inventory `http://localhost:5101` — Крок 2; `ERP.Gateway/appsettings.Development.json` тимчасово направляє кластер `inventory` на `http://localhost:5100/` (моноліт), поки сервісу немає — базові `appsettings.json`/compose зберігають заплановані адреси (у Кроці 2 Development-кластер переключено на `5101`, compose — на `erp_inventory:8080`). `ERP.Gateway` ділить `UserSecretsId` з `ERP.API` (dev-зручність). Compose `erp_gateway` поки internal без host-порту, обидва кластери → `erp_api:8080` до Кроку 2; повний cutover — Крок 5/Stage 35.
- Інфра: кореневий `Dockerfile` restore-COPY `ERP.Gateway/ERP.Gateway.csproj`, `ERP.Gateway/Dockerfile`, `docker-compose.yml` (сервіс `erp_gateway`), `prometheus/prometheus.yml`, `.github/workflows/ci.yml` (gateway-тести + gateway image build, `permissions: contents: read`); оновлено план Stage 32 (Крок 1 + тест-план `GatewayRoutingTests`/`GatewayAuthTests`).
- Верифікація: `dotnet build ModuloERP.slnx` OK; `ERP.ArchitectureTests` 99/99; `ERP.Gateway.Tests` 48/48; smoke `ERP.Gateway` `--launch-profile http` → `/health/live` 200 (з user-secrets). Після фіксів усі п'ять рев'ю (`review`, `security`, `architect`, `devops`, `docs-keeper`) перезапущено; Medium від devops виправлено, решта Lows відкладено на Крок 5/Stage 35 (nginx `UseForwardedHeaders` для партиціювання анонімного rate-limit за реальним IP клієнта).
- Carry-over Кроку 1: повне оновлення README (створення/міграція `erp_inventory`, прапорці cutover/rollback) — після Кроку 3/5; run-інструкція, compose, CI і порти оновлено вже в Кроці 2 (див. вище).

## Previous work: Stage 31 — Service boundaries & decoupling (гілка `features/stage-31_Service-Boundaries-Decoupling` створена від origin/master `99cda2c` — PR #20 (Stage 30) змерджено; carry-over `31.0` закомічено (afa4a73): `docker-compose.yml` erp_api env `Messaging__Mode: "Dual"` + коментар (контейнер API працює в Dual; дефолт застосунку лишається InProcess); Крок 1 «Context map і ADR» complete 2026-12-22 — `Docs/Architecture/Context-Map.md` (таблиця 8 контекстів: схеми, ownership-таблиці, published/consumed events; статуси 16 контрактів — 7 active / 1 published-no-consumer / 8 dormant; customer/supplier, conformist, published language + supplementary shared kernel/ACL; заборонені зв'язки; таблиця боргів зв'язності з покриттям за Кроками) + ADR `0002-database-per-service.md` / `0003-eventual-consistency-payment-status.md` / `0004-contracts-versioning.md` + словник термінів (у складі Context-Map.md); Крок 1 committed 31.1 (a28bd91) після review-фіксів; план оновлено 2026-12-22 (закомічено у 31.1.1, fda5b07): прогалину закрито — Крок 4 розширено на CRM → Sales, Delivery → Sales, Purchasing → Inventory та каталог із Purchasing, `FiscalService` → `ISalesService` — окремий чекбокс Кроку 2, застарілий `AnalyticsService` замінено на реальні `ReadModel*`; Крок 2 «Розв'язання Finance ↔ Sales» (ADR 0003) complete 2026-12-22 (закомічено 31.2.1–31.2.9, dc0f021..fbd05ff): Finance повністю розв'язано від Sales — прибрано `ProjectReference`/`SalesDbContext`/`ISalesService`; власна проєкція `finance."CommittedOrders"`+`"CommittedOrderLines"` (міграція `20261222163123_AddCommittedOrderProjections` застосована до dev DB; без backfill — ручна процедура); платіжні факти post-commit журналом D1 (`InvoicePaid`/`InvoiceVoided`) → Sales-консьюмери `SalesInvoicePaid/VoidedConsumer` → `PaymentStatusChanged`; PATCH status повертає `paymentSyncPending` (UI-індикатор — окремий крок); тести: новий `FinanceSalesDecouplingTests` (7) + оновлені `FinanceConsumerTests`/`FiscalReceiptTests`/`CrmOrderLoyaltyTests`; верифікація: dotnet build ✓ + повний integration-suite (402) ✓ + ng test (660) ✓ + ng build ✓; рев'ю `review`/`architect`/`db-migrations`/`frontend` — усі APPROVED; статуси контрактів оновлено — 9 active / 2 published-no-consumer / 5 dormant; індекс GitNexus перебудовано (свіжий; detect-changes на чистому дереві = «No changes detected»); план Кроку 3 вирівняно із кодом 2026-12-22 (правка — у коміті 31.3.1); Крок 3 «Analytics без чужих DbContext» complete 2026-12-22 (закомічено 31.3.2–31.3.10): Analytics без чужих DbContext — журнал Stage 23 через read-контракт `IIntegrationEventJournal`, payload-проєкція з enum-дзеркалами (без міграції), csproj лише Core+Contracts; Inventory fact-каскад (post-commit stock-факти, ORDER-/ORD- рухи); тести 412/412 ✓; рев'ю: review/architect APPROVED, security APPROVED WITH FINDINGS (carry-over L1/L3), db-migrations NO MIGRATION NEEDED; Крок 4 «Каталог, залишки та залишкові зв'язки через контракти» реалізовано 2026-12-23 (production+тести готові до коміту 31.4.1–31.4.12): нуль міжмодульних `ProjectReference` — CRM↛Sales, Delivery↛Sales, Purchasing↛Inventory; каталог через read-контракт `ICatalogReader` (in-process `CoreCatalogReader`; HTTP — Stage 32/34) + ще два in-process read-контракти (`IOrderReader`, `IInventoryReader`); CRM reconcile — replay журналу Stage 23 (не `sales."Orders"`) + власний enum `CustomerOrderStatus` (нуль міграцій — db-migrations: EF-моделі не змінювались, дзеркало байт-ідентичне); Delivery — посткомітні факти `ShipmentSynced`/`ShipmentDelivered` (варіант A: bus-консьюмери + bridge-хендлери — дзеркало працює в кожному режимі); тести 425/425 ✓ (базлайн 412 + 13 нових); рев'ю review/architect/security/db-migrations закриті з фіксами (High #1 → варіант A, Medium-2 → status guard, Low-1 → carry-over); Крок 5 «Архітектурні тести та заборонні правила» реалізовано 2026-12-25 (готове до коміту: 31.4.13 ADR-лічильники, 31.5.1 RatesController fix, 31.5.2 проєкт+slnx, 31.5.3 CI, 31.5.x флейк-фікс test-writer / документи / AGENTS) — новий проєкт `ERP.ArchitectureTests` (xUnit + NetArchTest.Rules, metadata-only: без хоста/Testcontainers/БД) із 5 правилами меж і 96 тестами/~1s: модулі ↛ модулі (assembly + namespace-шари), Services ↛ чужі DbContext, Contracts ↛ інфраструктура + нуль посилань (bonus csproj-пінінг ADR 0001), усі `*IntegrationEvent` успадковують envelope, контролери ↛ `*.Data` (scoped); порушення правила 5 знайдено і виправлено у `RatesController` (NBU-upsert → `ICurrencyRateService.RefreshRatesAsync`); CI-шаг ПЕРЕД integration (fail-fast); Dockerfile non-change (тест-проєкт поза image-graph); верифікація: білд 0/0, arch 96/96, integration 425/425; рев'ю review + devops APPROVED (Low-1/2/3 fixed; Low-4 — timing-flake, окремим комітом 31.5.x); Крок 6 «Версіонування API та X-Correlation-Id» реалізовано 2026-12-25 (production+тести+доки готові до коміту 31.6.1–31.6.8): усі 23 контролери → `api/v1/...` + `ApiVersioningMiddleware` (legacy `/api/*`-аліас переписується ПЕРЕД routing, segment-boundary safe, `^v\d+$` passthrough, query preserved; не-/api шляхи чисті) + явний `UseRouting()` у Program.cs; `X-Correlation-Id` (read/generate, allowlist `^[A-Za-z0-9._-]{1,128}$`, echo, BeginScope; CORS `WithExposedHeaders` для dev-origin) → `CorrelationContext` (AsyncLocal, ERP.Core) → stamping `EventPublisher` на publish-boundary (explicit wins; background — null); `IntegrationEvent.CorrelationId` init→set (чистий relaxation, impact CRITICAL/43 upstream — обґрунтовано architect, ADR 0004 §3 нотатка); ordering: correlation ПЕРЕД ExceptionHandling; error-контракт зафіксовано ДОКУМЕНТАМИ (код не змінювався) — новий `Docs/Architecture/Api-Route-Ownership.md` (route-map 23 контролери + versioning + error-table 400/401/403/404/409×4/422-reserved/502/503/500 + correlation); тести 31.6.x (test-writer): `ApiVersioningTests` (8) + `CorrelationIdTests` (8) + `EventPublisherCorrelationTests` (3 unit) = 19 нових; верифікація: білд 0 errors / 3 warnings (пре-існуючі), arch 96/96 (~1s), integration 444/444 (425+19, 2m33s, Docker); рев'ю: security SECURE (🔴0 🟠0 🟡0 ⚪2) + architect APPROVED (🔴0 🟠0 🟡2 ⚪4) — усі findings закриті в дельті або задокументовані; Крок 6 — останній numbered-крок Stage 31 (Крок 7 як окремого кроку в плана немає); 2026-12-25 — stage-final docs-sync (README×2/Context-Map/ADR×3/ARCHITECTURE — підготовлено як 31.6.10) + ручний E2E 21/21 (Dual+fake-провайдери, zero external calls) + фінальна верифікація (arch 96/96, integration 444/444, ng test 660/660, ng build OK); «Критерії готовності» підтверджені — Stage 31 закрито; stage-close (план/STATE/AGENTS) — підготовлено як 31.6.11)

Stage 20 plan: `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md` (complete).
Stage 21 plan: `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md` (complete, manual UI
E2E passed 2026-11-28).
Stage 22 plan: `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (Steps 1–8 done; Step 2
was folded into Step 1 because the context/migration cannot compile without it; Step 4
shipped the projection pipeline and its tests; Step 5 moved every read endpoint onto the
read models and retired the cross-schema read services; Step 6 added rebuild, reconcile,
the status service and the optional startup backfill; Step 7 updated `StockManagement` to
apply the POST response locally and refreshed `ARCHITECTURE.md`; Step 8 documented the
CQRS boundary in `README.md`/`ERP.API.http` and completed the manual API E2E).
Stage 23 plan: `Docs/Stages/Stage 23_Outbox-Async-Message-Queue-Plan.md` (Steps 1–6 done:
`core."OutboxMessages"`, `IOutbox`/`Outbox`, migration applied, `OutboxProcessor` polling
publisher with `Outbox` options, Sales/Inventory/Catalog/Purchasing write paths queueing
their side effects through the outbox, idempotent consumers verified with replay tests,
an outbox backlog in the read-model status, Admin-only list/status/retry/process-now/cleanup
endpoints, and the docs/API examples, durability test and manual E2E; the optional Admin
outbox page is deferred to the Admin UI stage).
Stage 24 plan: `Docs/Stages/Stage 24_Interactive-Charts-Dashboard-Plan.md` (Steps 1–6 done:
chart.js + ng2-charts installed, theme-aware `UiChart`, `chart-colors` utilities, dashboard
route made lazy so the chart bundle stays out of the initial payload; `sales-dynamics` and
`orders-by-warehouse` endpoints with UTC period handling and 11 integration tests; dashboard
models and `AnalyticsService` methods for both endpoints; line and doughnut chart components
plus a period selector on the dashboard; adaptive chart height and live theme recolouring;
README/`ERP.API.http` updated; routing/navigation confirmed with no new route; manual browser
E2E passed 2026-12-06).
Stage 25 plan: `Docs/Stages/Stage 25_Admin-User-Management-Plan.md` (**complete**). Step 1:
`UserStatus` gained `Blocked`, login rejects blocked accounts with a Ukrainian 403, and a
regression test covers it; Step 2 added the admin DTOs, validators and `UserAdminService`;
Step 3 shipped the Admin-only `UsersController` plus 10 `UserAdminTests`; Step 4 added the
lazy `/admin` area, the `UserList` page with filters/paging/actions plus the Admin-only
sidebar item; Step 5 added `adminGuard` (non-admins go to the dashboard, anonymous to
login); Step 6 added the `/admin/outbox` page with counters, payload viewer and
retry/process-now/cleanup; the final block updated `README.md`/`ERP.API.http` and ran the
verification (295 backend / 480 frontend, HTTP E2E 25/25).
Stage 26 plan: `Docs/Stages/Stage 26_Sales-UX-OrderCreate-Plan.md` (**complete**, manual
browser E2E passed 2026-12-15: new shared `UiAutocomplete` with local name/SKU filtering and
keyboard navigation; the product `<select>` on `/sales/create` is replaced by it, with
out-of-stock options disabled and a price/stock hint; the form is persisted to Local Storage
and restored on open; `README.md`/`README.ua.md` document the stage; verification 295 backend /
508 frontend, build clean).
Stage 27 plan: `Docs/Stages/Stage 27_File-Generation-Plan.md` (Steps 1–3 done: QuestPDF + EPPlus
added to the module projects, `PdfInvoiceService` renders a Ukrainian A4 invoice from the
finance snapshot, `StockMovementExportService` builds .xlsx/.csv with the journal filters, both
registered in DI; `GET /api/finance/invoices/{id}/pdf` and `GET /api/stocks/movements/export`
shipped with Swagger descriptions and 9 HTTP tests; Step 3 added the frontend — `ApiService.
download` + shared `saveBlob`, a «Завантажити PDF накладну» button on the invoice detail and
«Експорт у Excel»/«Експорт у CSV» on the movements journal, 520 frontend tests; the final
docs block is done — `README.md`/`README.ua.md`/`ERP.API.http` document the stage; the manual
browser E2E passed 2026-12-17, closing the stage, followed by the toolbar/header redesign).
Stage 28 plan: `Docs/Stages/Stage 28_Delivery-Fiscalization-Plan.md` (Крок 1 backend scaffold
done 2026-12-18 — `ERP.Modules.Delivery` module, `delivery` schema, `InitialDelivery` migration,
order tracking fields + `SalesDbContext` migration; committed 28.1.1–28.1.5 on branch
`features/stage-28_delivery-fiscalization`. Крок 2–5 implemented and committed 2026-12-18,
final docs block committed 28.6 — see below; manual browser E2E passed 2026-12-20, the
resulting fixes + the E2E stub script await commit as 28.7.x).
Stage 29 plan: `Docs/Stages/Stage 29_CI-CD-Monitoring-Plan.md` (Крок 1 Health Checks +
Крок 2 Prometheus metrics + Крок 3 Prometheus/Grafana containers done 2026-12-21 —
see below; branch `features/stage-29_CI-CD-monitoring` created from the merged master;
stage merged into master via PR #19 on 2026-12-21).
Stage 30 plan: `Docs/Stages/Stage 30_RabbitMQ-Event-Bus-Plan.md` (Крок 1 RabbitMQ
infrastructure + Крок 2 `ERP.Contracts` + Крок 3 `ERP.Messaging` + Крок 4 bus
outbox scaffolding done 2026-12-21 + Крок 5 consumer idempotency committed
30.5.1–30.5.8 + Крок 6 dual-publish implemented 2026-12-22 (30.6.1–30.6.7) —
see below; branch `features/stage-30_RabbitMQ-Event-Bus` created from master
after the Stage 29 merge).
Stage 31 plan: `Docs/Stages/Stage 31_Service-Boundaries-Decoupling-Plan.md` (Крок 1
Context map + ADR complete 2026-12-22 — see below; Крок 2 Finance ⇄ Sales (ADR 0003)
complete 2026-12-22, закомічено 31.2.1–31.2.9 (dc0f021..fbd05ff) — see below;
Крок 3 Analytics без чужих DbContext complete 2026-12-22, закомічено
31.3.2–31.3.10 — see below; branch
`features/stage-31_Service-Boundaries-Decoupling` created from master after the
Stage 30 merge, PR #20).
Pending obligations: Stage 33 (Sales service + saga) carries Stage 30 D5 Phase 2 —
`Docs/plans/2026-12-22-d5-broker-switchover.md` (switchover to `Messaging:Mode=Broker`
+ removal of 15 cross-context handlers after the reservation saga); Stage 31 Крок 2
додав Stage 33 флаг: cancel-гілки `SalesService` ставлять `PaymentStatus=Unpaid`
напряму, омину `AllowedPaymentTransitions`, і не публікують
`PaymentStatusChanged` — коли Analytics/CRM стануть споживачами, факт скидання
оплати при скасуванні буде невидимий.
The frontend-wide `erp-* styling refactor is documented further down.

«План тестів» Stage 31 закрито 2026-12-25 (аудит покриття; uncommitted — підготовлено
як `31.6.9`): zero gaps — усі 6 чекбоксів `[x]` + мапа планових імен класів →
фактичних тестових класів у нотатках плану; 1 підпункт deferred до Stage 32/34 —
HTTP-деградація `ICatalogReader` при таймауті; нових тестів не знадобилось.
Деталі — секція «План тестів» плану Stage 31 + підрозділ «План тестів — аудит
покриття» нижче.

## Stage 31 — Service boundaries & decoupling

### Крок 1 — Context map і ADR (2026-12-22; committed 31.1)

- **Carry-over `31.0` (коміт afa4a73 на гілці Stage 31):** `docker-compose.yml`
  erp_api env `Messaging__Mode: "Dual"` + коментар — контейнер API працює в
  Dual, дефолт застосунку лишається InProcess. Landed як окремий коміт Stage 31
  (не fold-ився в жоден Stage 30 коміт — дотримано відкладення Stage 30).
- **`Docs/Architecture/Context-Map.md` (new):** таблиця 8 контекстів (схеми,
  ownership-таблиці, published/consumed events); статуси 16 контрактів
  (7 active / 1 published-no-consumer / 8 dormant); типи зв'язків
  (customer/supplier, conformist, published language + supplementary shared
  kernel/ACL); заборонені зв'язки; таблиця поточних боргів зв'язності з
  покриттям за Кроками; словник термінів домену українською (замовлення,
  резерв, інвойс, проведення, рух складу) — у складі Context-Map.md.
- **ADR (new):** `Docs/ADR/0002-database-per-service.md` (чому схеми стають
  окремими БД), `0003-eventual-consistency-payment-status.md` (чому Finance
  не пише в Sales і як UI це витримує), `0004-contracts-versioning.md`
  (правила еволюції подій).
- **Plan refinement 2026-12-22 (закомічено 31.1.1, fda5b07; Крок 3 вирівняно
  31.3.1, 638b25d):** gap closed by extending Крок 4 — CRM → Sales,
  Delivery → Sales, Purchasing → Inventory plus purchasing catalog reads
  (`CoreDbContext` → `ICatalogReader`/projection); `FiscalService →
  ISalesService` and Finance enum usage are explicit Крок 2 checkboxes;
  `AnalyticsService` replaced with the real `ReadModel*` services and
  analytics query names; route table updated to the real module owners;
  tests/readiness updated. `Context-Map.md` debt table/refinement note
  aligned.
- **Next step:** ~~Крок 2~~ — виконано (див. секцію «Крок 2» нижче);
  поточний стан — Крок 4 (див. секцію «Крок 4»), далі Крок 5 (архітектурні
  тести).

### Крок 2 — Розв'язання Finance ↔ Sales (2026-12-22; закомічено 31.2.1–31.2.9, dc0f021..fbd05ff)

- **Finance повністю розв'язано від Sales (ADR 0003):** `ERP.Modules.Finance.csproj`
  більше не посилається на `ERP.Modules.Sales`; `InvoiceService` не інжектить
  `SalesDbContext`/`ISalesService`, `FiscalService` не інжектить `ISalesService`.
  `SyncInvoicesAsync` ітерує власну проєкцію; `FiscalService.FindOrderDataAsync`
  читає проєкцію (інвойс-снапшот як fallback для legacy-замовлень);
  `FinanceOrderStatusChangedConsumer` та `OrderStatusChangedCommittedEventHandler`
  порівнюють статус як string (`"Paid"`, OrdinalIgnoreCase) — без Sales-enum-ів.
- **Нова проєкція `finance."CommittedOrders"` + `finance."CommittedOrderLines"`**
  (міграція `20261222163123_AddCommittedOrderProjections`, застосована до dev DB):
  PK `OrderId`, хедер+рядки в одній транзакції, FK cascade + індекс на рядках.
  Наповнюється з того самого OrderCommitted-факту обидвома шляхами — legacy-хендлером
  `OrderCommittedEventHandler` і bus-консьюмером `FinanceOrderCommittedConsumer` —
  через спільний `ICommittedOrderProjectionService` (Scoped, `FinanceExtension`).
  Ідемпотентність за `OrderId` (exists-check + catch `UniqueViolation` — dual-гонка
  у Dual-режимі). Збій проєкції propagate (outbox/MT retry — проєкція є джерелом
  для /sync і фіскальних даних), збій інвойсу — swallowed (як раніше, /sync — repair).
  **Без backfill** (свідоме рішення: cross-schema SQL у Finance-міграції порушив би
  ADR 0003 database-per-service): проєкція покриває замовлення, закомічені після
  міграції; legacy-замовлення з проваленим створенням інвойсу не відновлюються
  через /sync — ручна процедура: re-publish OrderCommitted-подій або ручний INSERT
  у проєкцію.
- **Платіжні факти — post-commit журнал (рішення D1), відхилення від плану
  «в тій самій транзакції»:** `UpdateInvoiceStatusAsync` при переході в Paid/Void
  публікує `InvoicePaidIntegrationEvent { InvoiceId, OrderId, Amount, Currency }` /
  `InvoiceVoidedIntegrationEvent { InvoiceId, OrderId, Reason }` через
  `IEventPublisher` (журнал Stage 23). Причини: журнальний `CoreDbContext` не
  спільний з транзакцією інвойсу, а UseBusOutbox-interception відкладено
  (MT 8.5.13 collapse `IScopedBusContextProvider` — коментар у `MessagingExtension.cs`).
  `PaidAt`/`VoidedAt` не дублюються — момент факту несе `OccurredAt` (ADR 0004).
  Вікно втрати (крах між commit інвойсу та enqueue → warn-лог; /sync не
  репаблішить платіжних фактів) — ручний recovery: reconcile Paid-інвойсів ↔
  `Order.PaymentStatus` / re-publish.
- **Sales-бік:** нові консьюмери `SalesInvoicePaidConsumer`/`SalesInvoiceVoidedConsumer`
  (module-prefix іменування черг — відхилення від імен плану `InvoicePaidConsumer`/
  `InvoiceVoidedConsumer`; assembly Sales додано до `AddConsumers` у `MessagingExtension`;
  явний MassTransit 8.5.13 PackageReference у Sales csproj) викликають Sales-внутрішній
  `ISalesService.UpdateOrderPaymentStatusAsync` (метод лишився для Sales за ADR 0003 §5):
  Paid → `Paid`, Voided → `Unpaid` (у enum немає `Refunded` — умова «refunded maps to
  Unpaid» з ADR §2 вакуатна: API приймає лише Paid/Void). Ідемпотентність state-based
  (same-status early return пропускає і запис, і репабліш; one-shot переходи інвойсу
  покривають плановий ключ `(OrderId, InvoiceId, EventType)` для досяжних
  послідовностей; конкурентна дублікація — документований gap, MT inbox dedup →
  Stage 33+). Error policy: missing order → log+ack; термінальна невідповідність
  (Cancelled — недосяжний через app-flow, скасування ставить Unpaid) → propagate →
  bounded retry → DLQ (аномалія видимая ops) — запінено тестом
  `InvoicePaid_TerminalCancelledOrder_PropagatesWithoutStateChange`.
  `SalesService.UpdateOrderPaymentStatusAsync` при реальному зміні публікує
  `PaymentStatusChangedIntegrationEvent` post-commit (try/catch warn) —
  Analytics/CRM споживатимуть пізніше (зараз dormant, bridge → null).
- **API:** `PATCH /api/finance/invoices/{id}/status` повертає 200 + оновлений інвойс;
  у DTO нове поле `paymentSyncPending` (JSON camelCase) — true лише на реальному
  переході в Paid/Void (same-status no-op — без прапорця); синхронне оновлення
  замовлення НЕ гарантується. Фронтенд: TS-модель `InvoiceDto` синхронізовано
  (`paymentSyncPending?: boolean`), але UI-індикатор «Синхронізація…» свідомо
  відкладено в окремий крок (Крок 2 — без UI-змін).
- **InProcess-режим** (дефолт `dotnet run` без compose): payment-sync НЕ працює —
  консьюмери реєструються лише при busEnabled, bridge map-ить
  InvoicePaid/InvoiceVoided/PaymentStatusChanged у null (bus-only), рядок журналу
  закривається без доставки. Функція вимагає Dual/Broker (`docker compose up`;
  контейнерний стек працює в Dual).
- **Тести:** новий `FinanceSalesDecouplingTests` (7: HTTP журнал+paymentSyncPending ×2,
  consumer apply+republish, sequential redelivery no-op, Voided→Unpaid,
  missing-order log+ack, terminal-Cancelled propagate); оновлені `FinanceConsumerTests`
  (проєкція в harness + ідемпотентність), `FiscalReceiptTests` (seed через API/реальний
  event-шлях), `CrmOrderLoyaltyTests` (seed проєкції). `CancelPendingOrder_InvoiceBecomesVoid`
  лишився стверджувати, що скасування замовлення НЕ сторнує інвойс (існуюча
  семантика з Stage 19.3).
- **Verification:** dotnet build ✓; повний integration-suite 402 ✓; ng test 660 ✓;
  ng build ✓. Рев'ю `review`/`architect`/`db-migrations`/`frontend` — усі APPROVED.
  Міграцію застосовано до dev DB.
- **Docs (цей крок):** план Stage 31 (чекбокси + нотатки-відхилення), ADR 0003
  («Implementation notes (Stage 31 Крок 2)»), `Context-Map.md` (ownership +
  проєкція, debt-table закрито, contract-status 9/2/5), `ARCHITECTURE.md`
  (flow №3 → event-flow, dependencies, mermaid, лічильники 16), `README.md`/
  `README.ua.md` (API-таблиця + RabbitMQ bullet), `ERP.API.http` (секція
  «Invoice status & payment sync»).
- **Carry-overs:** (a) **флаг Stage 33:** cancel-гілки `SalesService` ставлять
  `PaymentStatus=Unpaid` напряму, омину `AllowedPaymentTransitions`, і не
  публікують `PaymentStatusChanged` — коли Analytics/CRM стануть споживачами,
  факт скидання оплати при скасуванні буде невидимий; (b) UI-індикатор
  «Синхронізація…» для `paymentSyncPending` — окремий крок; (c) ручний recovery
  втраченого платіжного факту (reconcile Paid-інвойсів ↔ PaymentStatus /
  re-publish); (d) legacy-замовлення без рядка проєкції — ручна процедура
  (re-publish OrderCommitted / ручний INSERT).
- **Next step:** Крок 3 — Analytics без чужих DbContext (план вирівняно
  із кодом 2026-12-22; старт реалізації).

### Крок 3 — Analytics без чужих DbContext (2026-12-22; 31.3.2–31.3.10)

- **Журнал-контракт (ERP.Core):** новий read-контракт `IIntegrationEventJournal` +
  `JournalBacklogStats` (`ERP.Core/Messaging/`), реалізація `IntegrationEventJournal`
  (scoped, реєстрація в `CoreExtension`) — читає `core."OutboxMessages"` (журнал
  Stage 23) без ін'єкції CoreDbContext. Курсор: обидва null — від початку; пара
  (OccurredAt, Id) — keyset; лише afterOccurredAt — strictly-after (ідемпотентні
  споживачі, sweep); afterId без afterOccurredAt — `InvalidOperationException`.
  Читає рядки попри стан обробки. `OutboxJson` зроблено public (спільні опції
  десеріалізації payload).
- **Backward-compatible контракти (ADR 0004):** `StockLevelChangedIntegrationEvent`
  + `int? Quantity` (null = рядок до Кроку 3 → проєкція пропускається);
  `StockMovementRecordedIntegrationEvent` АКТИВОВАНО (+`CreatedBy`) + новий
  legacy-контрчаст `StockMovementRecordedEvent` + маппінг у мосту
  (`IntegrationEventBridge`: CreatedAt = OccurredAt = момент рядка журналу);
  `OrderCancelledCommittedEvent` + `WarehouseId` + `Items` (міст мапить; Finance
  ігнорує — additive).
- **Inventory fact-каскад (post-commit, рішення D3):** `IStockFactPublisher`/
  `StockFactPublisher` (абсолютні levels + movements) і `IOrderStockFactsPublisher`/
  `OrderStockFactsPublisher` (lookup рухів за детермінованими Reference:
  «ORDER-{orderId}» — `OrderCreatedEventHandler` (merged-дублікаті рядків),
  «ORD-{orderId}» — `StockReturnService`; ідемпотентність через unique
  `(Reference, ItemId)` індекс). Нові `OrderCommittedEventHandler`/
  `OrderCancelledCommittedEventHandler` (Inventory) +
  `InventoryOrderCommittedConsumer`/`InventoryOrderCancelledConsumer`;
  `InventoryService` (adjust/transfer) і `StockReceiptService` публікують після
  commit. Dual-режим: обидві половини публікують — факти ідемпотентні, журнал
  подвоюється (документовано).
- **Analytics payload-only проєкція:** власні enum-дзеркала `OrderStatus`/
  `StockMovementType` (ідентичні імена/порядок Sales/Inventory-джерелам; ті самі
  рядки в БД — HasConversion<string> + ідентичні імена членів, тому міграція не
  потрібна); `ProjectionData` (payload-рекорди); `ContractProjectionMapper`
  (фільтри = `typeof().FullName`; строгий member-name enum-парсинг — числові
  рядки відкинуто; unknown → log+skip за ADR 0004 §4); `JournalPayloadReader`
  (null/empty payload → log+skip; JsonException → log+skip); `JournalReplayer`
  (keyset-сторінки); `ReadModelProjector` — лише 6 payload-методів, жодного
  чужого DbContext; `ReadModelJobs` — payload-джоби; черга bounded (існуючий
  контракт).
- **Хендлери/консьюмери (1:1 заміна, не зростання):** пару
  `PurchaseOrderReceivedEventHandler` + `AnalyticsPurchaseOrderReceivedConsumer`
  знято (ефект прийняття покритий фактилями StockLevelChanged/StockMovementRecorded);
  додано `StockMovementRecordedEventHandler` + `AnalyticsStockMovementRecordedConsumer`
  — Analytics лишається з 7 хендлерами і 7 консьюмерами; Inventory отримав
  `InventoryOrderCommittedConsumer` (2→3) — загалом 17 bus-консьюмерів.
  Реєстрація — assembly-scan (автоматична).
- **Сервіси — журнал замість джерел:** rebuild = replay журналу в порядку
  залежностей; **orders — два disjoint-проходи** (спочатку всі OrderCommitted,
  потім транзиції): keyset-журнал сортує (OccurredAt, Guid), Guid не монотонний
  → same-ms tie міг відсортувати транзицію до коміта і втреті статус;
  stock-levels пропускають+лічать рядки без Quantity; movements оновлюють
  watermark чекпойнта (LastSourceAt = момент останнього replay-рядка — курсор
  sweep; LastSourceId = max MovementId — informational); **contract-era horizon**:
  фільтри=replay лишаються contract-типів, legacy MediatR-рядки журналу (до
  Stage 30 Крок 6) не реплераються — rebuild деструктивний для них, reconcile —
  ні (документовано в class-doc). reconcile = latest-fact-per-key журнал↔read
  models, repair через payload-проєктор; unverifiable-рядки лишаються
  недоушкореними; CreatedAt свідомо не порівнюється (PG µs-трекація vs 100ns
  ticks); transition-only ключі ремонтують статус ІСНУЮЧОГО рядка; спільний
  `ReadModelRebuildGate` → overlap = 409 `OperationInProgressException` (укр.
  текст). status = власні counts + чекпойнти + журнал-backlog
  (`GetBacklogStatsAsync`; `Lag` знято з DTO; `SourceCount`/`SourceSum`/
  `MaxSourceId` → `JournalCount`/`JournalSum`/`MaxJournalOccurredAt` у
  rebuild/reconcile DTO — ці admin-ендпоінти frontend не споживає). Sweep
  `StockMovementProjectionWorker` = journal watermark replay (single-cursor
  strictly-after; null watermark = від початку; self-healing drain); residual
  window документований.
- **Від'єднання:** з `ERP.Modules.Analytics.csproj` знято ProjectReference на
  Inventory/Sales (лишились Core+Contracts); mirror-DTO (`StockLevelDto`,
  `StockMovementDto`, `StockMovementQuery`) — JSON байт-у-байт ідентичний
  Inventory-оригіналам; `StocksController` — аліаси GET-ендпоінтів (export
  лишає Inventory-типи); numeric-серіалізація enum-ів не змінена → frontend не
  чіпали.
- **Тести:** `dotnet test ERP.IntegrationTests` — **412 passed / 0 failed /
  0 skipped (2хв31с)**; 14 тест-файлів переписано (payload-проєкція, перейменовані
  DTO-поля, harness drain-loop: `TestFixture.DrainOutboxAsync` тепер лупує
  `RunOnceAsync`, доки журнал не спорожніє (кап 20) — 2-хопова каскад:
  OrderCommitted → Inventory-хендлер публікує ORDER-/ORD- факти → другий цикл).
  Нові піни: two-pass orders rebuild через сідання журнал-рядків (транзиція
  сортується ДО коміта → фінальний статус правильний), reconcile 409 через
  утримання гейта, bridge-маппінги (Quantity, WarehouseId/Items,
  StockMovementRecorded), payload-піни консьюмерів (null Quantity → skip;
  unknown/numeric Type → skip). Білд: `dotnet build ERP.API` — 0 errors /
  0 warnings.
- **Вердикти рев'ю:** review APPROVED (фікс-дельти верифіковано); architect
  APPROVED (M1–M3, L1–L4 закриті; 9 pending-перевірок закрито); security
  APPROVED WITH FINDINGS (M1/L2 закриті, L1/L3 — carry-over); db-migrations
  NO MIGRATION NEEDED (схеми Кроку 3 немає — жодних команд міграції).
- **Carry-overs / follow-up:** (a) reconcile тримає всі distinct-ключі журналу
  в пам'яті — streaming/watermark-bounded варіант для великих журналів;
  (b) Dual-режим журналює order-факти двічі (обидві половини публікують) —
  зростання журналу + роздутий JournalCount; кандидат на publish-from-one-half;
  (c) консьюмери Analytics catch (Exception) log+ack — на shutdown OCE може бути
  заack-ий (існуюча Stage-30 політика; follow-up: rethrow при cancellation);
  (d) cancellation не прокидається в не-movement методи проєктора — помічається
  на межі сторінки rebuild/reconcile (admin-ендпоінт, обмежено BatchSize);
  (e) гонка watermark sweep↔rebuild (lost update → лише ідемпотентна повторна
  обробка); (f) absolute-levels публікуються post-commit — порядок у журналі
  ≠ порядок комітів (пре-існуючий патерн; reconcile довіряє журналу);
  (g) перейменування admin-DTO полів (lag/sourceCount/sourceSum) — зовнішні
  споживачі dashboard-старих імен JSON, якщо з'являться, — окреме рішення.
- **Next step:** Крок 4 — каталог, залишки та залишкові зв'язки через контракти.

### Крок 4 — Каталог, залишки та залишкові зв'язки через контракти (2026-12-23; production+тести готові до коміту 31.4.1–31.4.12)

- **Нуль міжмодульних посилань:** з `ERP.Modules.CRM.csproj` та
  `ERP.Modules.Delivery.csproj` прибрано Sales-посилання, з
  `ERP.Modules.Purchasing.csproj` — Inventory; `CoreDbContext` зник із сервісів
  каталогу (Inventory `InventoryService`/`StockMovementExportService`, Sales
  `SalesService`, Purchasing `SupplierService`/`PurchaseOrderService`/
  `ReorderService`). **Нуль міграцій (D6'):** db-migrations рев'ю підтвердило —
  EF-модель не змінювалась у жодному з 8 контекстів (enum-дзеркало
  байт-ідентичне), `dotnet ef database update` для цього дифу — no-op, dev-БД
  мігрувати не треба.
- **D1' Каталог — read-контракт:** `ICatalogReader` + `CatalogItemSnapshot
  (int Id, string Code, string Name, decimal BasePrice)` в `ERP.Contracts/Core`;
  in-process `CoreCatalogReader` (`ERP.Core/Services`, scoped, реєстрація
  `CoreExtension`); HTTP-реалізація — Stage 32/34. Каталог як довідникові дані
  (план :208): name/code — довідкові (деградують до «—» при відсутньому
  snapshot); ціна — історичний факт, фіксується на момент створення замовлення
  (`SalesService` pricing через `ICatalogReader` до коміту; ADR 0004 §5).
- **D2' (відхилення):** `ItemSnapshot`-проєкцію в модулях ВІДКЛАДЕНКО (план
  :203 позначає її «опційно»): in-process reader = локальний запит; проєкція
  має сенс після HTTP-розділення (Stage 32/34).
- **D3' CRM ↔ Sales:** власний enum `CustomerOrderStatus` {Pending, Paid,
  Shipped, Cancelled} — імена членів ідентичні Sales `OrderStatus`, колонка
  `HasConversion<string>` (maxLen 20) не змінювалась → stored-значення
  байт-ідентичні → нуль міграцій. `CustomerReconciliationService` ПОВНІСТЮ
  переписано: замість читання `sales."Orders"` — replay журналу
  `core."OutboxMessages"` через ядровий `IIntegrationEventJournal.ReadByTypesAsync`,
  два disjoint-проходи (committed → базові рядки; status-transitions → нагорі),
  keyset-курсор `(OccurredAt, Id)`, same-ms tie-break як Analytics Крок 3.
  Horizon caveat: замовлення до-journal era / імпортовані прямо в
  `sales."Orders"` невидимі для reconcile (симетрично Analytics). Loyalty-рядки
  ніколи не пишуться — розбіжності репортяться (семантика збережена).
  **Status guard (security Medium-2):** Status існуючої проєкції переписується
  ЛИШЕ коли в журналі був transition-факт для цього замовлення
  (`fold.HasTransitionFact`) — committed-only fold не відкатує live-applied
  Paid/Shipped у Pending (Sales ковтає збій публікації status-події як warning).
- **D4' Delivery ↔ Sales:** читання замовлення — `IOrderReader`/
  `OrderSnapshot(int OrderId, string CustomerName)` (`ERP.Contracts/Sales`,
  in-process `SalesOrderReader` у Sales; 404 при відсутньому — як раніше).
  Запис — дві post-commit події: `ShipmentSyncedIntegrationEvent
  {OrderId, TrackingNumber, ProviderId, DeliveryCost, DeliveryStatus string}`
  (після створення ТТН і після кожної успішној синхронізації) +
  `ShipmentDeliveredIntegrationEvent {OrderId, ShipmentId}` (коли перевізник
  reported Delivered). Publish-збій → log warning, ніколи 500.
  `ShipmentStatusService` — string-compare "Shipped" OrdinalIgnoreCase
  (прецедент Кроку 2). НОВЕ residual вікно: дзеркало відстає (orphan ТТН не
  лишається — shipment комітиться першим); self-heal через /sync sweep.
  Shipped-guard/stamp лишився в Sales `UpdateOrderStatusAsync`. Error-policy
  (консьюмери+хендлери): unknown DeliveryStatus string → warn+skip
  (ADR 0004 §4); KeyNotFound → warn+skip; InvalidOrderStatusTransition →
  info+skip (Pending-замовлення не можна відвантажити — expected, не alarm);
  решта → propagate (retry → DLQ / retry журналом).
- **Варіант A (рішення користувача, фікс review High #1) — legacy-місток для
  Delivery-фактів:** `ERP.Core/Events/ShipmentSyncedEvent` +
  `ShipmentDeliveredEvent` (INotification records), маппінги в
  `IntegrationEventBridge`, MediatR-хендлери `ShipmentSyncedEventHandler`/
  `ShipmentDeliveredEventHandler` у Sales (`EventHandlers/`, error-policy
  симетрична консьюмерам). Дзеркало працює в КОЖНОМУ режимі (InProcess/Dual/
  Broker): InProcess — bridge→хендлери, Dual — обидві половини (ідемпотентно:
  абсолютний запис + same-status no-op), Broker — консьюмери. Прецедент
  обґрунтування — Крок 3 `StockMovementRecorded`.
- **Sales-консьюмери (bus-half):** `SalesShipmentSyncedConsumer` (дзеркало
  через `UpdateOrderDeliveryAsync`, `ShippedAt` лишає null — штамп належить
  transition-шляху) + `SalesShipmentDeliveredConsumer` (перехід Shipped через
  `UpdateOrderStatusAsync`). Discovery через існуючий
  `AddConsumers(Sales.AssemblyMarker)`; Sales-консьюмери 2→4, загалом
  17→19 bus-консьюмерів.
- **D5' (відхилення) Purchasing ↔ Inventory:** замість projection-first
  (план :222) — read-контракт `IInventoryReader` (`ERP.Contracts/Inventory`:
  `GetWarehousesAsync(ids)` → `WarehouseSnapshot(int WarehouseId, string
  Name)`; `GetStockAsync(warehouseIds, itemIds)` → `StockSnapshot(int
  WarehouseId, int ItemId, int Quantity)`) + in-process `InventoryReader` у
  Inventory. Обґрунтування: lookup-читання потребують live-кількостей
  (reorder-пропозиції) і точних відповідей про існування (валідація складу),
  які проєкція наближає лише до наступної події; план :222 прямо допускає
  «або контрактом читання Inventory».
- **Тести:** `dotnet test ERP.IntegrationTests` — **425 passed / 0 failed /
  0 skipped** (базлайн 412 + 13 нових: 8 `DeliverySalesMirrorTests` bus-half
  harness (in-memory MassTransit, прецедент `ConsumerHarnessSupport`), 2
  status-guard у `CrmReconciliationTests` (перебудовано на journal-сід —
  рецепт `ReadModelRebuildTests`), 3 `ReadContractTests` форми контрактів).
  Delivery-тести зберегли mirror-асерти (варіант A) + додано journal-контрактні
  асерти; `FinanceSalesDecouplingTests` harness += `ICatalogReader`. Білд:
  0 errors / 3 предіснуючі warnings.
- **Вердикти рев'ю:** review (High #1 → варіант A), security (Medium-2 →
  status guard; Low-1 → carry-over), architect, db-migrations (нуль
  міграцій) — усі закриті з фіксами.
- **Carry-overs / follow-up:** (1) Dual-режим подвійна обробка (хендлер+
  консьюмер) документально ідемпотентна, але окремим тестом не покрита
  (потрібна Dual-фабрика) — кандидат Stage 32+; (2)
  `ShipmentDeliveredIntegrationEvent` репаблішиться на повторних
  Delivered-polls — безпечно (same-status no-op), покрито stale-poll +
  redelivery тестами; (3) read-контракти без ліміту розміру списків ids —
  до Stage 32/34 (HTTP-клієнт) додати стелю (security Low-1); (4) carry-overs
  Кроку 3 (a)–(g) — чинні, див. вище.
- **Docs (цей крок):** план Stage 31 (чекбокси + нотатки-відхилення D2'/D5'),
  `Context-Map.md` (debt-table закрито, контракти 16→18, консьюмери 17→19,
  read-контракти), `ARCHITECTURE.md` (залежності модулів, події, дзеркало
  Delivery, CRM reconcile), `README.md`/`README.ua.md` (залежності модулів,
  API-рядки reconcile/delivery), `ERP.API.http` (коментарі reconcile/sync).
- **Next step:** Крок 5 — архітектурні тести (NetArchTest) згідно плану.

### Крок 5 — Архітектурні тести та заборонні правила (2026-12-25; production+тести готові до коміту 31.5.1–31.5.x)

- **Проєкт `ERP.ArchitectureTests` (31.5.2 + slnx):** xUnit 2.9.3 +
  NetArchTest.Rules 1.3.2 (latest; версії пакетів — з `ERP.IntegrationTests`);
  единий `ProjectReference` на `ERP.API` тягне весь production-граф
  transitively; metadata-only — без хоста, Testcontainers і БД;
  `IsPackable=false`; рядок у `ModuloERP.slnx`. 7 модулів через
  `AssemblyMarker`-якорі (`TestModules.cs`), MemberData 7×6=42 упорядкованих
  пар + 7 імен. Разом **96 тестів** (42+42+7+3+1+1 csproj) / ~1s / без Docker.
- **Правила (5):** (1) модулі ↛ модулі у двох шарах — reflection
  `GetReferencedAssemblies()` (літеральна заборона sibling ProjectReference,
  ловить і dead reference) + NetArchTest `NotHaveDependencyOn("ERP.Modules.<sibling>")`
  (рівень використання типів; сегментні NamespaceTree — субпростори ловляться,
  верифіковано рев'юером за джерелом v1.3.2); (2) `ERP.Modules.<X>.Services` ↛
  `ERP.Modules.<Y>.Data` (Y≠X) + ↛ `ERP.Core.Data` (kernel CoreDbContext =
  host-дані); (3) `ERP.Contracts` ↛ EF Core/MediatR/MassTransit (тип-рівень) +
  нуль проєктних посилань (рефлексія: жоден referenced assembly не «ERP.*/) +
  **bonus**: парсинг `ERP.Contracts.csproj` — нуль PackageReference/ProjectReference
  (повний пінінг ADR 0001 «zero package/project references»; анкор — підйом від
  bin-каталогу до `ModuloERP.slnx`); (4) всі public non-abstract
  `*IntegrationEvent` (крім бази) успадковують `IntegrationEvent` (abstract
  record); (5) контролери ↛ `ERP.Modules.*.Data`. `TestResult.FailingTypeNames`
  null на успіх → повідомлення null-safe (`?? []`).
- **Scope правила 5 (задокументовано в коментарях тесту):** host-винятки
  свідомі — Auth/Profile (`ERP.Core.Data`+EF: `ERP.API` hosts Core) і
  Messaging (`ERP.Messaging.Admin`); повний whitelist «лише сервіси/валідатори»
  (з MediatR/CQRS + DTO-mapping дозволами) відкладено до Stage 32/34 —
  знахідка devops Low, прийнята.
- **RatesController fix (31.5.1; знайдено правилом 5):**
  `RatesController.RefreshRates` інжив `FinanceDbContext` + inline
  NBU-upsert-цикл → перенесено в `ICurrencyRateService.RefreshRatesAsync
  (string? currencyCode, DateTime? date, CT)` + `CurrencyRateService` (вже мав
  `FinanceDbContext`+`INbuRateService`+logger). Контролер = валідація +
  делегація + `HttpContext.RequestAborted` (рев'ю Low-3). Рев'ю Low-1: дата
  нормалізується (`SpecifyKind(date.Value.Date, Utc)`) як у `GetRateAsync` —
  інакше сирий date-with-time вставляв би другу рядок за той самий день.
  Behavior: upsert-цикл/повернення `refreshed` — як в оригіналі; DI не
  змінювався. Інтеграційні 425/425 підтверджують відсутність регресів
  (POST /rates/refresh раніше не був покритий — NBU в тестах заборонено).
- **CI (31.5.3):** `.github/workflows/ci.yml` — новий шаг «dotnet test
  architecture rules» (`dotnet test ERP.ArchitectureTests --nologo`) ПЕРЕД
  integration-тестами у test-job (fail-fast, ~1s, без Testcontainers);
  build-job будує solution (новий проєкт автоматично в build); NuGet-кеш
  `hashFiles('**/*.csproj')` покриває новий csproj автоматично. **Dockerfile
  свідомо НЕ змінювався:** restore-COPY list = лише image-graph ERP.API
  (тест-проєкти туди не входять, як `ERP.IntegrationTests`); `.dockerignore`
  не ламається (bin/obj gitignore) — devops підтвердив.
- **Верифікація:** білд 0 errors / 0 warnings; `dotnet test
  ERP.ArchitectureTests` — **96 passed / 0 failed / ~1s**; `dotnet test
  ERP.IntegrationTests` — **425/425** (без регресів). Рев'ю: review APPROVED +
  devops APPROVED; Low-1/2/3 fixed, Low-4 — окремим комітом (нижче).
- **Окремий коміт 31.5.x (поза Крок 5-дельтою):** timing-flake
  `AnalyticsConsumerTests` править test-writer паралельно (деталі — у його
  коміті).
- **AGENTS.md / ADR (31.5.x, 31.4.13):** оновлено головною сесією —
  AGENTS.md (репо-мапа + рядок `ERP.ArchitectureTests`, правило міжмодульних
  викликів, Verification-команда + примітка «no Docker»); ADR 0001/0004 —
  лічильники подій/контрактів.
- **Carry-overs / follow-up:** (1) HTTP-тест `POST /api/finance/rates/refresh`
  з фейковим `INbuRateService` — кандидат на окремий мікрокоміт (ендпоінт
  раніше не був покритий HTTP-тестами); (2) повний controller-whitelist
  правила 5 («лише сервіси/валідатори») — Stage 32/34; (3) carry-overs Кроку 4
  (1)–(4) — чинні, див. вище.
- **Docs (цей крок):** план Stage 31 (чекбокси + нотатки), STATE.md,
  `README.md`/`README.ua.md` (рядок `ERP.ArchitectureTests` + границі
  enforce-яться arch-тестами), `ARCHITECTURE.md` (нотатка тест-секції +
  enforce-рядок). `ERP.API.http` — без змін (ендпоінти не змінювались).
- **Next step:** Крок 6 — версіонування API (`/api/v1/...`) + карта маршрутів
  (`Docs/Architecture/Api-Route-Ownership.md`).

### Крок 6 — Версіонування API та X-Correlation-Id (2026-12-25; production+тести+доки готові до коміту 31.6.1–31.6.8)

- **Версіонування:** усі 23 контролери `[Route("api/...")]` →
  `[Route("api/v1/...")]` (механічно; `ReorderRulesController` `Created()`
  Location → canonical `/api/v1/purchasing/reorder-rules/{id}`; 4
  XML-doc/code-коментарі → v1-шляхи). Новий `ApiVersioningMiddleware`
  переписує legacy `/api/*` → `/api/v1/*` ПЕРЕД endpoint routing:
  segment-boundary safe (`/apiary` не чіпається), `^v\d+$` passthrough
  (v2/v3 не fold-яться у v1 → 404), query string зберігається, не-/api шляхи
  (`/health`/`/metrics`/`/swagger`) чисті; у `Program.cs` явний
  `app.UseRouting()` після rewrite (піннить match-point). Аліас свідомо чинний:
  frontend (`api.service.ts` base `/api`), nginx-прокси, `ERP.API.http` і
  існуючі тести лишились на ньому (міграційний період); Stage 32+ gateway —
  маршрутизація за префіксом, згортання аліасу = видалення rewrite-шару.
- **Correlation:** `CorrelationIdMiddleware` — read/generate
  `X-Correlation-Id` (allowlist `^[A-Za-z0-9._-]{1,128}$`; oversized/invalid
  charset → GUID — security Low-1/architect L-3), echo у response, `BeginScope`
  у лог-сcope; CORS dev-policy `WithExposedHeaders` для browser-JS на :4200
  (architect L-2; same-origin nginx flow не потребує). `CorrelationContext`
  (AsyncLocal, ERP.Core — без ASP.NET coupling); stamping у `EventPublisher` на
  publish-boundary (явне значення call-site always wins; background-публікації —
  null). `IntegrationEvent.CorrelationId` init→set — чистий relaxation
  (impact CRITICAL/43 upstream — обґрунтовано architect; ADR 0004 §3 нотатка —
  architect L-4). Ordering: correlation ПЕРЕД ExceptionHandling (architect L-1).
- **Error-контракт — фіксація ДОКУМЕНТАМИ (код не змінювався):** новий
  `Docs/Architecture/Api-Route-Ownership.md` — route-map 23 контролерів
  (маршрут → майбутній сервіс; нюанс `StocksController`: write/export —
  Inventory, GET-читання — Analytics-queries over read models) + versioning +
  error-table (400/401/403/404/409×4/422-reserved/502/503/500) + correlation.
  502 = carrier error incl. carrier-down (`DeliveryApiException`) — розділення
  на 503 майбутній крок (architect M-2); 422 reserved (бізнес-правила
  map-яться на 409/400); 503 — messaging broker недоступний.
- **Тести (31.6.x, test-writer):** `ApiVersioningTests` (8: v1==alias parity,
  v2/v3 passthrough→404, `/apiary` не rewrite, bare `/api`→404 не 500,
  /metrics 200, Location v1 через alias-флоу); `CorrelationIdTests` (8: echo,
  GUID-генерація, oversized→GUID, invalid-charset×3→GUID, stamp у outbox-payload
  ItemChanged через POST create + дельта-читання journal,
  generated-GUID-when-absent); `EventPublisherCorrelationTests` (3 unit:
  ambient-fill, explicit-wins, background-null; RecordingOutbox, AsyncLocal
  ізольовано у finally). Skip-рішення: literal «null without header» хибний
  (middleware завжди ставить ambient id) — замінено generated-GUID тестом +
  unit-покриттям; PUT→POST (ItemsController без update-шляху — існуючий gap).
- **Верифікація:** білд solution 0 errors / 3 warnings (пре-існуючі);
  `dotnet test ERP.ArchitectureTests` — **96/96** (~1s); `dotnet test
  ERP.IntegrationTests` — **444/444** (425 існуючих + 19 нових, 2m33s, Docker).
  Рев'ю: **security SECURE** (🔴0 🟠0 🟡0 ⚪2), **architect APPROVED**
  (🔴0 🟠0 🟡2 ⚪4) — усі знахідки закриті в дельті або задокументовані.
- **Carry-overs / follow-up:** (1) security Low-2 (попередній, поза дельтою):
  `ExceptionHandlingMiddleware` пише сирий `ex.Message` у problem+json detail —
  generic detail у production окремим кроком; (2) carrier-down 502→503
  розділення (`DeliveryApiException` на два типи) — окремий крок, ламає 2
  зафіксовані тести; (3) каскадні публікації під час drain носять null
  correlation (відповідає задуму «background — null»; propagate через bridge
  у drain-флоу — майбутнє обговорення); (4) Mermaid-діаграма ARCHITECTURE.md
  без нових middleware — міні-синк пізніше; (5) README API-таблиці лишились на
  аліасі (свідомо, до згортання аліасу Stage 32+); (6) ItemsController без
  update-шляху (`ItemChangeType.Updated` недосяжний через HTTP — існуючий
  gap); (7) carry-overs Кроків 3/4/5 — чинні, див. вище.
- **Docs (цей крок):** `Docs/Architecture/Api-Route-Ownership.md` (новий),
  ADR 0004 §3, план Stage 31 (чекбокси Кроку 6 `[x]` + нотатки + HTML-коментар),
  `README.md`/`README.ua.md` (Middleware-рядок + versioning/correlation абзац
  після Base URL), `ARCHITECTURE.md` (new subsection «API versioning and
  correlation» у Cross-cutting + Test harness рядок), `AGENTS.md` (gotchas-
  пункт: canonical v1 + аліас + `X-Correlation-Id` + посилання на doc) —
  AGENTS оновлено головною сесією.
- **Next step:** stage-final розділи плану — «Документація та фінальна
  верифікація» (README context map, `Context-Map.md` + ADR після реалізацій,
  ARCHITECTURE-синк, ручний E2E ×5, ng test/build) і «Критерії готовності».
  Крок 6 — останній numbered-крок Stage 31: Крок 7 як окремого numbered-кроку
  у плана немає.

### План тестів — аудит покриття (2026-12-25; підготовлено як 31.6.9)

- Усі 6 чекбоксів секції «План тестів» `[x]`, zero gaps — покриття розподілене
  між наявними тестовими класами; мапа планових імен → фактичних є в
  per-checkbox-нотатках плану (тут не дублюю).
- 1 підпункт deferred до Stage 32/34 — HTTP-деградація `ICatalogReader` при
  таймауті (`HttpCatalogReader` + Polly ще не існують); нових тестів не
  знадобилось. Числа — з верифікацій Кроків 5-6: arch 96/96, integration
  444/444, білд 0/0.

### Stage 31 — закриття етапу (2026-12-25; підготовлено як 31.6.10 + 31.6.11)

- **Ручний E2E — 21/21 PASS:** живий dev-стек, хостовий API `Messaging:Mode=Dual` +
  RabbitMQ-контейнер + ЛОКАЛЬНИЙ fake-провайдер Checkbox/Ukrposhta (localhost:5099,
  BaseUrl-override через env) — нуль зовнішніх викликів до реальних ПРРО/перевізників;
  сценарії: оплата інвойсу → Paid через Sales-консьюмера, сторнування Issued —
  idempotent no-op (Paid→Void — 400), KPI дашборда ідентичні до/після reconcile,
  повний ланцюг інвойс→чек→ТТН→Shipped→CRM/purchasing без прямих посилань.
- **Фінальна верифікація дерева:** arch 96/96 (~1s), integration 444/444 (2m17s),
  білд 0 errors/3 warnings (преіснуючі), ng test 660/660 (76 файлів, Vitest),
  ng build OK.
- **Docs:** stage-final секції плану («Документація та фінальна верифікація» +
  «Критерії готовності») закриті — нотатки в плані Stage 31; README×2 —
  статус-рядки 1–31; stage-close — 31.6.11 (план/STATE/AGENTS).

## Stage 30 — RabbitMQ + MassTransit event bus

### Крок 1 — RabbitMQ infrastructure (2026-12-21, committed 30.1.1–30.1.2)

- **Compose (`docker-compose.yml`):** `rabbitmq` service after `erp_db` —
  `rabbitmq:4-management-alpine`, container `erp_rabbitmq`, `RABBITMQ_DEFAULT_USER=erp`,
  `RABBITMQ_DEFAULT_PASS=${RABBITMQ_PASSWORD:-erp_dev_password}` (same dev-fallback
  pattern as `JWT_SECRET`/`GRAFANA_ADMIN_PASSWORD`), vhost `/`; loopback-only ports
  `127.0.0.1:5672` (AMQP) and `127.0.0.1:15672` (Management UI) per the Stage 29
  convention (the plan's snippet had bare ports); healthcheck
  `rabbitmq-diagnostics -q ping` (10 s / 5 s / 10 retries); `rabbitmqdata` volume.
  No `depends_on` from `erp_api` yet — nothing connects until MassTransit lands in
  Крок 3 (deliberate; the API must not gain a broker dependency it cannot use).
- **Config:** `RabbitMq` section in `appsettings.json` after `Outbox` (Host
  localhost, Port 5672, VirtualHost `/`, Username erp, Password `""` per the repo's
  empty-secret convention, PrefetchCount 16, RetryLimit 5, Enabled true); user
  secret `RabbitMq:Password = erp_dev_password` set in ERP.API (synced with the
  compose default). Nothing reads the section yet — the consumer appears in Крок 3.
- **Secrets hygiene:** `.env` was NOT git-ignored before (a gap — the Stage 29
  README already told users to override settings via a `.env` file); added to
  `.gitignore`, plus a new `.env.example` documenting the three compose overrides
  (`JWT_SECRET`, `GRAFANA_ADMIN_PASSWORD`, `RABBITMQ_PASSWORD`) with their dev
  defaults. `.env` was already covered by both `.dockerignore`s (Stage 29).
- **Docs:** README.md + README.ua.md — repo-map line (`erp_rabbitmq`),
  prerequisites, §7 (`docker compose up -d` comment lists `erp_rabbitmq`; new
  RabbitMQ bullet: Management UI `erp`/`erp_dev_password`, AMQP 5672, broker-only
  volume reset via `docker volume rm modularerp_rabbitmqdata`, full reset
  `docker compose down -v`).
- **Verification (live):** `docker compose config` OK (interpolation resolves to
  the dev default); `docker compose up -d rabbitmq` → healthy in ~10 s;
  `rabbitmq-diagnostics -q ping` exit 0; Management UI `http://localhost:15672/`
  → HTTP 200; `rabbitmqctl list_users` → `erp [administrator]`; `list_vhosts` →
  `/`; AMQP TCP from the host OK; full stack `docker compose ps` → 7 services
  running (`erp_postgres_db` + `erp_rabbitmq` healthy, the rest running).
- **Post-review (verdict APPROVED, 🔴0/🟠0/🟡1/⚪4):** addressed — AGENTS.md stack
  description now lists `erp_rabbitmq` (5672/15672, inert until Крок 3); the plan's
  ARCHITECTURE.md checkbox widened to the «Deployment and CI» listings (broker,
  `RABBITMQ_PASSWORD`, `.env`); §7 headings → «(Stage 29 + 30)»; the `down -v`
  volume list includes RabbitMQ; UA wording fixed («Ще ніщо не публікує…»).
  Carried to Крок 3 (review note): the `RabbitMq` appsettings section overlaps the
  planned `MessagingOptions` — decide the binding shape so these keys never have
  two sources of truth.
- **Next step:** commit 30.1.1–30.1.2, then Крок 2 — `ERP.Contracts` project
  (integration-event contracts, no EF/MediatR dependencies).

### Крок 2 — ERP.Contracts project (2026-12-21, committed 30.2.1–30.2.4)

- **New project `ERP.Contracts`** (net10.0, in `ModuloERP.slnx` after ERP.Core):
  zero PackageReference/ProjectReference — no EF/MediatR/MassTransit per the plan
  rule (not even System.Text.Json — the bus library brings serialization in
  Крок 3). `dotnet build ModuloERP.slnx` — 0 errors (the 3 pre-existing
  IntegrationTests warnings untouched).
- **Base envelope `Common/IntegrationEvent`** per the plan snippet (MessageId,
  OccurredAt, CorrelationId?, CausationId?). Decision: legacy domain timestamps
  (CancelledAt/PaidAt/IssuedAt/ChangedAt/ReceivedAt/RegisteredAt/CreatedAt) map
  onto the base OccurredAt — one fact time, no publisher/consumer drift; noted
  for Stage 31 (its PaidAt/VoidedAt sketch maps the same way, documented in the
  InvoicePaid/Voided XML docs). Versioning rule fixed in the base class XML docs.
- **16 contracts + OrderLineSnapshot DTO + 2 enums in 6 context namespaces** (Common/Core/
  Inventory/Sales/Finance/Purchasing — no Analytics folder: per the roadmap
  catalog Analytics only consumes). All 9 legacy `ERP.Core/Events` events mapped:
  ItemChanged, StockLevelChanged, WarehouseChanged (included despite the roadmap
  catalog omission — the Analytics projections depend on it), OrderCreated →
  OrderSubmitted, OrderCommitted (full payload; legacy CustomerInfo kept with an
  XML-doc note), OrderCancelledEvent + OrderCancelledCommittedEvent merged into
  one post-commit OrderCancelledIntegrationEvent (both consumer sets covered),
  OrderStatusChangedCommitted → OrderStatusChanged, PurchaseOrderReceived.
  New-from-catalog: StockReserved/StockReservationFailed (saga — Stage 33),
  PaymentStatusChanged, CustomerRegistered, StockMovementRecorded (StockMovement
  projection fields; Type as string), InvoiceIssued (Invoice subset), InvoicePaid/
  InvoiceVoided (payloads per the Stage 31 plan). DTOs: OrderLineSnapshot
  (superset of OrderStockItem/OrderInvoiceItem — one snapshot for three Sales
  events), PurchaseOrderReceivedItem (legacy mirror); enums ItemChangeType/
  WarehouseChangeType mirror the legacy ones. Statuses/types travel as strings
  (legacy convention — no module enum leaks across the boundary).
- **ProjectReferences deferred on purpose** to the first consumers (Крок 3
  `ERP.Messaging`; Кроки 4–6 publishing/consuming modules) — nothing imports the
  contracts yet; cycles are impossible by construction (Contracts references
  nothing).
- **Next step:** commit 30.2.1–30.2.4, then Крок 3 — `ERP.Messaging`. Carry-over
  for Крок 3/4 (review note): the root `Dockerfile` restore-cache COPY list must
  gain `ERP.Contracts/ERP.Contracts.csproj` when the first ProjectReference to
  Contracts appears — otherwise `dotnet restore ERP.API` inside the image build
  breaks on the missing project file.
- **Post-review (verdict APPROVED, 🔴0/🟠0/🟡3/⚪4):** addressed — Current work
  count 15→16; `OrderCommitted` doc: OccurredAt = commit moment, legacy CreatedAt
  intentionally absent (creation moment lives in `OrderSubmitted`); consumer lists
  in InvoicePaid/Voided, PurchaseOrderReceived, StockReserved/Failed XML docs
  aligned with the roadmap catalog (indirect chain via PaymentStatusChanged named);
  base-envelope timestamp list reworded (legacy events AND planned contracts);
  `OrderLineSnapshot` — «fill at publish time»; roadmap catalog gained the
  `WarehouseChangedIntegrationEvent` row. Dockerfile COPY carry-over noted above.

### Крок 3 — ERP.Messaging bus library (2026-12-21, committed 30.3.1–30.3.3)

- **New project `ERP.Messaging`** (net10.0, in `ModuloERP.slnx` after
  ERP.Contracts): MassTransit pinned to **8.5.13** — the last Apache-2.0 line:
  9.x NuGet packages ship under the commercial Massient license
  (massient.com/license, subscription fees; nuspec-verified), while 8.5.13 is
  Apache-2.0 and already depends on EF Core Relational ≥ 10.0.16 — NuGet
  unification lifts the whole ERP.API graph to EF 10.0.16 (project.assets.json-
  verified; patch-level, tests green; explicit pinning of the EF stack is a
  separate chore decision) — and RabbitMQ.Client 7.3.0 (same as 9.x). The repo has no
  `Directory.Packages.props` (Крок 2 finding) → versions pinned in the csproj.
  `ProjectReference` to `ERP.Contracts` per the Крок 2 note (first consumer);
  the first `using` lands in Крок 4.
- **`AddErpMessaging(IServiceCollection, IConfiguration)`** binds both option
  sections and registers MassTransit + RabbitMQ only when `Messaging:Mode !=
  InProcess` and `RabbitMq:Enabled` — the committed default (InProcess) leaves
  the MediatR-only flow and the integration tests untouched. Bus config per the
  plan snippet: kebab-case queue formatter with the `erp-api` service prefix
  (`SetEndpointNameFormatter` — 8.5.13's `SetKebabCaseEndpointNameFormatter`
  has no formatter overload), Host/PrefetchCount, exponential retry
  (RabbitMq:RetryLimit), ConfigureEndpoints. `AddConsumers` deferred to Крок 5:
  MassTransit 8.5.13 allows a single `AddMassTransit` call per container (a
  second throws `ConfigurationException`, verified against the v8.5.13 tag), so
  module consumer assemblies register inside that one call — the mechanism (a
  `params Assembly[]` parameter or a contributor pattern) is decided there.
- **Options split (Крок 1 review carry-over resolved):** `MessagingOptions`
  (new `Messaging` appsettings section) = `Mode` (InProcess/Broker/Dual,
  default InProcess) + `OutboxEnabled` (consumed in Крок 4); `RabbitMqOptions`
  keeps the committed `RabbitMq` section. `RabbitMq:Enabled` is the kill
  switch forcing InProcess regardless of Mode — one knob, one home.
- **Broker readiness check:** MassTransit has no `UseHealthChecks` method, but
  `AddMassTransit` auto-registers a built-in `BusHealthCheck` (bus/endpoint
  state; at Mode=Broker `/health` gains that entry automatically) → the active
  AMQP probe was chosen because the built-in check does not verify a fresh
  broker connection (acceptance: broker stopped → `/health/ready` unhealthy):
  `RabbitMqHealthCheck` (IHealthCheck) opens a short-lived AMQP connection
  (5 s timeout, Ukrainian descriptions) via RabbitMQ.Client; registered only
  with the bus enabled; the `/health/ready` predicate in HealthChecksExtension
  gained the `rabbitmq` clause (InProcess deployments stay db-only).
- **Wiring:** `Program.cs` calls `AddErpMessaging(builder.Configuration)`;
  ERP.API references ERP.Messaging; the Dockerfile restore-cache COPY list
  gained `ERP.Contracts` + `ERP.Messaging` csproj lines (Крок 2 carry-over
  resolved — the first ProjectReference to Contracts landed here); appsettings
  gained the `Messaging` section.
- **Deferred with evidence (plan notes):** exchange convention
  `erp.{context}.{event}` → Крок 4 (first publisher; topology API verified
  against the compiler + Management UI); metrics → Крок 7 (stable
  MassTransit.Prometheus 8.1.3 is tied to an older MT minor + prometheus-net 6;
  no broker in tests until Testcontainers.RabbitMq).
- **Verification:** `dotnet build ModuloERP.slnx` — 0 errors; `dotnet test
  ERP.IntegrationTests` — **350/350 green** (InProcess default = zero behaviour
  change); live bus check with `Messaging__Mode=Broker`: the host API logged
  "Bus started: rabbitmq://localhost/" and `/health/ready` returned Healthy
  with both `db` and `rabbitmq` entries healthy.
- **Carry-overs:** (a) optional micro-test «InProcess default → no `IBus` in DI
  and no `rabbitmq` health check» (broker-path tests otherwise land in Крок 7's
  Testcontainers.RabbitMq); (b) consider explicitly pinning the EF package
  stack to 10.0.16 (unified via MassTransit.EntityFrameworkCore).
- **Post-review (verdict CHANGES REQUESTED → all addressed before commit):**
  H1 false compose claim fixed (XML-doc + plan + STATE); M1 health note reworded
  (built-in BusHealthCheck side effect documented); M2 EF unification fact
  recorded (partially closed in Крок 4 — see below); N1 caller-cancellation
  rethrow added; N2 port validation; N3 csproj comment for
  MassTransit.EntityFrameworkCore; N4 typo; N5 cross-reference note in the
  Крок 4 section (`Outbox:Enabled` vs `Messaging:OutboxEnabled`).
- **Next step:** commit 30.3.x, then Крок 4 — outbox → bus outbox.

### Крок 4 — Outbox → bus outbox (2026-12-21, committed 30.4.1–30.4.7)

- **Ключові знахідки (MT 8.5.13, перевірені за вихідним кодом v8.5.13):**
  (1) `UseBusOutbox()` реєструє `ReplaceScoped<IScopedBusContextProvider<IBus>, …>`
  = `services.Replace` (видаляє ВСІ попередні дескриптори) → на один bus
  лишається ОДИН контекст-перехоплювач, per-context atomic publish неможний;
  (2) `EntityFrameworkScopedBusContext.AddSend` лише ТРЕКІТЬ `OutboxState`/
  `OutboxMessage` — збереження тільки через `SaveChangesAsync`, post-commit
  публікація без нього губить повідомлення при disposal scope;
  (3) консьюмери з'являються у Кроці 5 (`IConsumer<TIntegrationEvent>`), а
  поточні виклики публікують legacy-типи — перемикання `IOutbox` на bus у
  Кроці 4 втратило б бічні ефекти. Наслідок: пункт 2 плану (EnqueueAsync →
  IPublishEndpoint усередині транзакції) **відкладено до Кроку 6** (нотатка
  у плані + крос-референс у розділі Кроку 6 з Kandidataми архітектури).
- **Сутності + міграції:** `modelBuilder.AddTransactionalOutboxEntities()` в
  OnModelCreating п'яти контекстів (Core/Sales/Inventory/Finance/Purchasing;
  Purchasing додано — `PurchaseOrderService` публікує `PurchaseOrderReceived`;
  Finance лишено — споживачі Кроку 5 потребують таблиць) + міграції
  `AddMassTransitOutbox` для кожного (PascalCase, FK+індекси, схеми
  контекстів). Застосовано до dev-БД (`erp_postgres_db`/`modulo_erp_db`) —
  15 таблиць перевірено через information_schema.
- **Host wiring:** `Program.cs` → `builder.ConfigureMessaging()` (новий
  `ERP.API/Extensions/MessagingExtension.cs`): status-сервіс безумовно;
  scaffolding `AddEntityFrameworkOutbox<T>` + `UsePostgres(false)` для п'яти
  контекстів gated `Messaging:OutboxEnabled` (default false) — БЕЗ
  `UseBusOutbox` (відкладено); `AddErpMessaging` accepting
  `params Action<IBusRegistrationConfigurator>[]` (ліміт: один
  `AddMassTransit` на контейнер). Stage 23 `Outbox` — єдиний `IOutbox` в
  усіх режимах (реєстрацію повернуто в `CoreExtension`).
- **Status endpoint:** `OutboxStatusDto.Contexts` — масив
  `{ context, pending, failed, lastProcessedAt }` для п'яти контекстів;
  `BusOutboxStatusService` (`ERP.API/Services/` — ERP.Core не бачить
  контексти модулів). Семантика за `BusOutboxDeliveryService` (v8.5.13):
  доставлені рядки видаляються → pending = всі remaining; failed =
  `SequenceNumber <= OutboxState.LastSequenceNumber` (рядки НИЖЧЕ курсора,
  що не відправлені — на практиці skip при `DestinationAddress == null`;
  классичний send fault лишається НАД курсором і ретраїться → pending);
  lastProcessedAt = max `Delivered` (зазвичай null — доставлені outboxи
  очищаються).
- **Тести:** `OutboxBusRollbackTests` — bare host (`UsingInMemory` + власний
  `UseBusOutbox`; TestFixture.ConnectionString — публічний property):
  публікація в транзакції `SalesDbContext` → рядок видимий усередині
  транзакції (позитивний контроль) → rollback → зник; брокер не потрібен.
  `OutboxAdminTests.Status_IncludesPerContextBusOutboxCounters` — HTTP-форма.
  **352/352 green** (базові 350 + 2 нові).
- **EF unification (M2 carry-over, частково закрито):**
  `MassTransit.EntityFrameworkCore` 8.5.13 вимагає EF Relational ≥10.0.16
  (NU1605) → піднято до 10.0.16: ERP.Core (EntityFrameworkCore,
  EntityFrameworkCore.Relational, Configuration.Abstractions/Binder,
  Hosting.Abstractions, Logging.Abstractions), ERP.Modules.Analytics
  (EntityFrameworkCore), ERP.Messaging (Configuration.Binder). Залишок
  10.0.12 — build-time Design + AspNetCore-пакети та
  Options.ConfigurationExtensions у ERP.Messaging (NU1605 не дають).
- **Пакети/граф:** `MassTransit.EntityFrameworkCore` перенесено з
  ERP.Messaging (там не використовується) у ERP.API (прямий споживач
  `AddEntityFrameworkOutbox`); модульні csprojи referencing-ують його
  безпосередньо для сутностей; ERP.Messaging більше не ссилується на
  ERP.Core (місток BusOutbox скасовано разом з відкладенням пункту 2).
- **Carry-overs:** (a) Крок 6 — публікації всередину транзакцій + рішення
  per-context atomic architecture (крос-референс у плані); (b) Крок 5 —
  consumer inbox/outbox на цих таблицях + `AddConsumers` в один
  `AddMassTransit`; (c) Крок 3 carry-over (a) — InProcess-мікротест досі
  відкритий; (d) exchange-конвенція `erp.{context}.{event}` — залишається
  за Кроком 6 (перший реальний публікацій через bus).
- **Увага (stale dev-БД):** status-сервіс реєструється безумовно і запитує
  5 нових таблиць → на dev-БД без застосованих `AddMassTransitOutbox`
  міграцій `GET /api/core/outbox/status` дасть 42703/500 навіть в
  InProcess-режимі (dev-БД не мігрується автоматично — AGENTS.md). Цю
  сесію застосовано; колегам — перечитати міграційні команди з AGENTS.md.
- **Post-review (verdict APPROVED, all findings addressed):** 🟡 `failed`
  semantics corrected in the XML-doc and notes (send fault stays above the
  cursor → pending; failed = rows skipped below it, e.g.
  `DestinationAddress == null`); ⚪ stale comments fixed (MessagingExtensions
  class-doc, MessagingOptions, outbox.models.ts), ERP.Core.csproj BOM
  restored, M2 note completed (Options.ConfigurationExtensions),
  stale-dev-DB caveat documented above.
- **Next step:** Крок 5 — Inbox та ідемпотентність консьюмерів.

### Крок 5 — Inbox та ідемпотентність консьюмерів (2026-12-21, committed 30.5.1–30.5.8)

User-approved scope: the «13 — live-parity» option = **14 consumers** (the label
was a miscount; the description governs): Finance 2 (invoice + fiscal receipt),
Inventory 2 (PO receipt + cancellation return), Analytics 7, CRM 2, Delivery 1.
Three deferrals approved: (1) Inventory stock-decrement consumer → Крок 6 tail +
Stage 33 reservation saga (post-commit loses the in-tx atomicity; contract doc
assigns the reservation to OrderSubmitted); (2) MT inbox endpoint-wiring
(`UseEntityFrameworkOutbox<TDbContext>` per endpoint) → Крок 7 (generic observer
conflicts with auto `ConfigureEndpoints`; business-level dedup is Крок 5's
active layer); (3) `InvoicePaid`/`InvoiceVoided` consumers → Stage 31 (nobody
publishes them; contract docs assign the Sales consumer to Stage 31). Finance
OrderCancelled consumer excluded: the legacy handler is a deliberate no-op
(invoice void = explicit user action — contract-doc wording is target-state,
not parity).

- **5 shared services** (handler logic moved; the handlers became thin delegates
  so the legacy MediatR path and the broker path share ONE implementation —
  handler removal lands in Крок 6 with Mode=Broker): Inventory
  `IStockReceiptService` (+`StockReceiptLine`) / `IStockReturnService`
  (+`StockReturnLine`); Finance `IInvoiceCreationService` (+`InvoiceCreationData`/
  `InvoiceCreationLine`); CRM `IOrderEventService` (ApplyCommittedAsync /
  ApplyStatusChangedAsync); Delivery `IShipmentStatusService`. Line records live
  in the interface files (Inventory's `DTOs/` folder is for HTTP DTOs).
  Registration: InventoryExtension ×2, FinanceExtension ×1, CrmExtension ×1,
  DeliveryExtension ×1 (all AddScoped).
- **StockReturnService — two additions over the legacy handler:** Reference
  `ORD-{orderId}` dedup checked BEFORE the warehouse check, and lines merged per
  ItemId with summed quantities — the unique `(Reference, ItemId)` index allows
  one movement per item per document and the Sales validator does not forbid
  duplicate ItemId lines. Missing warehouse → `KeyNotFoundException` propagates
  (approved deviation: the legacy in-transaction path rolled the Sales
  cancellation back with 404; a post-commit consumer cannot).
  `StockReceiptService` mirrors the PO handler exactly (latent unique-violation
  on duplicate PO lines = carry-over). Error policies mirror the handlers:
  CRM/Analytics/Finance-invoice catch+log warning (reconcile / `/sync` repair);
  Finance-fiscal/Delivery/Inventory rethrow → MT retry → DLQ.
- **14 consumers** in module `Consumers/` folders, class names module-prefixed
  (verified against `KebabCaseEndpointNameFormatter` v8.5.13: the endpoint name
  comes from the simple type name minus "Consumer" → `Finance.OrderCommittedConsumer`
  and `Crm.OrderCommittedConsumer` would share queue `erp-api-order-committed`):
  InventoryPurchaseOrderReceived, InventoryOrderCancelled, FinanceOrderCommitted,
  FinanceOrderStatusChanged (fiscal: no service — `Enum.TryParse<OrderStatus>`
  guard + `IFiscalService.IssueReceiptAsync`, log line parity with the handler),
  AnalyticsItemChanged / WarehouseChanged / StockLevelChanged /
  PurchaseOrderReceived / OrderCommitted / OrderCancelled / OrderStatusChanged
  (direct `IReadModelProjector` calls, no in-process queue — the broker already
  provides the async hop + retry; movements drain where the handler drains:
  always except OrderStatusChanged, which drains only on Cancelled),
  CrmOrderCommitted, CrmOrderStatusChanged, DeliveryOrderStatusChanged.
  XML-doc per consumer: event, side effects, idempotency key, error policy.
- **Registration:** `ConfigureMessaging` adds `AddConsumers([5 module
  AssemblyMarker assemblies])` gated on `busEnabled` only (NOT `OutboxEnabled` —
  consumers-only, separate kill-switch); class doc gained the Крок 5 paragraph.
- **Tests (19):** `ConsumerHarnessSupport` (`AddMassTransitTestHarness` +
  `TextWriter.Null` + in-memory transport; harness API verified against the
  v8.5.13 source: overload signature, `ITestHarness.Start()`/`Bus`,
  `ContainerTestHarness` disposable via the root provider) + 5 files —
  InventoryConsumerTests (6), FinanceConsumerTests (3), CrmConsumerTests (3),
  DeliveryConsumerTests (2), AnalyticsConsumerTests (5) — on the TestFixture
  container. Single delivery goes through the harness bus; idempotency replays
  go through the shared services (the exact consumer code path — deterministic);
  the fiscal consumer runs against a recording `IFiscalService` stub (never the
  real ПРРО). The test csproj gained an explicit MassTransit 8.5.13
  PackageReference (in 8.5.13 the harness types ship in the main MassTransit
  package — no separate MassTransit.Testing package exists in the graph; the
  package also arrives transitively via ERP.API → ERP.Messaging; pinned to the
  same version as ERP.Messaging).
- **Verification:** solution build 0 errors; focused consumer tests 19/19; full
  backend suite **371/371** (baseline 352 + 19). Frontend untouched.
- **Carry-overs:** (a) Inventory stock-decrement consumer → Крок 6 tail +
  Stage 33; (b) MT inbox per endpoint → Крок 7; (c) InvoicePaid/Voided →
  Stage 31; (d) duplicate-PO-line merge in StockReceiptService → when
  Stage 33/34 touches Purchasing; (e) dedup-вікно legacy NULL-Reference
  рухів: замовлення, скасовані ДО цього деплою, мають повернення стоку без
  Reference — якщо Крок 6 коли-небудь реплеїв old cancellation-факти у
  брокер-споживача, дедуп `ORD-{orderId}` їх не побачить (подвійне
  повернення); рішення — backfill-міграція Reference для legacy-рухів або
  свідомий skip реплею — ухвалити в Кроці 6 (крос-нотатка там); (f)
  опційно: прокинути CancellationToken у сигнатури `IReadModelProjector`
  (токен приймає лише `ProjectPendingMovementsAsync`; існуючий формат —
  legacy-хендлери не передавали токен взагалі, не регресія) — при
  наступному дотику до Analytics.
- **Post-review (2 раунди, обидва APPROVED):** раунд 1 (🔴0/🟠0/🟡1/⚪1) — addressed — обидва
  CRM-споживачі тепер rethrow-ять `OperationCanceledException` (parity з
  legacy-делегатами; catch-all проковтнув би cancellation → message
  ack-нувся непобробленим); формулювання csproj/STATE про пакет harness
  виправлені (типи ITestHarness/AddMassTransitTestHarness входять у
  основний MassTransit 8.5.13 — окремого MassTransit.Testing у графі немає).
  Раунд 2 (🔴0/🟠0/🟡0/⚪1, свіжий незалежний прохід) — addressed: XML-doc
  `IShipmentStatusService` виправлено (невідомий статус мовчки пропускається,
  parity з легасі-хендлером — doc хибно стверджував «logged»). Mirror-точність
  усіх 5 сервісів з git-оригіналами, мапінг контрактів, ідемпотентність/race,
  транзакції, CancellationToken, DI, drain-паритет, тести та доку — перевірені
  без зауважень.
- **Next step:** committed 30.5.1–30.5.8; Крок 6 dual-publish landed
  2026-12-22 (see below).

### Крок 6 — Перехідний режим (dual-publish) (2026-12-22, committed 30.6.1–30.6.8)

User-approved commit split 30.6.1–30.6.8 with the review subagent at the end of
the series. Five architecture decisions approved before implementation:

- **D1** — Stage 23 journal stays the single durable outbox in every mode:
  `IEventPublisher` is mode-independent (always journals the contract — one
  journal format); delivery branches in `OutboxProcessor` (legacy rows →
  MediatR unchanged, backward compat with rows written before the publisher
  migration; contract rows → `IOutboxContractDispatcher`). MT per-context
  bus-outbox tables stay dormant until Stage 33+; in-tx atomic publish
  deferred to the same point (closes the Крок 4 tail a+b).
- **D2** — soft guard in `StockReturnService`: dedup also matches the legacy
  signature (`Reference == null && Inbound && TargetWarehouseId == null &&
  SourceWarehouseId == склад && CreatedBy == "Замовлення #{orderId}"`); no
  backfill migration; removable after Stage 33+ (closes the Крок 5 tail b).
- **D3** — `OrderSubmittedIntegrationEvent` published post-commit from
  `CreateOrderAsync`; bridge mapping = intentional no-op (bus-only fact for
  the Stage 33 saga); in-transaction `OrderCreatedEvent`/`OrderCancelledEvent`
  stay on raw MediatR (rollback coupling).
- **D4** — migrated Core (×1), Inventory (×2), Sales (×3 + OrderSubmitted),
  Purchasing (×1 — added to the plan's context list); Finance/CRM have no
  publishers (N/A).
- **D5** — Mode=Broker switchover + cross-context handler removal = follow-up
  AFTER Крок 7; switchover checklist lives in the plan.

- **30.6.1** (`92b25f3`): `ERP.Core/Messaging/` — `IEventPublisher`/
  `EventPublisher` (journals via `IOutbox`), `IIntegrationEventBridge`/
  `IntegrationEventBridge` (7 mappings + documented deviations),
  `IOutboxContractDispatcher`/`BridgeOutboxContractDispatcher`; ERP.Core →
  ERP.Contracts reference; `CoreExtension` registrations (publisher scoped,
  bridge singleton).
- **30.6.2** (`047cf89`): `OutboxProcessor` splits rows on the stored type
  (`TryDeserializeContract`; the legacy path is untouched; an unresolvable
  type still fails loudly — retry + Admin, never a silent drop);
  `BusOutboxContractDispatcher` (`IPublishEndpoint.Publish(object, Type, ct)`
  — signature verified against the 8.5.13 abstractions) and
  `DualOutboxContractDispatcher` (MediatR half first, then bus; the retry
  contract is the Крок 5 business-level idempotency); `MessagingExtension`
  registers the right dispatcher per effective mode (kill-switch semantics:
  `Mode != InProcess && RabbitMq:Enabled`); ERP.Messaging → ERP.Core
  reference (one-directional).
- **30.6.3–30.6.5** (`9e7f9b9`, `a058d63`, `c3bfe46`): publish-point
  migration — Catalog ×1, Inventory ×2, Purchasing ×1 (+ D2 guard + test),
  Sales ×3 + the new OrderSubmitted fact. Every call site keeps its
  try/catch + warning-log repair pattern; Sales row-type assertions moved to
  the contract names in the same commit (green tree per commit); direct
  `EnqueueAsync` tests stay as legacy back-compat checks. Explicit
  ERP.Contracts references added to the Sales/Purchasing csprojs.
- **30.6.6** (`714c0a1`): broker-side audit — `BrokerAuditLog`
  (`[Audit] Publishing … to broker` with MessageId/CorrelationId/TraceId,
  Activity fallback «—»); Dual audit lines land in execution order;
  `AuditNotificationPublisher` doc records the scope split (it only ever sees
  the MediatR half). detect-changes flagged a critical risk — the known
  `DispatchAsync` name-collision artifact (Delivery/Fiscal flows share the
  method name); text search confirmed the dispatchers are referenced only by
  their DI registration.
- **30.6.7** (`cc58afa`): tests — `IntegrationEventBridgeTests` (9: field-by-
  field fidelity + documented deviations + visible retryable errors on
  unknown enum values; pure unit), `ContractDispatcherTests` (3: InProcess
  fixture host resolves the Core bridge; Broker reaches the bus with no
  MediatR in the container; Dual runs both halves while a bus-only fact
  reaches only the bus — in-memory harness, Крок 5 pattern),
  `OutboxEnqueueTests` journal fidelity (row type = contract CLR name,
  payload round-trips through the contract shape). Full backend suite
  **385/385** (baseline 371 + 14 new).
- **Review (verdict APPROVED, 🔴0/🟠0/🟡0/⚪2):** both lows are docs hygiene —
  the plan item-4 checkbox/note (addressed by this docs commit) and the
  STATE.md Крок 6 section (this section). D1–D5 conformance, bridge fidelity
  vs legacy payloads, mode/kill-switch semantics, legacy-row backward compat,
  audit correlation, Dual double-execution idempotency and test assertions
  verified without findings.
- **Carry-overs:** (a) Mode=Broker switchover + cross-context handler removal
  → after Крок 7 (D5 checklist in the plan; note: after handler removal
  InProcess ceases to be a valid fallback); (b) in-tx atomic publish /
  composite scoped bus context → Stage 33+ (D1); (c) D2 guard removal →
  after Stage 33+; (d) NU1903 (`Microsoft.Bcl.Cryptography` 10.0.2 via
  `MassTransit.EntityFrameworkCore` 8.5.13) — pre-existing since Крок 4,
  explicit pin vs suppression still undecided; (e) detect-changes
  name-collision artifacts (`DispatchAsync`, `CreateOrder_*` prefixes inflate
  risk) — re-run + targeted text search is the established procedure.
- **Next step:** Крок 7 — retry/DLQ (plan), then Крок 8 frontend (optional).

### Крок 7 — Помилки, retry, DLQ (2026-12-22, committed 30.7.1–30.7.6)

User-approved commit split 30.7.1–30.7.6 with the review subagent at the end of
the series. Four architecture decisions approved before implementation:

- **D1** — single unified retry: `IRetryConfigurator` holds one policy slot
  (each Immediate/Exponential/Intervals call replaces the previous one —
  verified against v8.5.13), so the plan's immediate + exponential phases
  collapse into one `Intervals` array (`RabbitMqOptions.RetryIntervalsMs`
  default 100/300/500/1000…16000 = 8 retries → `_error`). `RetryLimit` removed.
- **D2** — queue/DLQ reads via the Management HTTP API (15672, same AMQP
  credentials); replay/discard via AMQP `basic.get` scan (FIFO, no random
  access by id; the peek is non-destructive — unacked hold + requeue in finally).
- **D3** — circuit breaker + per-message timeout as configurable knobs
  (conservative defaults; the CB rethrows onto the retry/_error path — the
  primary DLQ path stays retry → `_error`).
- **D4** — all four broker test classes land in Крок 7 via
  Testcontainers.RabbitMq, unique queue prefix per test class
  (`RabbitMqOptions.ServiceName` knob, default `erp-api`).

- **30.7.1**: `RabbitMqOptions` rewritten (removed `RetryLimit`; added
  `ManagementPort`, `RetryIntervalsMs`, `CircuitBreaker*`,
  `ConsumerTimeoutSeconds`; later `ServiceName`); `MessagingExtensions`
  unified retry + CB + timeout; `appsettings.json` RabbitMq section.
- **30.7.2**: `ERP.Messaging/Admin/` — `IMessagingAdminService` +
  `MessagingAdminService` (Management API queue reads; AMQP peek/replay/
  discard; broker-failure guard `GuardAsync`/`IsBrokerFailure` →
  `MessagingUnavailableException`) + DTOs (`QueueSnapshotDto`,
  `DlqMessageDto` with `MessageType`/`RoutingKey`).
- **30.7.3**: `MessagingController` — 4 Admin-only endpoints
  (`api/core/messaging`: queues, dlq?queue=, dlq/{id}/replay, dlq/{id}/discard)
  with Ukrainian 400/404/503 texts; `IMessagingAdminService` registered
  Singleton unconditionally (InProcess gets an honest broker-unreachable 503,
  not a missing-service 500); `ExceptionHandlingMiddleware` maps the new
  exception type.
- **30.7.4**: docs — plan checklist + implementation comment; README API
  table + 4 messaging endpoint rows; `ERP.API.http` examples.
- **30.7.5–30.7.6 tests (10)**: `TestFixture` composes a shared RabbitMQ
  container (`rabbitmq:4-management-alpine`; the management port needs
  `WithPortBinding(15672, assignRandomHostPort: true)` — the 4.16.0
  (hostPort, containerPort) overload has the arguments the other way around);
  `MessagingTestSupport` (broker factory builder mirroring the TestFixture
  hermetic config, outbox drain, admin-service factory, `WaitUntilAsync`
  polling, sale-context seeding, journaled-contract loading);
  `MessagingRetryTests` (3 — standalone bus + dedicated `FlakyConsumer`,
  because production consumers swallow errors by design; replay/discard
  through the production admin service); `MessagingPublishTests` (3 —
  standalone capture bus on `OrderSubmittedIntegrationEvent`, the one order
  fact without a production consumer; InProcess negative case);
  `MessagingConsumeTests` (3 — invoice exactly once + redelivery idempotency
  via `Invoices.OrderId` / the `ORD-{orderId}` Reference; redelivery =
  re-publishing the journaled contract with the same MessageId);
  `MessagingHealthTests` (1 — dedicated container stop/start cycle around
  `/health/ready` probes).
- **Findings (broker tests)**: (1) MT wraps top-level messages in an envelope
  — the contract `messageId` (camelCase) lives in the nested `message` object
  while the AMQP `MessageId` property is the transport id →
  `ExtractMessageId` prefers the nested contract id; `ResolveMessageType`
  strips the `urn:message:` prefix from the envelope `messageType`.
  (2) The type-exchange convention is `{Namespace}:{TypeName}` fanout
  (empty routing key — asserted). (3) MT's `{queue}_error` queue is declared
  lazily by the broker on the first dead-letter → waits poll the Management
  API for its existence before the first `basic.get` (404 faults the channel).
  (4) Testcontainers reassigns the random host ports on container restart →
  the health test rebuilds its factory against the new endpoint.
  (5) Per-entry health status is the `HealthStatus` name (`Unhealthy`), not
  the Management UI vocabulary (`Down`/`Up`). (6) `ConsumeContext.RoutingKey`
  is a `RoutingKeyExtensions` method — call it as `context.RoutingKey()`.
- **Verification:** full backend suite **395/395** (baseline 385 + 10 new
  broker tests); the InProcess default is untouched (the fixture broker sits
  idle for the existing suites).
- **Review:** subagent verdict **APPROVED** (🔴 0, 🟠 0, 🟡 2, ⚪ 4) — all
  findings addressed before committing: (1) `ExceptionHandlingMiddleware`
  gained a defense-in-depth 503 arm for `MessagingUnavailableException` (the
  controller stays the primary mapper with the Ukrainian text); (2) compose
  `erp_api` gets `RabbitMq__Host=erp_rabbitmq` + `RabbitMq__Password` so the
  Admin endpoints work on the containerized dev stack (stale compose comment
  updated too — `docker-compose.yml` joins the 30.7.1 config slice); (3) knob
  validation moved before the bus-enabled early return and extended
  (`ManagementPort` range, non-empty non-negative `RetryIntervalsMs`) — the
  admin service reads these options in every mode; (4) the finally requeue now
  uses `CancellationToken.None` (a client disconnect can't skip the cleanup or
  mask the original exception; the broker requeues unacked deliveries on
  channel close anyway); (5) stale «inbox dedup lands in Крок 7» comments
  corrected to «deferred to Stage 33+»; (6) plan-comment typo fixed. Suite
  re-run after the fixes: **395/395**.
- **Carry-overs:** (a) MT inbox dedup per endpoint NOT wired — the
  `finance.InboxState` table exists from the migration but is unused; Крок 5's
  business-level idempotency is the active layer and the consume tests pin
  exactly that contract → Stage 33+; (b) Mode=Broker switchover + handler
  removal after Крок 7 (D5 checklist in the plan); (c) NU1903
  (`Microsoft.Bcl.Cryptography` 10.0.2) still undecided; (d) Крок 8 frontend
  DLQ page optional.
- **Next step:** none — development paused by the user (2026-12-22).
  Resume options: Крок 8 (optional frontend DLQ page) or the D5
  Mode=Broker switchover. `.opencode/opencode.jsonc` stays uncommitted
  until after Stage 30. Branch is 38 commits ahead of master, unpushed.

### Крок 8 — Frontend: сторінка черг/DLQ (2026-12-22, committed 30.8.1–30.8.4)

- **Scope:** new Admin page `/admin/messaging` («Черги RabbitMQ») —
  `features/admin/pages/messaging-list/` (MessagingList), service
  `features/admin/services/messaging.ts`, models
  `features/admin/models/messaging.models.ts`; route in `admin.routes.ts`
  (title «Черги RabbitMQ»); sidebar link `nav-admin-messaging`
  («📮 Черги RabbitMQ») in the isAdmin()-block. Backend untouched — the
  Крок 7 endpoints (`api/core/messaging/*`) are consumed as-is (plan
  item 1: external contracts unchanged).
- **Features:** queue table (ready/unacked/consumers, DLQ/Робоча badge via
  the Management API); DLQ message panel for `_error` queues ONLY — AMQP
  `basic.get` on a working queue would compete with its consumers, so the
  UI deliberately never opens one; payload modal (pretty-printed JSON);
  replay (direct action + toast with the backend text) and discard behind
  a confirmation UiModal; on-demand refresh + refresh after every action
  (no auto-refresh — the outbox page convention).
- **Decisions:** (1) naming — the plan's «Черга повідомлень» is already
  taken by the outbox page (admin/outbox), so the new page is
  «Черги RabbitMQ»; (2) the plan's «UiTable» read as raw `.erp-table`
  markup per the admin-zone standard (outbox-list/user-list); (3)
  `readErrorMessage` (`core/utils/http-error.ts`) extended to also read
  the `{error: {message}}` shape the admin controllers answer with
  (priority: plain-string → errors[0] → message → detail → title →
  fallback) — the Ukrainian 404/503 broker texts now reach the
  user-list/outbox-list toasts too (plan item 3 verified).
- **Review:** `review` APPROVED (🟡 1 — stale-DLQ-response race:
  stale-guard in loadDlq next/error + isLoadingDlq reset in closeDlq;
  ⚪ 3 — addressed/accepted), `frontend` APPROVED (⚪ 4 — payload-button
  aria-label, queue name in the discard modal, track duplicates accepted
  as-is). Extra specs: replay/discard error paths, cross-gate disabled,
  2 race tests.
- **Tests:** messaging-list.spec.ts — 22; admin.routes.spec +1,
  http-error.spec +4, sidebar.spec +3 рольові (ствердження для
  `#nav-admin-messaging`: Admin бачить, Manager/WarehouseWorker/анонім —
  ні). Full frontend suite **660/660**; `ng build` clean.
- **Carry-overs:** user decision 2026-12-22 — `.opencode/opencode.jsonc`
  + root `AGENTS.md` (the user's subagent-rules edit) stay uncommitted
  deliberately — NOT part of Крок 8; ask the user about committing them
  AFTER Stage 30 completes (not now); D5 Phase 1 complete 2026-12-22 (pin
  30.9.1; Dual stabilization verified via scenarios A–D, results in the
  plan appendix; /metrics queue metrics deferred to Stage 37); Phase 2
  (switchover + removal of 15 handlers) awaits go-ahead at Stage 33; MT
  inbox dedup → Stage 33+ (Крок 7 carry-over (a)).
- **Docs & final verification complete 2026-12-22** (ADR 0001,
  ARCHITECTURE.md, manual E2E 4/4, tests 395/395 + 660/660 + build clean) —
  Stage 30 implementation complete; open items: NU1903 resolved — pinned
  in 30.11 (source: `System.IdentityModel.Tokens.Jwt` chain, not
  MassTransit); remaining carry-over: Dockerfile floating `aspnet:10.0`
  base image must carry runtime >=10.0.16 (same advisory affects
  `Microsoft.NETCore.App.Runtime.*` <=10.0.15) — refresh/pull before
  deploy; `AGENTS.md`/`.opencode` commit question, Stage 30 merge/PR.
- **Next step:** Stage 30 complete — user decision: merge/PR,
  `AGENTS.md`/`.opencode` question; then Stage 31. Technical carry-over
  (not urgent): refresh the Dockerfile base image before deploy — floating
  `aspnet:10.0` must carry runtime >=10.0.16 (`docker compose pull` /
  cache-less rebuild or pin the tag to a >=10.0.16 layer). Deferred to
  the start of Stage 31 (user decision 2026-12-22): `docker-compose.yml`
  erp_api env `Messaging__Mode=Dual` — left uncommitted in the working
  tree on purpose; do not fold it into any Stage 30 commit.

## Stage 29 — CI/CD & monitoring

### Крок 1 — Health checks for the API and database (2026-12-21, committed 29.1.1–29.1.3)

User decisions (all recommended options): only `CoreDbContext` is checked — all eight module
DbContexts share one connection string, so a single connectivity check covers the shared
PostgreSQL server (the plan's optional per-context checks are skipped); all three endpoints
are Admin/Manager-only via endpoint policies (the plan's default, matching the readiness
criteria — anonymous probes get 401, WarehouseWorker 403); the plan's «database down →
Unhealthy» test is skipped on purpose — the shared fixture cannot mint a token without a
live database (login needs the DB) and anonymous callers are rejected at the auth gate
before any check runs.

- **Implementation (`ERP.API`):** new package `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` 10.0.16 (the core `AddHealthChecks`/`MapHealthChecks` ship with the Web SDK); new `Extensions/HealthChecksExtension.cs` — `ConfigureHealthChecks()` registers the `api` self-check (`Healthy("API працює")`) and `AddDbContextCheck<CoreDbContext>(name: "db")`; `MapHealthChecksEndpoints()` maps `/health` (all checks), `/health/ready` (`Predicate` = name contains "db") and `/health/live` (`Predicate = _ => false`), each with `RequireRole("Admin", "Manager")`. `Program.cs`: `builder.ConfigureHealthChecks()` + `app.MapHealthChecksEndpoints()` after `UseAuthorization` (additive; route-collision check — all controllers live under `api/`). GitNexus impact `Program` = UNKNOWN → confirmed by text search (entry point; `WebApplicationFactory<Program>` in the fixture only).
- **Response-format discovery:** the .NET 10 framework default answers plain text (`200`, `text/plain`, body `Healthy` — verified against the running API with a seeded Admin token); the endpoints answer JSON instead (`status`/`totalDuration`/`entries` with per-check status/description/duration) through a custom `ResponseWriter` — the API speaks JSON everywhere else, and the per-check entries are what make a failed report diagnosable.
- **Tests (`HealthChecksTests`, 4):** Admin → 200 Healthy with entries `api` + `db` on `/health`, Healthy on `/health/ready` and `/health/live`; Manager → 200 Healthy on `/health` + `/health/ready`; anonymous → 401 on all three; WarehouseWorker → 403 on all three. Bodies parse case-insensitively so assertions do not depend on writer casing.
- **Verification:** focused HealthChecksTests 4/4; full backend suite **349/349** (baseline 345 + 4, zero regressions). Frontend untouched (backend-only step; the 631/631 baseline holds).
- **Docs:** stage-plan Крок 1 checkboxes ticked with evidence notes — the Swagger item is left open on purpose (Swashbuckle does not surface minimal-API endpoints without extra integration; the JSON response is self-describing); `ERP.API.http` gained a «Health checks (Stage 29, Крок 1)» section.
- **Next step:** Крок 2 (.NET metrics via OpenTelemetry + the `/metrics` Prometheus endpoint). Carry-over finding: role-gating will clash with unauthenticated Prometheus scrapes — decide the access model there (IP allowlist or an open `/metrics`).

### Крок 2 — .NET metrics and the Prometheus /metrics endpoint (2026-12-21, committed 29.2.1–29.2.3)

User decisions: **prometheus-net instead of the plan's OpenTelemetry stack** — the plan's
`OpenTelemetry.Exporter.Prometheus.AspNetCore` has no stable release (only up to
1.22.0-beta.1; upstream support discontinued), while `prometheus-net` +
`prometheus-net.AspNetCore` 8.2.1 are stable, verified and the de facto .NET standard;
and **`/metrics` is anonymous** (the plan allows «або за бажанням») — a Prometheus
scraper cannot authenticate with the short-lived JWT and the metrics carry no secrets;
`/health` stays role-gated per Крок 1.

- **Implementation (`ERP.API`):** packages `prometheus-net` + `prometheus-net.AspNetCore` 8.2.1 (no OTel packages — the plan's instrumentation list became unnecessary); `Program.cs`: `app.UseHttpMetrics()` **before** `ExceptionHandlingMiddleware` (the mapper changes response codes and prometheus-net must observe the final status — its documented requirement) + `app.MapMetrics()` next to the health mappings. No extension file and no appsettings section — prometheus-net needs no service registration; the deviation from the plan's package list is documented in the csproj comment and the stage plan.
- **Runtime coverage (verified against the running API, 252-line sample):** the default Meters/EventCounter integrations publish everything the plan asked for — CPU (`process_cpu_seconds_total`, `system_runtime_dotnet_process_cpu_time`), memory (`system_runtime_dotnet_process_memory_working_set`, `process_working_set_bytes`, `dotnet_total_memory_bytes`), GC (`system_runtime_dotnet_gc_*`), plus thread pool/JIT/timers; HTTP families `http_requests_received_total`, `http_requests_in_progress`, `http_request_duration_seconds`. Bonus: EF Core (`microsoft_entityframeworkcore_queries/savechanges/...`) and Npgsql (`npgsql_db_client_connection_count`) meters come free from .NET Meters — the plan's optional EF instrumentation is effectively covered without a package.
- **Tests (`MetricsTests`, 1):** anonymous → 200 + `text/plain` + non-empty body + the three HTTP families (the test first generates a request, so the families are present regardless of test order). Runtime families are deliberately not asserted — they publish on their own interval (flake risk); their presence was verified empirically against the running API.
- **Deferred to Крок 3:** the plan's `docker-compose.yml` scrape bullet — the `erp_api` container does not exist yet (Крок 4) and `prometheus.yml` is created in Крок 3; a compose entry now would be dead config.
- **Verification:** focused MetricsTests run green (the `~MetricsTests` filter also matched CrmMetricsTests — 16/16); full backend suite **350/350** (baseline 349 + 1, zero regressions). Frontend untouched.
- **Docs:** stage-plan Крок 2 checkboxes ticked with evidence notes (docker-compose item left open as deferred); `ERP.API.http` gained a «Metrics (Stage 29, Крок 2)» section.
- **Next step:** Крок 3 (Prometheus + Grafana containers, provisioning, dashboards). Optional carry-over: `prometheus-net.AspNetCore.HealthChecks` (`ForwardToPrometheus()` → `aspnetcore_healthcheck_status`) would tie the Крок 1 health checks into the dashboards — not requested by the plan, decide there.

### Крок 3 — Prometheus + Grafana containers (2026-12-21, committed 29.3.1–29.3.3)

User decisions (all recommended options): the `erp_api` scrape job points at
`host.docker.internal:5001` until the container arrives in Крок 4 (a host-run API must
be started bound beyond localhost — `--urls "http://0.0.0.0:5001"` — and with the
`Development` environment, since User Secrets load only there); `postgres_exporter` is
added (PostgreSQL does not expose `/metrics` itself — the plan allows «через
postgres_exporter»; internal port only); the Grafana admin password is the
`GRAFANA_ADMIN_PASSWORD` environment variable with the dev fallback `erp_grafana_dev`
(no `.env` file created — the fallback works out of the box, `.gitignore` untouched).
The Крок 2 carry-over `ForwardToPrometheus()` bridge was **skipped** (not requested by
the plan; health stays role-gated and needs no metric bridge for the dashboards).

- **Compose (`docker-compose.yml`):** `prom/prometheus:v3.17.0` (9090, `promdata`
  volume, config mounted `:ro`), `grafana/grafana:13.4.0` (3000, `grafanadata` volume,
  provisioning tree + the single dashboard JSON mounted `:ro`, sign-up disabled),
  `prometheuscommunity/postgres-exporter:v0.21.1` (internal 9187 only — no host
  publication; `DATA_SOURCE_NAME` → `erp_db` over the compose network). `erp_db`
  untouched; image versions pinned to exact tags per repo convention;
  `docker compose config` passes. Post-review additions (verdict APPROVED,
  🔴0/🟠0/🟡0/⚪2): `extra_hosts: host.docker.internal:host-gateway` on the
  prometheus service — Linux portability for the host scrape target (plain Docker
  Engine does not resolve `host.docker.internal`); verified harmless on Docker
  Desktop (the target stayed up=1 after the change) and moot once Крок 4's
  container replaces it. The exporter DSN gained a keep-in-sync comment for the
  shared dev credentials (review L1).
- **`prometheus/prometheus.yml`:** 15 s interval; `erp_api` job →
  `host.docker.internal:5001` (file comment explains the Крок 4 switch to the
  container and the host-binding requirement), `postgres` job →
  `postgres_exporter:9187`.
- **Grafana provisioning:** datasource `Prometheus` (uid `prometheus`, default,
  `timeInterval: 15s`); file provider loads `/var/lib/grafana/dashboards`; one
  «ERP Monitoring» dashboard (uid `erp-monitoring`, 12 panels in 3 rows): HTTP
  (requests/s by status, p50/p95 latency, 5xx/s, in-progress), .NET Runtime (CPU,
  memory — working set + GC heap, GC collections/s, thread pool), PostgreSQL
  (`pg_up` stat, transactions/s, connections — backends + the API-side Npgsql pool,
  per-database size). Metric names were verified with live queries **before** wiring
  the exprs: the exporter exposes `pg_stat_database_xact_commit`/`_rollback`
  **without** a `_total` suffix, plus `pg_database_size_bytes` and
  `pg_stat_database_numbackends` (both with a `datname` label — the size panel was
  added because sizes are available, per the plan's «якщо доступно»);
  prometheus-net adds `controller`/`action`/`endpoint` labels on controller
  endpoints on top of `method`/`code`.
- **E2E verification (live stack):** `docker compose up -d` brings up all four
  containers (erp_db already running — untouched); the API was started with
  `ASPNETCORE_ENVIRONMENT=Development` + `--no-launch-profile --urls
  "http://0.0.0.0:5001"` — the first attempt without the environment variable died at
  `ConfigureDbContext` («Database password is not configured»: User Secrets load only
  in Development); Prometheus `/api/v1/query`: `up` = 1 for both jobs; all 17
  dashboard panel queries return series (the 5xx panel is empty by design — no 5xx
  traffic); Grafana API: datasource + dashboard provisioned, admin login with the
  fallback password works. The stack was left running afterwards.
- **Docs:** `README.md`/`README.ua.md` — tree annotations + new section
  «7. Monitoring: Prometheus + Grafana (Stage 29)» (compose up, URLs, credentials,
  the host-API scrape caveat with the exact command); stage plan — Крок 3 checkboxes
  ticked with evidence, the Крок 2 deferred compose item closed (the scrape config now
  exists), DevOps items annotated («up піднімає erp_api» and «health у мережі Docker»
  stay open until Крок 4; compose validity + Prometheus scraping ticked).
- **Verification:** backend suite **350/350** (infra/docs-only step — no code changed;
  frontend untouched).
- **Next step:** Крок 4 (CI/CD: GitHub Actions workflow, Dockerfiles for API +
  frontend, `erp_api` container — at which point the Prometheus target switches from
  `host.docker.internal:5001` to the container name).

### Крок 4 — CI/CD: GitHub Actions + Dockerfiles + container stack (2026-12-21, committed 29.4.1–29.4.5)

User decisions: frontend scope — «best practice regardless of scope, but sensible
here» → full frontend containerization with runtime config injection (12-factor)
instead of the hard-coded base URL; `erp_api` published on the dedicated host port
`5010:8080` (no clash with a host-run API on 5001/7001); secrets via compose env
with dev fallbacks (`JWT_SECRET:-<dev literal>`, DB password a literal kept in sync
with `erp_db` — deliberate non-secrets, consistent with the Grafana decision).

- **API image (root `Dockerfile` + `.dockerignore`):** multi-stage `sdk:10.0`
  (restore-cache layer over the 9 csproj files → publish) → `aspnet:10.0` runtime,
  `EXPOSE 8080`; `.dockerignore` trims bin/obj/.git/.gitnexus/.opencode/Docs/scripts/
  erp-frontend/TestResults/*.md.
- **Frontend image (`erp-frontend/Dockerfile` + `.dockerignore` + `nginx.conf` +
  `docker-entrypoint.d/10-erp-api-config.sh`):** `node:22-alpine` (npm ci +
  `ng build`) → `nginx:1.30-alpine` serving `dist/erp-frontend/browser`; nginx =
  SPA history fallback + same-origin reverse proxy `/api` → `erp_api:8080`
  (Docker DNS `resolver 127.0.0.11` + variable pattern — survives API container
  recreation; CORS never involved); the entrypoint rewrites `config.js` from
  `ERP_API_URL` before nginx starts.
- **Runtime API config:** new `public/config.js` (committed dev default
  `https://localhost:7001/api`), loaded as a classic script in `index.html` ahead
  of the deferred bundle; `ApiService.baseUrl` reads `globalThis.__ERP_API_URL__`
  with the dev default as fallback; new `api.service.spec.ts` (2 tests: default +
  runtime override). Host dev workflow (`ng serve`, specs) unchanged.
- **Compose (`docker-compose.yml`):** `erp_api` (root context, `5010:8080`,
  `ConnectionStrings__DefaultConnection` → `Host=erp_db`, `DatabaseSettings__Password`
  literal, `JwtSettings__Secret: ${JWT_SECRET:-…}`, depends_on erp_db) +
  `erp_frontend` (`erp-frontend` context, `4300:80`, `ERP_API_URL=/api`, depends_on
  erp_api). Prometheus: `extra_hosts` removed (moot after the target switch);
  `prometheus.yml` job `erp_api` → `erp_api:8080`. Migrations stay manual per repo
  convention — the container expects an already-migrated DB and never auto-migrates.
- **CI (`.github/workflows/ci.yml`):** three jobs on ubuntu-latest — `build`
  (`dotnet build` + `ng build`), `test` (`dotnet test` via Testcontainers +
  `ng test`), `docker-build` (both images, build only, no registry push); triggers
  push + pull_request to `master` (the repo default branch; the plan says «main»);
  NuGet/npm caches, concurrency-cancel. No GitHub secrets required — tests are
  self-contained and the compose dev fallbacks are deliberate non-secrets.
- **E2E verification (live stack):** `docker compose up -d --build` — all six
  containers Up; `:5010/metrics` ready; Prometheus active targets `erp_api:8080` +
  `postgres_exporter:9187` both up (the stale `host.docker.internal:5001` sample
  expired with the recreated Prometheus); `:4300/` and deep link `/sales` → 200
  with `app-root`; `config.js` body = `/api`; login through the nginx proxy → 428-char
  token; `/health` on 5010 → Healthy with an Admin token; internal `wget` from
  erp_frontend → `erp_api:8080/metrics` returns series (including the proxied
  login request's metrics).
- **Docs:** AGENTS.md (compose runs the full stack + `up -d erp_db` for the DB
  alone; ApiService runtime config; CI workflow exists); README.md/README.ua.md
  (status line Stages 1–29, tree annotations, prerequisites + §1 note, ApiService
  sentence, §7 rewritten «Containerized stack & monitoring», new §8 CI); stage plan
  — Крок 4 checklist + the final «Документація та фінальна верифікація» and
  «Критерії готовності» sections closed with evidence (open by design: first CI run
  after push, E2E item 6).
- **Verification:** backend **350/350** (no C# code changed in this step); frontend
  **633/633** (631 baseline + 2 new ApiService specs) + `ng build` green;
  `docker compose config` passes; both images built locally via compose.
- **Post-review (verdict APPROVED, 🔴0/🟠0/🟡2/⚪6):** addressed — `setup-dotnet`
  v3→v6 in ci.yml (the v3 line runs on the deprecated node16 runtime; v6.1.0 is
  the current major); `erp_db` healthcheck (`pg_isready`) + `service_healthy`
  conditions for `erp_api`/`postgres_exporter` (cold-volume start race — workers
  recover on their own, but the first requests could fail); loopback-only port
  binding (`127.0.0.1:` prefix on 5432/5010/4300/9090/3000 — dev-stack LAN
  hygiene); trailing-slash normalization for `ERP_API_URL` in the frontend
  entrypoint (`//` would 404 the SPA joins); `no-store` for `index.html` in
  nginx (a stale entry point references dead hashed bundles after a rebuild);
  `.env` added to both `.dockerignore`s; pre-existing AGENTS.md drift fixed
  («six» → «eight» contexts + the missing Delivery/Analytics migration
  commands). Skipped with note: non-root `USER` in the aspnet runtime image
  (dev-only stack — revisit if the image ever leaves localhost).
- **Post-push + first CI run (2026-12-21):** branch pushed (14 commits), PR #19
  opened against master; the workflow's first real run — **#50802541332**
  (event pull_request, head `d21a106`) — **success**: Test 3m49s (dotnet test
  350/350 via Testcontainers + ng test 633/633), Build 1m08s, docker-build
  1m01s (~4 min total). actionlint: 0 diagnostics. The plan's push-blocked
  checkboxes (workflow passes, manual E2E item 6, CI criterion) closed with
  these evidence notes in 29.4.5.
- **Next step:** merge PR #19 into master (user-driven); the post-merge push
  trigger gives a confirmation run on master. Optional carry-overs: the
  `ForwardToPrometheus()` health bridge (skipped in Крок 3) and real GitHub
  secrets if/when deployment appears.

## Stage 28 — Delivery & fiscalization

### Крок 1 — delivery module backend scaffold (2026-12-18, committed 28.1.1–28.1.5)

User decisions for this step: minimal entities now (deferred fields → a second `DeliveryDbContext`
migration in Крок 2) and `DeliveryStatus` as a full-lifecycle enum living in Sales.

- **New module `ERP.Modules.Delivery`** (schema `delivery`): csproj mirrors the Purchasing pattern
  (MediatR 14.2.0, FluentValidation 12.1.1, EF Design 10.0.12, Npgsql 10.0.3; refs → `ERP.Core` +
  read-only `ERP.Modules.Sales`); `AssemblyMarker` registered in `ConfigureMediatR()`; project added
  to `ModuloERP.slnx` + `ERP.API` ProjectReference. Pinned `Microsoft.Bcl.Cryptography` 10.0.16
  (NU1903 via ERP.Core's JWT chain — the same CVE the Stage 27 Inventory/Finance pins address).
- **Entities (minimal):** `DeliveryProvider` (Id, Code, Name, IsActive, CreatedAt/UpdatedAt),
  `Shipment` (Id, OrderId, ProviderId, TrackingNumber?, Status, Cost, dates), `ShipmentTracking`
  (Id, ShipmentId, Status, OccurredAt, CreatedAt). Enums `DeliveryProviderCode` (NovaPoshta/
  UkrPoshta) and `ShipmentStatus` (Created/InTransit/Delivered/Exception/Cancelled). Deferred to
  Крок 2: ApiUrl/ApiKey, ProviderShipmentId/LastSyncedAt/Currency, StatusDescription/City/Warehouse.
- **`DeliveryDbContext` + configurations:** `numeric(14,2)` Cost; enums `HasConversion<string>()`;
  unique `OrderId`; unique filtered `TrackingNumber` index (`"TrackingNumber" IS NOT NULL`);
  Status/ProviderId/CreatedAt/(ShipmentId, OccurredAt) indexes; same-schema FKs follow the
  SupplierItem/OrderItem pattern (Restrict provider, cascade tracking); all dates `timestamptz`.
- **Registration:** `DbContextExtension` (AddDbContext), new `DeliveryExtension.ConfigureDelivery()`
  (validators only — services/typed HttpClient land in Крок 2), called from `Program.cs`.
- **Migration `InitialDelivery`** generated + applied to the dev DB; `TestFixture` migrates
  `DeliveryDbContext` right after `SalesDbContext`.
- **Sales order fields:** `TrackingNumber` (≤100), `ShippingProviderId?` (plain cross-schema int),
  `ShippedAt?`, `DeliveryCost` (numeric(14,2)), `DeliveryStatus` — new enum in
  `ERP.Modules.Sales/Entities` (None/Created/InTransit/Delivered/Exception/Cancelled, stored as
  string, default None). Migration `AddDeliveryFieldsToOrders` generated + applied; EF inferred
  `defaultValue: 0m`/"None", so existing rows are safe (RefundRequired pattern).
- **GitNexus:** index refreshed (was 18 commits behind); pre-edit impacts recorded — `Order`
  CRITICAL (additive-only change, mitigated by the full suite), the registration symbols UNKNOWN →
  confirmed by text search (sole caller `Program.cs` / reflection / xUnit fixture).
- **Verification:** `dotnet build` 0 errors (NU1903 gone after the pin); `dotnet test
  ERP.IntegrationTests` **304/304** (Docker Desktop had to be started mid-session).
- **Commits landed (2026-12-18, branch `features/stage-28_delivery-fiscalization`, no push yet):**
  28.1.1 skeleton (9 files) → 28.1.2 persistence + registration (8) → 28.1.3 migration +
  TestFixture (4) → 28.1.4 Sales fields (6) → 28.1.5 docs (3, incl. the `{stage}.{step}.{commit}`
  numbering convention in `AGENTS.md` and the Крок 2 note that the entities already exist).
  `detect-changes` reported **critical** on every commit — expected width of the additive `Order`
  change, no existing caller touched; the full suite is green.
- **Next step:** done — Крок 2 (Nova Poshta / Ukrposhta: second `DeliveryDbContext` migration with
  the deferred fields, API services on typed HttpClients, `DeliveryService`, `DeliveryController`,
  stub-HTTP tests) shipped 2026-12-18 as commits 28.2.1–28.2.7; see below.

### Крок 2 — Nova Poshta / Ukrposhta integration (2026-12-18, implemented and committed 28.2.1–28.2.7)

User decisions for this step (all recommended options): the order write-back goes through a new
narrow `ISalesService.UpdateOrderDeliveryAsync` (Sales owns its schema — no `SalesDbContext`
injection in Delivery); config (`Delivery:<Carrier>:*` via appsettings/User Secrets) is the source
of truth for keys/endpoints with the entity `ApiKey`/`ApiUrl` columns as per-provider overrides;
tests run against a local `HttpListener` stub, never the real carriers; providers are seeded in
the migration and exposed via a read-only `GET /api/delivery/providers`; the «Delivered» → order
`Shipped` transition is deferred to Крок 4 (step 2 only mirrors delivery fields). Two extra
decisions: no order-status gate on ТТН creation in the API (UI-level concern, Крок 5), and carrier
failures map to a new `DeliveryApiException` → **502** (first non-409 custom exception in Core).

- **28.2.1 entities + migration:** `DeliveryProvider` + `ApiUrl` (≤300, required) / `ApiKey?`
  (≤200) and a unique index on `Code`; `Shipment` + `ProviderShipmentId?` (≤100), `Currency`
  (≤3, default UAH), `LastSyncedAt?` and a `(Status, LastSyncedAt)` index for the sweep;
  `ShipmentTracking` + `StatusDescription?` (≤500), `City?` (≤100), `Warehouse?` (≤200).
  Migration `AddDeliveryIntegrationFields` generated + applied to the dev DB; it also seeds the
  NovaPoshta/UkrPoshta rows (ApiKey NULL — keys live in configuration; the Ukrposhta `ApiUrl` is
  an overridable placeholder).
- **28.2.2 API layer:** `DeliveryOptions` (`SectionName = "Delivery"`, per-carrier
  `BaseUrl`/`ApiKey`/`TimeoutSeconds = 10`, bound in `DeliveryExtension` — the `CrmOptions`
  pattern, deliberately not the never-bound `NbuRateOptions`); `INovaPoshtaApiService` /
  `IUkrposhtaApiService` as typed HttpClients (BaseAddress + timeout from options); carrier-
  agnostic `DeliveryShipmentRequest`/`DeliveryShipmentResult`/`DeliveryStatusResult` +
  `DeliveryStatusMapping` (UA/EN keywords) in `Services/DeliveryApiContracts.cs`;
  `ERP.Core/Exceptions/DeliveryApiException` + middleware arm → 502 "Delivery service unavailable."
  (title EN, detail UA, like every other arm). **Known limitation:** the NP v2.0 JSON envelope
  (`apiKey`/`modelName: TrackingDocument`/`calledMethod`/`methodProperties`, `{success, data[],
  errors[]}`) is best-effort — no key was available to verify against the live API; the
  Ukrposhta contract is entirely unconfirmed and its payload mapping is isolated in
  `UkrposhtaApiService.cs` for later replacement.
- **28.2.3 DTOs + validator:** `CreateShipmentDto`, `ShipmentDto`, `ShipmentDetailsDto`,
  `ShipmentTrackingDto`, `ShipmentQuery`, `DeliveryProviderDto`, module-local `PagedResult<T>`
  (per-module convention); `CreateShipmentValidator` with Ukrainian messages (weight > 0, cost ≥ 0,
  recipient city/address/phone required, length caps).
- **28.2.4 service + Sales write path:** `IDeliveryService`/`DeliveryService` (CreateShipment,
  paged/filtered GetShipments, GetShipment with history, SyncTrackingStatus, SyncAllPending,
  GetProviders). `ISalesService.UpdateOrderDeliveryAsync(orderId, trackingNumber, providerId,
  cost, deliveryStatus, shippedAt?)` added (additive; null `shippedAt` leaves the value untouched;
  `OrderDetailsDto` now carries the five delivery fields). Creation flow: read order via
  `GetOrderAsync` (404 when missing; customer snapshot prefills the recipient name) → unique
  `OrderId` pre-check (repeat → `DuplicateResourceException` → 409; a concurrent race is caught
  on Postgres `23505` for `IX_Shipments_OrderId` and also becomes 409) → carrier call (a tracking
  number/id longer than 100 chars → `DeliveryApiException`/502) → explicit `DeliveryDbContext`
  transaction (Shipment + first tracking row + Sales mirror + commit; on failure the local rows
  roll back and the change tracker is cleared — the carrier document may still exist, logged as a
  warning). Sales saves through its own connection, so the one remaining residual window is a
  failure after the Sales save (final `SaveChanges`/`Commit`) — documented in code. `ShippedAt`
  stays NULL on creation: Крок 4 stamps it on the Shipped transition. Sync polls the carrier
  first, then wraps its tracking row + Sales mirror in a transaction (clearing the change tracker
  on failure so the sweep cannot persist a rolled-back row) and maps the mirror onto the order
  without touching `OrderStatus` (Крок 4). Terminal statuses (Delivered/Cancelled) never regress
  on a stale poll; negative status wording is checked before positive keywords. Sweep skips
  per-shipment failures. `DeliveryExtension` registers both typed clients and `IDeliveryService`.
- **28.2.5 controller:** `DeliveryController` at `api/delivery` with class-level
  `[Authorize(Roles = "Admin,Manager")]`: `POST shipments`, `GET shipments` (filter param named
  `filter` per the SuppliersController note), `GET shipments/{id:int}`, `POST shipments/{id:int}/
  sync`, `POST sync-all` (`{ syncedCount }`), `GET providers` (never exposes keys — `hasApiKey`
  only).
- **28.2.6 tests:** `DeliveryApiStubServer` — two loopback `HttpListener`s (free ports probed via
  `TcpListener`), stateless responses (create always answers fresh `NP-`/`UK-` document numbers;
  status text configurable; `RejectCreates`/`RejectStatusPolls` flip to `success:false`) —
  statelessness keeps it deterministic under the shared container's unpredictable call order.
  `TestFixture` starts the stub before the factory, sets the four `Delivery:*` keys via
  `UseSetting`, stops it on dispose, and gained `GetDeliveryProviderIdAsync(code)`. New
  `DeliveryShipmentTests` (9), `DeliveryTrackingTests` (8), `DeliveryAuthTests` (3): creation +
  order mirror (ShippedAt stays null), 409 duplicate, 400 validation, 404 unknown order/shipment,
  400 unknown provider, 502 carrier rejection leaving no shipment, filters/paging, provider list
  without key leakage, sync → history + status + mirror («Delivered» does NOT ship the order),
  negative Ukrainian wording → Exception, stale poll cannot regress Delivered, Ukrposhta path,
  sync-all delta, 401/403 matrix. **20 new tests; full suite 324/324** (baseline 304 + 20, zero
  regressions).
- **28.2.7 docs:** Крок 2 + delivery test-plan checkboxes checked in the stage plan; this file;
  `ERP.API.http` «Delivery (Stage 28, Крок 2)» section. `README.md` stays for the final stage
  docs block (per plan).
- **GitNexus:** pre-edit impacts — `ISalesService` LOW (4 direct), `ExceptionHandlingMiddleware`
  LOW, `SalesService`/`TestFixture`/`Shipment` UNKNOWN → confirmed by text search (module/tests
  only); `ConfigureDelivery` CRITICAL is a cross-language inference artifact — the sole real
  caller is `Program.cs:20`; all edits additive. `DeliveryService`/`DeliveryStatusMapping` are
  new symbols (not in the index yet) — callers confirmed by text search (DI/controller/
  tests, and the two carrier clients).
- **Next step:** Крок 3 (ПРРО: Checkbox / Вчасно.Каса). The 28.2.x slices are committed
  (28.2.1 entities+migration → 28.2.2 API clients → 28.2.3 DTOs+validator → 28.2.4 service+Sales →
  28.2.5 controller → 28.2.6 tests → 28.2.7 docs); nothing pushed.

### Крок 3 — ПРРО integration (Checkbox / Вчасно.Каса) (2026-12-18, committed 28.3.1–28.3.8)

User decisions for this step (all recommended options): fiscal receipts live in the existing
Finance module (`finance."FiscalReceipts"` + a `FinanceDbContext` migration — no new module/
DbContext; fiscalization is the finance domain and Finance already references Sales via
`ISalesService`); the issuance trigger is the existing `OrderStatusChangedCommittedEvent`
(already enqueued through the Stage 23 outbox on every committed transition) filtered to
`NewStatus == "Paid"`, so Sales needs zero changes and Крок 4's dedicated
`FiscalReceiptRequestedEvent` becomes optional; a failed reissue answers 200 with the refreshed
`Failed` row (the outcome is data, not an HTTP error) and only `Failed` receipts can be re-sent
(400 otherwise), so a `Sent`/`Acknowledged` document is never duplicated.

- **28.3.1 entity + enums + config:** `FiscalReceipt` (unique `OrderId` cross-schema int,
  `Provider`/`Status` string-converted enums ≤32, `ReceiptNumber?` ≤100 — nullable because
  Failed receipts have no number yet, `FiscalSign?` ≤200, `Amount` numeric(14,2),
  `ErrorMessage?` ≤2000, `SentAt`/`UpdatedAt` timestamptz); `FiscalProvider`
  (`Checkbox`/`VchasnoCasa`) and `FiscalReceiptStatus` (`Sent`/`Failed`/`Acknowledged`) enums;
  `FiscalReceiptConfiguration` (unique OrderId, Status/SentAt indexes);
  `FinanceDbContext.FiscalReceipts`.
- **28.3.2 migration:** `AddFiscalReceipts` generated + applied to the dev DB (verified via
  psql: table, unique index, string-enum columns). TestFixture already migrates
  `FinanceDbContext` — no change.
- **28.3.3 options + clients:** `FiscalOptions` (`SectionName = "Fiscal"`, `ActiveProvider`,
  per-provider `BaseUrl`/`ApiKey`/`TimeoutSeconds = 10`, bound in `FinanceExtension` —
  properly, unlike the never-bound `NbuRateOptions`); carrier-agnostic `FiscalReceiptRequest`/
  `FiscalReceiptResult`/`FiscalApiTarget` + `IFiscalProviderService.IssueAsync` in
  `Services/FiscalApiContracts.cs`; `CheckboxFiscalService` (single-endpoint POST) and
  `VchasnoCasaFiscalService` (path `api/v1/receipts`) as concrete typed HttpClients forwarded
  to `IFiscalProviderService` under keyed-DI registrations (`AddKeyedTransient` —
  `AddKeyedHttpClient` does not exist in this Http-factory version).
  `ERP.Core/Exceptions/FiscalApiException` — internal only, deliberately NO middleware arm:
  `FiscalService` converts it to a Failed row. `appsettings.json` `Fiscal` section (empty
  keys; Checkbox BaseUrl placeholder, VchasnoCasa empty — contracts unconfirmed).
  **Known limitation:** both provider wire contracts are best-effort placeholders isolated in
  their files (no keys, docs offline) — replace once agreed with the providers.
- **28.3.4 DTOs:** `FiscalReceiptDto` (list + details share one shape — the receipt is a
  summary document, no line items), `FiscalReceiptQuery`; enums numeric (no string converter)
  per the Крок 5 frontend models; Finance's existing `PagedResult<T>` reused.
- **28.3.5 service + trigger:** `IFiscalService`/`FiscalService` (IssueReceipt, ReissueReceipt,
  paged/filtered GetReceipts, GetReceipt). Issue: idempotent via unique OrderId pre-check (a
  racing duplicate is self-healing — the outbox retry's pre-check finds the inserted row);
  order loaded via `ISalesService.GetOrderAsync` (amount = TotalAmount, customer name
  prefilled); provider = `ActiveProvider`; `FiscalApiException` → Failed row + truncated
  ErrorMessage, never thrown. Reissue: Failed-only guard (400 otherwise), uses the receipt's
  own provider, best-effort customer name (order-gone tolerated), repeated failure refreshes
  ErrorMessage and returns 200. New `EventHandlers/OrderStatusChangedCommittedEventHandler`
  (Finance) filters `NewStatus == "Paid"` → issue; it rethrows unexpected failures on purpose
  (DB hiccup/missing order) so the outbox retries — unlike the CRM handler, which swallows and
  relies on reconcile; the Admin outbox endpoints are the fiscal repair path. Registered in
  `FinanceExtension`. Note: `UpdateOrderPaymentStatusAsync` (invoice-payment path) does NOT
  fiscalize — the plan's trigger is the logistics Paid transition.
- **28.3.6 controller:** `FiscalController` at `api/fiscal` with `[Authorize(Roles = "Admin")]`
  (narrower than delivery): `GET receipts` (filter param named `filter`),
  `GET receipts/{id:int}`, `POST receipts/{id:int}/reissue`. No request bodies → no validators.
- **28.3.7 tests:** `FiscalApiStubServer` — one loopback `HttpListener` (stateless, `RCPT-`/
  `SIGN-` numbered receipts, `RejectIssues` flag); `TestFixture` starts it before the factory
  and sets the three `Fiscal:*` keys via `UseSetting` (`ActiveProvider=Checkbox`). New
  `FiscalReceiptTests` (10) + `FiscalAuthTests` (3): issuance on Paid via the outbox (the
  `DrainOutboxHandler` publishes right after the status PATCH), later transitions don't
  duplicate, service-level idempotency, provider failure → order stays Paid + Failed row,
  reissue Failed→Sent, reissue still-down stays Failed, reissue Sent → 400, unknown id → 404,
  filters/paging, 401/403 matrix (Admin-only). **13 new tests; full suite 337/337** (baseline
  324 + 13, zero regressions).
- **28.3.8 docs:** Крок 3 + `FiscalReceiptTests` checkboxes checked in the stage plan (Крок 4's
  `FiscalReceiptRequestedEvent` sub-item ticked + annotated as satisfied by the existing-event
  listener); this file; `ERP.API.http` «Fiscal receipts» section. README/AGENTS.md stay for the
  final stage docs block (no new context — Finance already documented).
- **GitNexus:** pre-edit impacts — `FinanceDbContext` MEDIUM (9 direct, all additive),
  `ConfigureFinance` CRITICAL breadth is the same cross-language inference artifact as
  `ConfigureDelivery` (sole real caller `Program.cs:17`, confirmed by text search); all edits
  additive.
- **Next step:** Крок 4 (Sales: Paid→Shipped transition with the delivery-status check,
  delivery fields on order events). The 28.3.x slices are committed (28.3.1 entity+enums+config
  → 28.3.2 migration → 28.3.3 options+clients → 28.3.4 DTOs → 28.3.5 service+trigger →
  28.3.6 controller → 28.3.7 tests → 28.3.8 docs); nothing pushed.

### Крок 4 — Sales wiring: tracking & payment (2026-12-18, committed 28.4.1–28.4.3)

User decisions (all recommended options): `Paid → Shipped` is **automatic + soft manual** —
the delivery sync ships the order when the carrier reports Delivered, while a manual PATCH
stays unconditional (existing tests and self-delivery orders ship without a ТТН, so a hard
gate would break them); the Delivery `Shipped` listener advances a `Created` shipment
locally to `InTransit` (no carrier call, no tracking rows — the tracking table stays pure
carrier data); `DeliveryProviderId`/`DeliveryCost` on `OrderCreatedEvent`/`OrderCommittedEvent`
are **skipped** (dead fields at creation time; if Крок 5 lets users pick provider/cost at
creation, that is a `CreateOrderDto` change, not an event change).

- **28.4.1 Sales stamp:** `SalesService.UpdateOrderStatusAsync` stamps
  `order.ShippedAt ??= DateTime.UtcNow` on the `Shipped` transition inside the existing
  transaction; a same-status PATCH is already a no-op, so the stamp lands once. Delivery
  polls never touch it (they mirror delivery fields only). Tests:
  `PatchStatus_Shipped_StampsShippedAt` + `PatchStatus_ShippedRepeat_IsNoOpAndKeepsShippedAt`
  (OrderStatusTests).
- **28.4.2 Delivery wiring (merged slice — the tracking test file is shared by both
  behaviours, so auto-transition + listener land together to keep every commit green):**
  `SyncTrackingStatusAsync`, after its transaction commits, calls
  `ISalesService.UpdateOrderStatusAsync(orderId, Shipped)` when the effective status is
  `Delivered`, in try/catch + log — a non-Paid order (Pending) is left alone, the sync
  still answers 200; the same-status no-op makes stale/repeated Delivered polls harmless;
  `SyncAllPendingAsync` never sweeps Delivered. New
  `ERP.Modules.Delivery/EventHandlers/OrderStatusChangedCommittedEventHandler` filters
  `NewStatus == Shipped`, finds the order's shipment and advances `Created` → `InTransit`
  (+`UpdatedAt`); no shipment (self-delivery) or any further-down status → no-op (the
  automatic path cannot loop: its shipment is already Delivered); unexpected DB failures
  rethrow → outbox retry (the handler runs in the outbox scope, never in an HTTP request).
  Auto-discovered: `MediatRExtension` already scans the Delivery assembly. Tests: inverted
  `SyncTrackingStatus_Delivered_DoesNotShipTheOrder` → `..._ShipsTheOrder`, new
  `SyncTrackingStatus_Delivered_NonPaidOrder_StaysUnshipped` and
  `OrderShipped_AdvancesCreatedShipmentToInTransit` (DeliveryTrackingTests).
- **Bullet audits (plan Крок 4):** event delivery fields skipped (decision above);
  «all publishes wrapped» verified already satisfied — every post-commit outbox enqueue
  is wrapped, in-transaction publishes (`OrderCreatedEvent`, `OrderCancelledEvent`) are
  deliberately unwrapped (rollback is the stock design, AGENTS.md), and Крок 4 adds no
  new publishes.
- **GitNexus:** `UpdateOrderStatusAsync` CRITICAL breadth (77 direct) is the same
  cross-language inference artifact as `ConfigureFinance`/`ConfigureDelivery` (real
  callers: OrdersController PATCH route + tests); `SyncTrackingStatusAsync` is not in
  the index (Delivery module unindexed) — callers confirmed by text search (definition,
  sweep call, controller route). Both edits additive.
- **Post-review fixes (P1–P3):** the auto-transition catch now filters
  `OperationCanceledException` (consistent with the sweep) and logs the expected
  non-Paid refusal at information level (`InvalidOrderStatusTransitionException`);
  two coverage tests added (`SyncTrackingStatus_Ukrposhta_Delivered_ShipsTheOrder`,
  `SyncAllPending_Delivered_ShipsTheOrder`); plan-doc typos/wording fixed.
- **Verification:** build 0 errors (3 pre-existing warnings); OrderStatusTests 11/11,
  DeliveryTrackingTests 12/12; full suite **343/343** (baseline 337 + 6 new, zero
  regressions — other suites' Shipped transitions exercise the new handler harmlessly).
- **Next step:** Крок 5 (frontend: delivery + fiscal features, models/services/routes/
  tables, OrderCreate/OrderList integration, dark theme, specs). The 28.4.x slices are
  committed (28.4.1 Sales stamp + tests → 28.4.2 Delivery sync+listener + tests →
  28.4.3 docs); not pushed yet.

### Крок 5 — Frontend: delivery & fiscalization (2026-12-18, committed 28.5.1–28.5.8)

User decisions: delivery prefill is optional on `CreateOrderDto` (validated `.When(HasValue)`,
events untouched — Крок 4's prediction confirmed); the ТТН picker lists Paid orders only (a UI
rule, the API has no status gate); the provider id is a plain memo without an existence check in
Sales (no cross-schema FK; `CreateShipmentAsync` re-validates); trackingNumber exclusion in the
picker landed with the sales integration. Two review rounds (after 28.5.3 and after 28.5.5) ran
the `review` subagent per the new `AGENTS.md` rule; all findings were addressed before commits.

- **28.5.1 backend prefill (4 files):** optional `ShippingProviderId`/`DeliveryCost` on
  `CreateOrderDto` + `CreateOrderValidator` (`.When(HasValue)`); `SalesService.CreateOrderAsync`
  persists them; integration test resolves the provider via `GetDeliveryProviderIdAsync`
  (no hard-coded id) and covers the 400 cases (`shippingProviderId = 0`, `deliveryCost = -1`).
- **28.5.2 delivery list (10 files):** `features/delivery/` models (numeric enums mirroring the
  backend; `ShipmentStatus` numbering starts at `Created = 0`), `DeliveryService` (six methods
  via `ApiService`), lazy routes, `ShipmentList` (carrier/status filters, create-TTN modal with
  the Paid picker + recipient snapshot prefill, sync-all), sidebar «📬 Доставка» for
  Admin/Manager (🚚 is taken by «Закупівлі»). Committed WITHOUT row navigation (intermediate
  state verified green, then restored for 28.5.3).
- **28.5.3 shipment details (8 files):** `ShipmentDetailsPage` (append-only tracking history,
  per-shipment sync), `/delivery/:id` route, list row navigation. Post-review fixes: async
  deep-link `?orderId=` gating (the modal opens only after the order list confirms eligibility),
  provider/order load error states, modal-close guard while creating, in-flight double-submit
  guards, `ShipmentQuery.status` typed, +9 regression tests.
- **28.5.4 fiscal feature (10 files):** `features/fiscal/` models (`FiscalProvider`,
  `FiscalReceiptStatus`), `FiscalService` (list/details/reissue), lazy `/fiscal` behind
  `adminGuard`, `FiscalReceiptList` (provider/status filters, paging, «Перевідправити» for
  Failed rows with in-flight guard; 200-with-refreshed-Failed answers toast, not error),
  sidebar «💳 Фіскалізація» (Admin-only).
- **28.5.5 sales integration (4 files):** `sales.models.ts` gains `DeliveryStatus`
  (`None = 0 .. Cancelled = 5` — deliberately different from the delivery `ShipmentStatus`),
  optional delivery fields on `OrderDetails`, optional prefill on `CreateOrderRequest`;
  `OrderList` gains the «Доставка» column (tracking number + status badge, or «Створити ТТН» →
  `/delivery?orderId=X` for Paid orders without a ТТН, else «—») with `colspan` 7→8.
- **28.5.6 order-create prefill (5 files):** carrier select (active providers only) + cost input;
  both sent only when non-null; persisted in the Local Storage draft (optional keys — older
  drafts stay valid); a failing carrier registry shows an inline hint without blocking the form;
  delivery-only edits skip the CRM quote round-trip.
- **28.5.7 picker + deep-link fixes (2 files):** the picker excludes orders that already carry a
  `trackingNumber` (backend 409 remains the safety net); the deep-link toast distinguishes
  «ТТН уже створено» from «не оплачене або недоступне»; `ngOnInit` reads the query param BEFORE
  `loadPaidOrders()` so a synchronous order response cannot consume the pending id early (found
  by the new test).
- **Review round 2 (28.5.4–28.5.5) fixes:** draft persistence of the prefill (Major), the
  create-button condition uses `displayStatus` (optimistic overrides) and is role-gated
  (`canCreateShipment`: Admin/Manager, matching `DeliveryController`), reissue reloads the list
  when the refreshed row no longer matches the active status filter, page-number buttons got
  ids, the delivery badge hides on `None`, the two consecutive sidebar `isAdmin` blocks merged,
  load-error wording «фіскальні чеки».
- **Verification:** frontend **627/627** (74 files), `ng build` clean; backend full suite
  **344/344** (343 + the new `CreateOrder_WithDeliveryPrefill` test), solution build 0 errors.
  Dark theme: all new surfaces use `erp-*` tokens only.
- **Commits landed (2026-12-18, no push yet):** 28.5.1 (4) → 28.5.2 (10) → 28.5.3 (8) →
  AGENTS.md review rule (1) → 28.5.4 (10) → 28.5.5 (4) → 28.5.6 (5) → 28.5.7 (2) → 28.5.8 docs
  (2). `detect-changes` reported critical on the additive slices (known artifact of new-feature
  files) and low on the picker/docs slices.
- **Next step:** the stage docs block (README/README.ua, `ERP.API.http` delivery + fiscal
  sections, readiness criteria) and the manual browser E2E from the plan.

### Final docs block (2026-12-18, committed 28.6)

Docs-only slice (6 files), no code touched — the 344/627 baseline holds (both full suites were
re-run earlier the same session).

- **`README.md` + `README.ua.md` (parallel):** status bumped to Stages 1–28 with the carrier/ПРРО
  mention; new tech-stack row «External integrations»; test counts 344 backend / 627 frontend;
  repository tree annotated (Fiscal/Delivery controllers, `DeliveryExtension`, `DeliveryApiException`
  → 502, Sales delivery mirror + `AddDeliveryFieldsToOrders`, new `ERP.Modules.Delivery` entry,
  Finance `FiscalReceipts` + `AddFiscalReceipts`, frontend delivery/fiscal features); DB schema
  table gained the `delivery` row, `finance."FiscalReceipts"` and the Orders delivery mirror;
  new «Delivery & fiscalization (Stage 28)» section (carriers, ПРРО, configuration, frontend,
  known wire-contract limitations, **dependencies bullet** — Stage 19/21/23, no own payment rules);
  stage table row 28; API table: the seven new endpoints + the orders prefill fields; migrations
  block + verification text (`DeliveryDbContext`, seeded provider ids 1/2); smoke-flow
  continuation; configuration notes (carrier/ПРРО keys via User Secrets, `hasApiKey` readiness,
  stub tests); Docs list bumped to «Stages 1–28 implemented».
- **`ARCHITECTURE.md`:** system-at-a-glance gained `ERP.Modules.Delivery` + Finance ПРРО (seven
  source schemas + analytics); functional areas gained the Delivery row and Sales/Finance/
  Frontend updates; project dependencies + data ownership (eight schemas, the Delivery mirror via
  `ISalesService.UpdateOrderDeliveryAsync`, unique `OrderId` + append-only tracking); new flow
  № 10 «Deliver a paid order and fiscalize the payment (Stage 28)» (Paid → outbox → fiscal
  handler; ТТН creation → mirror; sync → Delivered ships; Shipped listener advances
  `Created → InTransit`); mermaid diagram gained the Delivery module, fiscal clients, carrier/
  ПРРО externals and the outbox edge to Delivery; auth matrix (delivery `Admin,Manager`, fiscal
  `Admin`, `/fiscal` behind `adminGuard`, role-gated sidebar links); error handling
  (`DeliveryApiException` → 502, `FiscalApiException` deliberately internal); post-commit events
  bullet (fiscal handler + Shipped listener rethrow for outbox retry); eight DbContexts.
- **`ERP.API.http`:** the delivery/fiscal sections already existed (28.2.x/28.3.x); added the
  order-create example with the optional `shippingProviderId`/`deliveryCost` prefill.
- **Plan:** documentation checkboxes checked (the manual E2E item stays open) + all nine readiness
  criteria checked; baseline recorded (backend 344/344, frontend 627/627 in 74 files, `ng build`
  clean — 2026-12-18).
- **Next step:** manual browser E2E (the plan's 7 points: Paid → ТТН → tracking → Shipped,
  receipt on Paid, idempotent reissue, ПРРО failure not blocking the order, dark-theme check) —
  backend `--launch-profile https` + `npm start`; after that Stage 28 is closed.

### Frontend toolchain repair + npm audit (2026-12-19, commits `e93b28c` + docs)

- **Startup breakage:** `ng serve` died with «@angular/build supports Angular versions
  ^22.0.0, but detected 21.2.25» — `node_modules` had drifted from `package-lock.json`
  (`@angular/cli`/`@angular/build` 22.3.2 installed without the lockfile, exactly the
  versions `npm audit fix --force` would install). Repaired with `npm ci` (restore from the
  lockfile); `ng build` + `ng serve` green again. **Never run `npm audit fix --force` in this
  repo** — it drags in the Angular 22 migration (AGENTS.md pins Angular 21).
- **Safe audit fix applied** (`e93b28c`, lockfile-only): 29 → 18 advisories; fixed the
  critical `cross-spawn` (Windows command injection), `body-parser` DoS, the vitest/vite-
  test chain and `@hono/node-server`, and moved `@angular/cli` 21.2.25 → 21.2.34. Verified:
  frontend **627/627** (74 files) + `ng build` clean after the change.
- **Remaining 18 are all dev-only** (`npm audit --omit=dev` → 0; production bundle clean)
  and pinned to the Angular 21 toolchain: `vite` (critical — network-exposed dev-server RCE;
  mitigated, `ng serve` binds localhost), `undici`, `semver`, `css-what`, `minimatch` need
  `@angular/build|cli@22.3.2`; `glob`/`tar` are reported safely fixable but blocked by
  pacote range conflicts. All resolve with the eventual Angular 22 migration — a separate
  decision, not Stage 28 scope.
- **Next step:** unchanged — manual browser E2E (prerequisites done by the user 2026-12-19:
  Docker, migrations, secrets, seed users; frontend now starts).

### Manual browser E2E + fixes (2026-12-20, working tree — commit approval pending)

The plan's 7-point manual browser E2E passed (user-driven against
`scripts/e2e-stub-server.mjs` — standalone carrier/ПРРО stubs on 9900–9903 with a control
plane): Paid → ТТН creation with prefill → tracking sync → order #80 auto-`Shipped` +
`ShippedAt` → receipt `Failed` → `Sent` on reissue → ПРРО failure not blocking the order →
dark theme (user visual check + token audit: no raw palette in the delivery/fiscal
templates). The plan's E2E checklist is fully ticked with evidence notes.

Findings fixed during the E2E (uncommitted; `review` subagent verdict **APPROVED** —
Blocker 0 / Major 0 / Minor 1 / Nit 3, every finding addressed):

- **ТТН prefill consumption (A+B):** the create-TTN modal adopts the order's
  `shippingProviderId` (only when present in the active carrier registry) and seeds
  `deliveryCost` as an editable estimate; when the registry arrives after the order
  snapshot, only the carrier is re-applied (`adoptProviderFromOrder` — review M1: the
  manager's cost/recipient edits must survive the race). The order-list «Доставка»
  column shows the cost line when `deliveryCost > 0`. (`shipment-list.ts/.spec.ts`,
  `order-list.html/.spec.ts`; 4 new frontend tests.)
- **Status description localization:** `DeliveryStatusMapping.KnownStatusLabels` +
  `Localize()` map known carrier codes (`accepted`/`accept` → «Прийнято», `delivered`,
  `in transit`, `cancelled`/`canceled`) to Ukrainian labels; free carrier text passes
  through unchanged (the raw value stays in the service log); trim is consistent on both
  paths (review N1). Applied in both carrier adapters' `GetStatusAsync`; +1 integration
  test (`SyncTrackingStatus_KnownStatusCode_LocalizesDescription`) + a UP pass-through
  assert in the existing Ukrposhta test.
- **E2E stub script:** `scripts/e2e-stub-server.mjs` (new, untracked) — fixed-port stubs
  mirroring the C# test stubs + a 9900 control plane (`__state`/`__control`); review N3:
  friendly EADDRINUSE hint + malformed JSON → «Некоректний запит.» mirroring
  `DeliveryApiStubServer` (the «Невідомий метод.» mismatch flagged by the review was a
  false positive — both stubs use it for unknown methods).
- **Plan notes:** ТТН sender/recipient details stay carrier-side (out-of-scope bullet);
  localization + prefill implementation notes; E2E checklist evidence.
- **User Secrets (local, not in the repo):** stub `Delivery:*`/`Fiscal:Checkbox:*`
  BaseUrl/ApiKey added for the manual run — remove after the stage closes, otherwise the
  API keeps pointing at dead 127.0.0.1:990x endpoints.

Verification after the review fixes: DeliveryTrackingTests 13/13, shipment-list.spec
23/23, `ng build` clean, mjs syntax OK (full suites re-run at commit time: backend
**345/345**, frontend **631/631**). GitNexus pre-edit impacts LOW (`DeliveryStatusMapping`,
both `GetStatusAsync`, `loadProviders`, `prefillFromOrder`); `detect_changes` scope=all
complete — 14 affected flows, all inside the Delivery sync/list paths the change targets,
covered by the green tests.

- **README follow-up (28.7.6):** `README.md`/`README.ua.md` now document how to run the
  Delivery/Fiscal integrations without real keys — start `scripts/e2e-stub-server.mjs`,
  point `Delivery:*`/`Fiscal:*` at it with six `dotnet user-secrets set/remove` commands,
  control-plane usage; the UA mirror also gained the previously missing carrier/ПРРО keys
  paragraph.
- **Next step:** the E2E-fix slices are committed (28.7.1–28.7.5) + the README stub docs
  (28.7.6); the branch is ahead of origin — push on approval. Stage 28 is closed; the next
  plan in `Docs/Stages` is Stage 29.

## Stage 27 — File generation (PDF invoice, stock-movement export)

### Step 1 — backend libraries and generators (2026-12-15)

- `ERP.Modules.Finance/Services/IPdfInvoiceService.cs` + `PdfInvoiceService.cs`: QuestPDF renders
  an A4 invoice (header, customer, meta block, item table, totals, footer) from the immutable
  invoice snapshot, so a later catalog change cannot rewrite an issued document. Money/date
  formatting uses `uk-UA` (matching the frontend `formatCurrency`) and all labels are Ukrainian.
  The Community licence is set in the static constructor; a missing invoice throws
  `KeyNotFoundException` (the controller will map it to 404).
- `ERP.Modules.Inventory/Services/IStockMovementExportService.cs` +
  `StockMovementExportService.cs` + `DTOs/StockMovementExportFormat.cs`: .xlsx via EPPlus and
  .csv (UTF-8 BOM, `;` separator) with the same warehouse/type/date filters and newest-first
  ordering as the journal (paging ignored). The worksheet gets a styled frozen header row,
  auto-filter, date/number formats; `TryParse` accepts `xlsx`/`csv` case-insensitively for the
  endpoint's 400 path. The EPPlus non-commercial organisation licence is declared in the static
  constructor (a commercial key is required for commercial use).
- Packages live in the module projects (`QuestPDF` in Finance, `EPPlus` in Inventory) rather than
  `ERP.API.csproj`, because the services live in those modules. `Microsoft.Bcl.Cryptography` is
  pinned to 10.0.16 in both projects to clear NU1903 / CVE-2026-128145 pulled in by the new
  packages.
- DI: `IPdfInvoiceService` in `FinanceExtension`, `IStockMovementExportService` in
  `InventoryExtension`. `ERP.API.csproj` already referenced both modules, so no change there.
- Verified against the dev database with a throwaway harness: the PDF renders (Ukrainian and ₴
  glyphs included), the CSV opens with a BOM and the expected `;` columns, and the .xlsx has
  25 rows / 9 columns with Ukrainian headers.

### Step 2 — export endpoints and HTTP tests (2026-12-17)

- `InvoicesController`: `GET /api/finance/invoices/{id}/pdf` (class-level Admin/Manager) returns
  the Step 1 PDF as `application/pdf` with the `invoice-{id}.pdf` download name. A missing
  invoice throws `KeyNotFoundException`, caught in the controller → 404 (same pattern as
  `UpdateInvoiceStatus`; the middleware mapping stays as a safety net).
- `StocksController`: `GET /api/stocks/movements/export?format=xlsx|csv&warehouseId=&type=&
  fromDate=&toDate=` (Admin/Manager/WarehouseWorker) binds the journal's `StockMovementQuery`
  (paging ignored) and answers `stock-movements.xlsx`
  (`application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`) or `stock-movements.csv`
  (`text/csv`). An unknown or missing format → 400 `ValidationProblem` with a Ukrainian message
  via `StockMovementExportFormats.TryParse`.
- Swagger descriptions: `ERP.API.csproj` now sets `GenerateDocumentationFile` (CS1591 suppressed —
  most existing members are undocumented) and `SwaggerExtension` includes `ERP.API.xml` with
  controller summaries, so the two new endpoints surface in the UI. This also exposed a
  pre-existing CS1574 in `ReadModelProjectionWorker` (the `ProjectionCheckpoint.LastError` cref
  could not resolve) — fixed by adding the missing `ERP.Modules.Analytics.Entities` using.
- Tests: `InvoicePdfTests` (3) — 200 + `%PDF` magic + `invoice-{id}.pdf` filename for a real
  invoice, 404 for id 999999, 403 for WarehouseWorker. `StockMovementsExportTests` (6) — xlsx
  `PK` magic + content type + filename (and a case-insensitive `format=XLSX`); CSV row count
  equals the journal `totalCount` for the same filter even with nonsense `page/pageSize`, with
  BOM, Ukrainian headers, item code, author and newest-first order; warehouse+type filter
  matches the journal (transfer row) and a far-future date filter yields a header-only file;
  unknown and missing format → 400; anonymous → 401; WarehouseWorker allowed. Deviation from
  the plan: the movements endpoint has no "403 disallowed role" case because all three existing
  roles may read movements — anonymous 401 and worker 200 cover the access boundary instead.
- Verification: `dotnet build` clean; focused run 9/9; full backend suite **304/304** (295 + 9).

### Step 3 — frontend download/export buttons (2026-12-17)

- `ApiService.download()`: new binary-endpoint method (`responseType: 'blob'`) with the same
  query filtering as `get()` — the param builder was extracted into a private `buildParams`.
- `shared/utils/download.ts`: `saveBlob(blob, filename)` — object URL, a temporary `<a download>`
  attached to `document.body` (Safari ignores detached clicks) and removed after the click, with
  `URL.revokeObjectURL` deferred to the next task so the browser can start the download first.
  `download.spec.ts` mocks `URL.createObjectURL`/`revokeObjectURL` and `HTMLAnchorElement.click`
  (the repo avoids `vi.*`/`spyOn`, so the patches are manual with restore in `finally`).
- `FinanceService.downloadInvoicePdf(id)` → `finance/invoices/{id}/pdf`; new `finance.spec.ts`
  (creation + PDF URL/blob check).
- `MovementsService.exportMovements(filters, format)` → `stocks/movements/export` with the
  current filters (the backend ignores paging); `ExportFormat = 'xlsx' | 'csv'` added to the
  movements models. The journal lives in `features/movements/`, not `features/inventory/` as
  the plan wording suggested.
- Invoice detail: «Завантажити PDF накладну» button (`btn-download-invoice-pdf`, rendered once
  the invoice is loaded), saves `invoice-{id}.pdf`, Ukrainian error «Не вдалося завантажити
  PDF-накладну» (`error-invoice-pdf`); new `invoice-detail.spec.ts` (4 tests).
- Movements journal: «Експорт у Excel»/«Експорт у CSV» buttons next to the filters
  (`btn-export-movements-xlsx`/`btn-export-movements-csv`, always visible — an empty result
  still exports a header-only file), saves `stock-movements.{xlsx|csv}`, Ukrainian error
  «Не вдалося виконати експорт.» (`error-movements-export`). Both buttons are `UiButton
  secondary`, so the dark theme flips automatically via tokens (visual check in the manual
  E2E).
- Verification: `npx ng test` **520/520** (64 files; baseline was 508/61), `npx ng build`
  clean. Manual E2E (including the dark-theme button check) belongs to the final block.

### Final docs block (2026-12-17)

- `README.md` + `README.ua.md` (parallel): status bumped to Stages 1–27 with the QuestPDF/EPPlus
  mention; new tech-stack row «File generation»; test counts updated to 304 backend / 520
  frontend; repository tree annotated (Controllers, Inventory, Finance, frontend `shared/
  download`); new «File generation (Stage 27)» section (endpoints, formats, roles, licences,
  `Microsoft.Bcl.Cryptography` pin); stage table row 27; API-table rows for
  `GET /api/finance/invoices/{id}/pdf` and `GET /api/stocks/movements/export?format=xlsx|csv`;
  smoke-flow continuation for file generation; Docs list corrected to «Stages 1–27 implemented,
  28–29 planned». Also fixed a pre-existing inaccuracy: the movements journal filter names are
  `fromDate`/`toDate` (the tables said `from`/`to`).
- `ERP.API/ERP.API.http`: new «File generation (Stage 27)» section — invoice PDF (404 for an
  unknown id), xlsx and CSV exports with journal filters, and the 400 case for an unknown
  format; the movements-journal comment now lists the real filter names.
- Plan: documentation checkboxes and all readiness criteria checked; the manual E2E item stays
  open. Double-checked the docs against the code (endpoint roles, `invoice-{id}.pdf` /
  `stock-movements.{xlsx|csv}` filenames, `;` CSV separator + UTF-8 BOM, xlsx frozen header/
  auto-filter/`dd.mm.yyyy hh:mm` date format, `uk-UA` PDF formatting, licence declarations,
  10.0.16 pin). No code changed since the last verification runs, so the 304/520 baseline holds.
- Next step: manual browser E2E (backend `--launch-profile https` + `npm start`): invoice PDF
  download, xlsx/csv exports, filters, dark-theme buttons.

### Toolbar and header redesign (2026-12-17, commits 27.12/27.13)

Post-Stage-27 UI polish on the movements journal and the app header, iterated with the user in
the browser under an approval-gated workflow (UI change → approval → docs → approval → commit).
An earlier attempt (`4785236`) was reverted with `git reset --hard 564a127` because the branch
was never pushed; its leftover polish edits live in `stash@{0}`.

- Movements page: the «Експорт у Excel»/«Експорт у CSV» buttons moved from the filter toolbar
  into the page-header row (right of the `<h2>`; `erp-page-header` is already space-between) as
  `UiButton variant="primary"` with monochrome `currentColor` SVG icons (table grid / folded-
  corner doc); the toolbar keeps only the four filter inputs plus «Скинути».
- New `UiButton` variant **`quiet`** for low-emphasis actions: «Скинути» binds
  `[disabled]="!hasActiveFilters()"`. Disabled renders a readable muted chip (light fill, soft
  border, subtle text; `opacity: 0.75` via `.erp-btn.erp-btn--quiet:disabled` to outrank the
  shared `.erp-btn:disabled` opacity rule), enabled renders the white outline with contrast
  text and a strong border, hover adds the light-blue accent. `MovementList` gained the
  `hasActiveFilters` computed signal (any filter non-empty).
- `styles.css`: `cursor-pointer` on `.erp-btn`; unified 38px height for every `.erp-field` /
  `.erp-btn` inside `.erp-toolbar` and `.erp-page-header`; the transient `accent` variant from
  the first iteration was removed as dead code (tokens, class, union member, test).
- App header: the page-title `<h1>` that duplicated the page heading is replaced by a
  breadcrumb trail (`erp-breadcrumbs`; the `page-title` id stays on the `<nav>` per the ID
  convention): muted section crumb + contrast current-page crumb. The sidebar nav is a flat
  link list (no titled parent routes), so `header.ts` groups top-level areas by URL prefix
  (`BREADCRUMB_SECTIONS`; `/movements` → «Складський облік»); Dashboard/Profile have no
  section (single crumb). Routing is unchanged — only `router.url` is read. `pageTitle` /
  `findTitle` and the dead `.erp-header-title` class were removed.
- Tests: `header.spec.ts` (default crumb; section-prefix crumbs after navigating to
  `/movements`), `movement-list.spec.ts` (`hasActiveFilters` derivation), `ui-button.spec.ts`
  (`quiet` class). Full frontend suite **523/523** (64 files); `npx ng build` clean.
- GitNexus: `UiButton` HIGH / `ButtonVariant` MEDIUM (additive, 0 processes), `MovementList`
  LOW, `Header` LOW — all recorded before editing.
- Manual browser E2E passed 2026-12-17 (user-confirmed) against the redesigned toolbar and
  header; the Stage 27 plan checkbox is checked and the stage is closed. Next work follows
  `Docs/Stages` (Stages 28–29 remain plans).

### Filter-panel unification (2026-12-17, commits 27.14–27.19)

Post-Stage-27 UI polish on the same approval-gated workflow (UI → approval → docs → approval →
commit). Every remaining `erp-toolbar` filter panel now matches the `/movements` benchmark:
instant filtering on every control, a quiet «Скинути» `UiButton` replacing «Показати»/«Знайти»,
identical reset SVG and `hasActiveFilters`-driven disabled state.

- Pages (10): `supplier-list`, `purchase-order-list`, `reorder-rules` (purchasing);
  `customer-list` (CRM); `user-list`, `outbox-list` (admin); `summary`, `rates`,
  `transactions`, `invoice-list` (finance). GitNexus impacts for all 10 classes recorded
  LOW pre-edit.
- Markup: `<form …(ngSubmit)… class="erp-toolbar">` →
  `<div id="filter-{feature}" class="erp-toolbar gap-3">`; selects/dates use `[value]` +
  `(change)`, text search `[value]` + `(input)`; reset button
  `<app-ui-button id="btn-reset-{feature}" variant="quiet" [disabled]="!hasActiveFilters()">`.
  Each component gained a `hasActiveFilters` computed and `resetFilters()` (clear all fields +
  reload); `applyFilters()` stayed public where specs call it.
- Debounce: server-side text search (`supplier-list`, `customer-list`, `user-list` search;
  `rates` currency) batches keystrokes into one request via the new shared
  `shared/utils/debounce.ts` (`createDebouncer(callback, waitMs=300)` → `{schedule, cancel}`,
  + spec with fake timers). `schedule()` per keystroke; `cancel()` from every instant control
  (selects, date pickers, reset) and from `ngOnDestroy`, so no stale request lands after an
  instant control takes over. Client-side searches (`reorder-rules`, `invoice-list`) stay
  instant — no debounce.
- `purchase-order-list` date handlers switched `(input)`→`(change)` (method names
  `onFromDateInput`/`onToDateInput` kept — specs call them).
- `FormsModule` dropped from `summary`/`transactions`/`invoice-list` (their remaining forms are
  reactive); kept in `rates` for the refresh modal.
- `erp-frontend/AGENTS.md`: the stale «Показати» filter-form example in section 1a replaced
  with the new toolbar pattern plus the filter-toolbar rules (instant apply, quiet reset,
  300 ms debounced server-side search).
- Tests: 4 new finance specs (`summary`, `rates`, `transactions`, `invoice-list`), debounce +
  cancel tests in `supplier-list`/`user-list` specs, `hasActiveFilters`/`resetFilters` tests on
  every page, `customer-list` spec switched to fake timers for the debounce. Full frontend
  suite **554/554** (69 files; baseline 523/64); `npx ng build` clean.
- Next step: none for this polish — the unification is committed (27.14–27.19); further work
  follows `Docs/Stages` (Stages 28–29 remain plans).

## Stage 26 — Sales UX (OrderCreate)

### Step 1 — product autocomplete (2026-12-07)

- `shared/components/ui-autocomplete/` (`UiAutocomplete` + HTML + spec): controlled component —
  `value` is the visible text, `valueChange` fires per keystroke, `selectItem(id)` fires on a
  pick. `options` are `{ id, label, disabled? }`; the list filters case-insensitively over the
  labels (name/SKU), opens on focus/typing, closes on select, Tab/blur, Esc or an outside
  mousedown. Arrow keys move over enabled options only and wrap; Enter selects and never
  submits the surrounding form. IDs follow `{id}-input`, `{id}-list`, `{id}-option-{id}`.
- `styles.css`: `.erp-menu-item--active` reads `--erp-row-hover`; disabled options get
  `opacity-55` + `not-allowed`. The dropdown reuses `erp-dropdown`/`erp-menu-item`, so it is
  theme-safe without new colours.
- `order-create.ts`: each item row gained a non-persisted `search` control;
  `itemOptions(i)` builds labels (`code · name — price (в наявності: N)` / `(немає в
  наявності)`), `onItemSelect` fills `itemId` + the short label, `onItemSearch` clears a stale
  `itemId` when the text no longer matches, and `stockHint(i)` renders `Ціна … · В наявності …`.
  `availableCatalog(i)` still excludes products picked in other rows.
- `order-create.html`: the product `<select>` is replaced by `<app-ui-autocomplete>` plus the
  stock hint and an inline «Оберіть товар зі списку» error. `itemId` stays required and empty
  rows are still dropped on save.
- Deviation from the plan wording: open/active state and filtering live inside
  `UiAutocomplete` (per-row host state and an `availableCatalog` query argument would
  duplicate the same filter); behaviour and tests match the checklist.
- Tests: `ui-autocomplete.spec.ts` (11) + 4 new `order-create.spec.ts` cases; full frontend
  suite **495/495** (60 files); `npx ng build` clean.

### Step 2 — Local Storage drafts (2026-12-08, commit `3087182`)

- `features/sales/services/order-draft.ts`: `ORDER_DRAFT_KEY = 'moduloerp:order-create-draft'`,
  `OrderCreateDraft`/`OrderDraftItem`, `saveDraft`/`loadDraft`/`clearDraft`. Reads validate the
  shape, ignore and remove corrupted JSON, and every storage call is wrapped so quota/privacy
  failures never break the form.
- Draft shape follows the real Stage 21 form: `warehouseId`, `customerId`, `redeemPoints`,
  `items: { itemId, quantity }[]`, `savedAt` (the plan's free-text `customerName`/`customerPhone`
  no longer exist — the CRM picker owns the customer).
- `OrderCreate`: `restoreDraft()` runs before the first row, patches the form without emitting,
  reloads stocks and the quote, and resyncs autocomplete labels once the catalog arrives.
  `form.valueChanges` persists a draft with a 300 ms debounce; an empty form removes the key.
  A successful `save()` disables further writes, clears the draft and navigates to `/sales`.
  `clearDraftAndReset()` (header button) clears storage, the items array, customer/quote/stocks
  and leaves one empty row. `loadStocks(warehouseId)` was extracted from `onWarehouseChange`
  so restore does not wipe the saved lines.
- `order-create.html`: `btn-order-draft-clear` in the page header (only while a draft exists and
  the page is loaded) and a `notice-order-draft` panel (`erp-panel-info`) with the saved-at
  timestamp in `uk-UA` format.
- Tests: `order-draft.spec.ts` (6) and 6 new `order-create.spec.ts` cases (restore, debounced
  save, clear-after-save, header reset, corrupted JSON, empty draft); full frontend suite
  **507/507** (61 files); `npx ng build` clean. `localStorage.clear()` was added to the
  order-create spec `beforeEach` so debounced writes cannot leak between tests.
- Deviation from the plan wording: the saved draft is restored automatically on open (with a
  notice and an explicit clear action) rather than asking first; the fields are the actual
  Stage 21 form (`customerId`, `redeemPoints`).

### Final verification (2026-12-08, manual browser E2E 2026-12-15)

- `dotnet test ERP.IntegrationTests` — **295/295** passed (1 m 24 s), backend untouched.
- `npx ng test --watch=false` — **508/508** (61 files); `npx ng build` — clean.
- `README.md`/`README.ua.md`: status line, tech-stack baseline, new «Sales order create UX»
  section and the Stages table gained Stage 26; the Stage 26 plan checkboxes and baseline are
  updated.
- Manual browser E2E passed 2026-12-15 against the running API + UI: autocomplete by name/SKU,
  product selection with price/stock hint, draft restore after reload, «Очистити чернетку»,
  draft removal after a successful save, and the light/dark theme check. Stage 26 is complete.

## Stage 25 — Admin UI (users + outbox)

### Step 1 — `Blocked` status and login guard (2026-12-06, committed `8940327`)

- `ERP.Core/Enums/UserStatus.cs`: added `Blocked` after `PendingApproval`; comment notes that
  blocking/activation is admin-only (Stage 25).
- No migration needed: `UserConfiguration.Status` already uses
  `HasConversion<string>().HasMaxLength(32)`, so `Blocked` fits the existing
  `character varying(32)` column. Verified with
  `dotnet ef migrations has-pending-model-changes --context CoreDbContext` → no changes.
- `ERP.API/Controllers/AuthController.cs`: `Login` now returns `403`
  «Акаунт заблокований адміністратором.» for `Blocked`, and the pending branch says
  «Акаунт очікує підтвердження адміністратора.» (previously English; no test asserted it).
- `ERP.IntegrationTests/TestFixture.cs`: `SetUserStatusAsync(email, status)` for direct status
  changes until the admin API exists.
- `ERP.IntegrationTests/RegistrationTests.cs`:
  `Login_BlockedAccount_Returns403WithUkrainianMessage` registers, blocks via the fixture and
  asserts the 403 message.
- Backend baseline is now **285/285** (`dotnet test ERP.IntegrationTests`, 1 m 46 s).

### Step 2 — DTOs, validators and the admin service (2026-12-06, committed `c6defee`)

- `ERP.Core/DTOs/PagedResult.cs`: Core-local `PagedResult<T>` (same shape as the module ones)
  so the admin endpoint does not depend on a module assembly.
- `ERP.Core/DTOs/UserAdminDtos.cs`: `UserListDto`, `UserDetailsDto`, `UserQuery`, plus
  `UpdateUserStatusDto`/`UpdateUserRoleDto` with **nullable** values — a missing JSON property
  becomes a validation error instead of silently defaulting to `Active`/`Admin`.
- `ERP.Core/Validators/UpdateUserStatusValidator.cs` + `UpdateUserRoleValidator.cs`: stop-on-first
  cascade, `NotNull` then `Active|Blocked` / `IsInEnum()`, Ukrainian messages. They are picked up
  by the existing `AddValidatorsFromAssemblyContaining<CreateItemValidator>()` scan in
  `ConfigureCatalog`, so no new registration was needed.
- `ERP.Core/Services/IUserAdminService.cs` + `UserAdminService.cs`: paged list with `ILike`
  search over email/first/last name, status/role filters, `CreatedAt DESC, Id` ordering and a
  1..100 page-size clamp; details; `Activate` (PendingApproval only), `Block` (self-block
  rejected), `Unblock`, `UpdateRole` (self-role change rejected). Unknown id →
  `KeyNotFoundException` (404 via middleware), invalid transition → `InvalidOperationException`
  (400) with a Ukrainian `detail`.
- `ERP.API/Extensions/CoreExtension.cs`: `AddScoped<IUserAdminService, UserAdminService>()`.
- `dotnet build ERP.API` clean (0 warnings, 0 errors). Endpoints and HTTP tests land in Step 3.

### Step 3 — Admin `UsersController` and HTTP tests (2026-12-06, committed `7b2b806`)

- `ERP.API/Controllers/UsersController.cs`: `[Authorize(Roles = "Admin")]` on
  `api/users`; `GET` (paged/filtered), `GET {id}` (404), `PATCH {id}/activate|block|unblock|role`
  and an extra unified `PATCH {id}/status` (uses the Step 2 `UpdateUserStatusDto`, so the
  validator is not dead code). Self-block/self-role-change → 400; unknown id → 404 via
  `KeyNotFoundException`; invalid bodies → `ValidationProblem` with Ukrainian messages. XML
  `<summary>` docs on the controller and each action, matching `OutboxesController`; repo-wide
  `IncludeXmlComments` was not enabled.
- `ERP.IntegrationTests/UserAdminTests.cs` (10 tests, all green): 401 anonymous / 403
  Manager+Worker, list fields/filters/paging, details + 404, activate→login OK (second
  activate → 400 «вже активний»), block→login 403→unblock→login OK, unified `/status`
  activate/block/unblock, role change, self-block/self-role 400, 404 on every mutation with
  an unknown id, 400 + Ukrainian text for invalid/missing bodies.
- Fixed the service wording «уже» → «вже» in the two transition messages after the first
  focused run flagged the typo.
- `ERP.IntegrationTests/ReadModelTestSupport.cs` now owns `TestPassword` (`Erp_Test123!`);
  `TestFixture`, `RegistrationTests`, `ProfileTests`, `UpdateProfileTests`, `OrderStatusTests`
  and `UserAdminTests` reference it instead of repeating the literal.
- Focused run 10/10; the full suite runs before the commit.

### Step 4 — lazy `/admin` area and the user list (2026-12-07, committed `5bc98c5` + `4657fc6`)

- `features/admin/models/user.models.ts`: `UserRole` (0 Admin, 1 Manager, 2 WarehouseWorker),
  `UserStatus` (0 Active, 1 PendingApproval, 2 Blocked), `UserListItem`, `UserDetails`,
  `UserQuery`, `UpdateUserRoleRequest` and a local `PagedResult<T>` — camelCase, numeric enums
  because the API still has no `JsonStringEnumConverter`.
- `features/admin/utils/user-labels.ts`: `USER_ROLES`/`USER_STATUSES` dropdown order and the
  Ukrainian role/status labels + badge variants («Адміністратор», «Менеджер», «Комірник»;
  «Активний», «Очікує підтвердження», «Заблокований»).
- `features/admin/services/admin-users.ts`: `getUsers` (`search/status/role/page/pageSize`),
  `activate`, `block`, `unblock`, `updateRole`; all go through `ApiService`.
- `features/admin/pages/user-list/` (`UserList` + HTML/CSS): toolbar search/status/role,
  server paging (20/page), `erp-table` rows with role and status badges, row actions —
  «Активувати», «Заблокувати» (confirmation `UiModal`), «Розблокувати», «Змінити роль»
  (`UiModal` with a role select) — and a read-only «Ваш акаунт» on the current admin row.
  Toasts reuse the global `ToastService`; empty/loading/error states match other lists.
  `UiTable` was not used because it only renders text plus one shared action cell.
- `features/admin/admin.routes.ts`: `/admin` → redirect to `users`, `/admin/users`
  (`title: 'Користувачі'`). `app.routes.ts` mounts it lazily inside the `authGuard`ed
  `AppLayout`; the Admin-only guard lands in Step 5.
- `layout/sidebar`: new `nav-admin-users` link rendered only when `isAdmin()`, active on
  `/admin/users`.
- Tests: `user-list.spec.ts` (12), `admin.routes.spec.ts` (2), `sidebar.spec.ts` extended
  with role visibility (2). Focused run 16/16; full frontend suite **464/464** and
  `npx ng build` clean (new lazy `admin-routes` chunk).

### Step 5 — Admin route guard (2026-12-07, committed `ebcc7dc`)

- `core/guards/admin.guard.ts`: allows `role === 'Admin'`; anonymous → `/login` with
  `returnUrl`, Manager/Worker → `/dashboard`. It reads the role from
  `AuthService.currentUser()` (the login response value derived from the JWT payload), so no
  client-side token parsing. The API stays the hard boundary (`[Authorize(Roles = "Admin")]`
  on `UsersController` and `OutboxesController` — verified, no backend change needed).
- `app.routes.ts`: `canActivate: [adminGuard]` on the lazy `/admin` route (nested under the
  `authGuard`ed layout, so the anonymous branch is defensive).
- `core/guards/admin.guard.spec.ts` (4): Admin passes; Manager and WarehouseWorker redirect
  to `/dashboard`; anonymous redirects to `/login?returnUrl=/admin/users`.
- No 403 page: the UI redirects, while `/api/users/*` and `/api/core/outbox/*` return 403 for
  non-admins (already covered by `UserAdminTests` and `OutboxAdminTests`).
- Full frontend suite **468/468**; `npx ng build` clean.

### Step 6 — outbox admin page (2026-12-07, committed `4658dad` + `24ee4ba`)

- `features/admin/models/outbox.models.ts`: `OutboxMessage`, `OutboxPage`, `OutboxStatus`,
  `OutboxQuery`, `OutboxProcessNowResult`, `OutboxCleanupResult`; `status` is the backend's
  derived string (`Processed`/`Failed`/`Pending`), dates are ISO strings.
- `features/admin/utils/outbox-labels.ts`: Ukrainian status labels/badges and
  `shortEventType` (`ERP.Core.Events.OrderCreatedEvent` → `OrderCreatedEvent`).
- `features/admin/services/outbox.ts`: `getMessages`, `getStatus`, `retry`, `processNow`,
  `deleteProcessed` (`?olderThanDays=` inline because `ApiService.delete` takes no query map).
- `features/admin/pages/outbox-list/` (`OutboxList` + HTML/CSS): five status cards
  (pending/failed/processed/last delivery/checked), processed filter (`Усі`/`Необроблені`/
  `Оброблені`), 20-per-page paging, `erp-table` rows with status badges and error text,
  payload modal with pretty-printed monospace JSON (`.outbox-payload` built from design
  tokens), retry confirmation (processed rows warn about redelivery/idempotency),
  «Обробити зараз» (toast with `attempted`), «Очистити оброблені» (days input, default 7,
  `0` = all, validation ≥ 0), skeleton/empty/error states and reloads after every action.
- `admin.routes.ts`: `/admin/outbox` (`title: 'Черга повідомлень'`); sidebar gained
  `nav-admin-outbox` under the existing Admin-only block.
- No backend changes — the Stage 23 endpoints and their 401/403 coverage were reused.
- Tests: `outbox-list.spec.ts` (11), `admin.routes.spec.ts` grew to 3, `sidebar.spec.ts`
  now checks both admin links. Full frontend suite **480/480**; `npx ng build` clean.

### Final docs and verification (2026-12-07, committed `3ed6818`)

- `README.md`: Stages 1–25, new «Admin UI (`/admin`, Stage 25)» section, `Users` controller and
  `admin` frontend feature in the tree, `/api/users`/`/api/core/outbox` endpoint rows, `Blocked`
  login behaviour, Stage 25 row in the implemented table, test baseline 295 backend /
  480 frontend, and the stale «Stage 24+ migration» references corrected to Stage 30–38.
- `ERP.API.http`: new «Admin user management (Stage 25)» section (`GET /api/users`, details,
  activate/block/unblock/role/status); the Stage 23 outbox examples were re-checked and are
  current.
- HTTP E2E against the dev DB (API started with the `http` profile, then stopped): **25/25**
  checks — register → `PendingApproval` → login 403, admin login, list/search, activate →
  login 200, role → Manager, block → login 403 with the Ukrainian message, unblock → login 200,
  self-block/self-role-change 400, unknown id 404, anonymous 401, worker 403, outbox
  status/list/retry/process-now (`attempted=1`) and cleanup with a no-op window
  (`olderThanDays=99999`, `deleted=0`). The UI dark theme is token-based; the repo has no
  visual regression tooling.
- Final baseline: `dotnet test ERP.IntegrationTests` **295/295** (1 m 28 s), `ng test`
  **480/480** (59 files), `ng build` clean.

## Stage 23 — Transactional Outbox

### Step 1 — outbox infrastructure in `ERP.Core` (2026-12-04, committed as `331e735`, `243f0ca` + tests/docs)

- `ERP.Core/Entities/OutboxMessage.cs`: `Id` (Guid PK), `OccurredAt`, `ProcessedAt?`,
  `Type` (full CLR type name, ≤200), `Payload` (JSON text), `Error?` (≤2000),
  `Retries` (default 0), `MaxRetries` (default 5).
- `OutboxMessageConfiguration`: `Type` ≤200 required, `Payload` text required,
  `Error` ≤2000, DB defaults 0/5, `ProcessedAt` DESC index (NULLs first in PostgreSQL,
  so it serves the pending scan) and an `OccurredAt` index for archive cleanup. No
  cross-schema FK.
- `CoreDbContext.OutboxMessages` DbSet.
- `ERP.Core/Services/IOutbox.cs` + `Outbox.cs` (scoped): serializes with web JSON
  defaults (`OutboxJson.Options`) and saves immediately, so an ambient transaction on
  the same `CoreDbContext` commits/rolls back the row with the business change.
- `ERP.API/Extensions/CoreExtension.cs` registers `IOutbox → Outbox`; `Program.cs`
  calls `builder.ConfigureCore()` right after `ConfigureDbContext()`.
- Migration `20261204100641_AddOutboxMessages` generated and applied to the dev DB;
  the generated SQL confirms `core."OutboxMessages"` and the two indexes
  (`IX_OutboxMessages_ProcessedAt` DESC, `IX_OutboxMessages_OccurredAt`).
- `TestFixture` documents that the Core migration (run first) creates the table before
  any Outbox use.
- New `OutboxInfrastructureTests` (2): persists a pending serialized row with the
  expected defaults; a rolled-back transaction leaves no row. Both green.
- Build: `ERP.Core`/`ERP.API` 0 warnings, 0 errors; focused tests 2/2.

### Step 2 — polling publisher (2026-12-04, committed as `5cbf814` + tests/docs)

- `ERP.Core/Options/OutboxOptions.cs`: `Enabled` (true), `PollIntervalSeconds` (5),
  `BatchSize` (50), `MaxRetries` (5); bound from the new `Outbox` section in
  `appsettings.json`. `Outbox` also stamps `MaxRetries` on new rows.
- `ERP.Core/Services/OutboxProcessor.cs` (`BackgroundService`):
  - `PeriodicTimer` loop, first cycle immediately; interval `max(1, PollIntervalSeconds)`;
  - batch query `ProcessedAt IS NULL && Retries < MaxRetries`, ordered by `OccurredAt`,
    `Take(max(1, BatchSize))`;
  - resolves the CLR type by full name (`Type.GetType` + loaded-assembly scan),
    deserializes with `OutboxJson.Options` and publishes in a fresh DI scope;
  - success → `ProcessedAt = UtcNow`, clears `Error`; failure → `Retries + 1`, `Error`
    (≤2000), logs a warning and keeps going; a row at `MaxRetries` is skipped;
  - `RunOnceAsync()` is public for tests and the future `process-now` endpoint, and a
    `SemaphoreSlim` serializes cycles so polling and a manual run cannot double-publish;
  - shutdown: checks cancellation between messages, lets the in-flight publish finish;
    unprocessed rows stay pending for the next start.
- `CoreExtension`: binds `OutboxOptions`, registers `OutboxProcessor` as a singleton and
  exposes the same instance as the hosted service.
- `TestFixture` sets `Outbox:Enabled=false`; suites drive `RunOnceAsync()` explicitly or
  through the test HTTP client (see Step 3).
- Tests `OutboxProcessorTests` (3): publish + `ProcessedAt` + Analytics inline projection;
  unknown type → `Retries = 1` and a Ukrainian `Error`; a row already at `MaxRetries` is
  skipped and does not block a valid row. Full backend suite **257/257**.

### Step 3 — write-path wiring (2026-12-04, committed as `9d35459` + tests/docs)

- `SalesService` now injects `IOutbox`:
  - `CreateOrderAsync` keeps the transactional `mediator.Publish(OrderCreatedEvent)` for
    the stock decrement, then queues `OrderCommittedEvent` after commit (Finance invoice,
    CRM projection, Analytics order read model);
  - `UpdateOrderStatusAsync` keeps `OrderCancelledEvent` inside the transaction (stock
    return) and queues `OrderCancelledCommittedEvent` + `OrderStatusChangedCommittedEvent`
    after commit;
  - every enqueue is wrapped in try/catch + `ILogger`, so a committed sale/cancel never
    turns into an HTTP 500.
- `InventoryService` queues `WarehouseChangedEvent` and `StockLevelChangedEvent` after the
  business save/commit; `IMediator` was removed from the service because it no longer
  publishes inline.
- `CatalogService` queues `ItemChangedEvent` after the item is committed.
- `PurchaseOrderService` queues `PurchaseOrderReceivedEvent` after receive/repost;
  `IMediator` was removed there too.
- CRM has no publish sites of its own: its `OrderCommittedEvent` /
  `OrderStatusChangedCommittedEvent` handlers are now fed by the processor from rows
  written in `SalesService`.
- Tests: `TestFixture` builds the HTTP client with a `DrainOutboxHandler` that calls
  `OutboxProcessor.RunOnceAsync()` after every non-GET request. This preserves the Stage 22
  guarantee that a GET after a POST sees the projection while keeping delivery through the
  real outbox path. `DrainOutboxAsync()` is public for suites that need it explicitly.
- New `OutboxEnqueueTests` (3): creating an order writes `OrderCommittedEvent` and the
  processor creates the Finance invoice; a failed order (no stock) writes no committed
  row; cancelling writes both committed events. Full backend suite **260/260**.

### Step 4 - idempotent consumers (2026-12-04, committed as `473f3c7`, `8bac9bc`, `af5948d`)

- Audit of every `INotificationHandler` reachable from the outbox found the existing
  guards sufficient except for one real gap in Finance:
  - Finance `OrderCommittedEventHandler` created the `Invoice` header and its
    `InvoiceItems` in two `SaveChanges` calls. A failure between them (or a crash) left an
    invoice without lines, and the replay guard (`Invoices.OrderId` exists → skip) then
    kept it broken forever. Both writes now share one transaction (only started when the
    context has no ambient transaction), so the header and lines land atomically.
    `Invoices.OrderId` stays unique, so a concurrent duplicate delivery still cannot
    create a second invoice.
  - CRM: `CustomerOrder.OrderId` and `(OrderId, Type)` on `LoyaltyTransaction` are unique;
    `EnsureAsync` returns the existing projection and the ledger skips an existing
    `(OrderId, Type)`. `CustomerMetricsService.RecalculateAsync` recomputes from source,
    so a replay is a no-op. No change needed.
  - Analytics: the projector upserts `OrderReadModels` by `OrderId`, `StockLevelReadModels`
    by `(WarehouseId, ItemId)` and `StockMovementReadModels` by `MovementId`, and re-reads
    absolute source values, so a replay cannot duplicate or resurrect stale data. No change
    needed.
  - Inventory: `OrderCreatedEvent`/`OrderCancelledEvent` stay transactional; the
    outbox-delivered `PurchaseOrderReceivedEvent` already no-ops when a
    `Reference = "PO-{id}"` movement exists. No change needed.
- Restart resilience: the outbox row itself is the durable source (`OutboxProcessor`
  retries until the handler returns), and a lost read side is repaired by the existing
  `POST /api/analytics/read-models/rebuild` and `/reconcile`. A second path where the
  projector reads `core."OutboxMessages"` directly was deliberately not added - it would
  duplicate the processor's delivery responsibility.
- `ReadModelStatusDto.Outbox` + `OutboxBacklogDto` (new): `pending` (unprocessed and below
  `MaxRetries`), `failed` (unprocessed at `MaxRetries`, needs an Admin retry) and
  `lastProcessedAt`. `ReadModelStatusService` now also injects `CoreDbContext`; the Admin
  status endpoint returns the backlog next to the per-projection diagnostics.
- Tests:
  - `OutboxIdempotencyTests` (2, new): after an order is fully projected, the same
    `OrderCommittedEvent` row is replayed (clear `ProcessedAt`, run the processor) and the
    Finance invoice/items, CRM order, loyalty ledger/balance, order/stock read models and
    movement projection counts stay identical. The second test cancels an order with
    redeemed points, replays both `OrderCancelledCommittedEvent` and
    `OrderStatusChangedCommittedEvent`, and asserts the loyalty balance and ledger do not
    move again.
  - `ReadModelStatusTests.Status_ReportsOutboxBacklog`: seeds one pending and one at
    `MaxRetries` row, asserts `pending >= 1` / `failed >= 1`, then deletes both.
- Full backend suite **263/263** (260 + 3). `ERP.API` build clean; 3 pre-existing
  warnings in unrelated test files.

### Step 5 — Admin outbox endpoints (2026-12-05, committed as `d16d93a`, `1b73745`)

- `ERP.Core/DTOs/OutboxAdminDtos.cs` (new): `OutboxMessageDto` (id, type, derived
  `Status` = `Processed`/`Failed`/`Pending`, timestamps, retries, error, payload),
  `OutboxPageDto`, `OutboxQuery` (`processed`, `page`, `pageSize`), `OutboxStatusDto`,
  `OutboxProcessNowDto` and `OutboxCleanupDto`. Core keeps its own paging shape because it
  must not depend on the module DTOs.
- `IOutboxAdminService` + `OutboxAdminService` (new, scoped): list/filter with
  `pageSize` clamped to 100 and newest-first ordering; status counters
  (`pending` = unprocessed below `MaxRetries`, `failed` = at `MaxRetries`,
  `processed`, `lastProcessedAt`); `RetryAsync` clears `ProcessedAt`/`Error`/`Retries`
  (replaying a processed row is allowed - consumers are idempotent, Step 4);
  `ProcessNowAsync` delegates to the singleton `OutboxProcessor.RunOnceAsync`;
  `DeleteProcessedAsync` removes processed rows older than N days (`0` = all, negative
  → Ukrainian `InvalidOperationException` → 400).
- `OutboxesController` (`ERP.API/Controllers/OutboxesController.cs`, new) at
  `api/core/outbox` with class-level `[Authorize(Roles = "Admin")]`:
  `GET /`, `GET /status`, `POST /{id:guid}/retry` (404 with a Ukrainian message for an
  unknown id), `POST /process-now`, `DELETE /processed?olderThanDays=7`.
  XML summaries double as the Swagger description; no serializer changes were needed.
- `CoreExtension` registers `IOutboxAdminService → OutboxAdminService` (scoped).
- `OutboxAdminTests` (9, new): 401 anonymous on list/status/process-now; 403 for Manager
  (list/status/process-now) and WarehouseWorker (list/retry/delete); list filters
  `processed=false`/`true` and reports `totalCount`; status counts pending/failed/
  processed and `lastProcessedAt`; retry resets an exhausted row and the drained cycle
  delivers it (status `Pending` in the response, row processed afterwards, retries 0,
  error cleared); retry unknown id → 404; process-now attempts the pending row and marks
  it processed; cleanup deletes a 30-day-old processed row but keeps a fresh one;
  negative `olderThanDays` → 400.
- Full backend suite **272/272** (263 + 9). Build: 0 errors, only the 3 pre-existing
  warnings in unrelated tests.

### Step 6 — docs, durability test and manual E2E (2026-12-05, uncommitted)

- `README.md`: Stage 23 status, `core."OutboxMessages"` in the schema table,
  `OutboxMessage`/`IOutbox`/`OutboxProcessor` in the project map, a “Transactional outbox”
  section (atomic write, polling delivery, events that move through it, consumer
  idempotency contract, Admin endpoints, no broker until Stage 24+), the five
  `/api/core/outbox` rows in the API reference, and the Stage 23 row in “Implemented so far”.
  Backend-test count updated to 273.
- `ERP.API/ERP.API.http`: new “Transactional outbox (Stage 23)” section with pending and
  processed list calls, status, retry, process-now and cleanup examples.
- `OutboxDurabilityTests` (1, new): seeds a `Customer` + `Sales.Order`, enqueues an
  `OrderCommittedEvent` through `IOutbox` **without** any in-memory publish (simulating a
  crash between the business commit and MediatR), runs `OutboxProcessor.RunOnceAsync()`
  and asserts the Finance invoice, `crm."CustomerOrders"` row and
  `analytics."OrderReadModels"` row all exist; cleans up every row it created.
- Manual E2E against the dev stack (Postgres container + real API on `http://localhost:5001`):
  order → `OrderCommittedEvent` row plus the item/stock/warehouse events; 5 s polling set
  `ProcessedAt` and created exactly one invoice; `POST /{id}/retry` returned `Pending`,
  replay ran and the Finance handler logged “already exists; skipping” (still one invoice);
  a no-stock order returned 409 and added no outbox row; worker `/status` → 403;
  `DELETE /processed?olderThanDays=3650` → 200. Demo rows were removed afterwards and the
  outbox table is back to 0 rows.
- The optional Admin outbox page is not implemented: the plan explicitly allows deferring it
  to the Admin UI stage, and the API surface is complete.
- Verification: backend **273/273**, frontend **420/420**, `ng build` succeeds.
  `ERP.API.http`/docs changes are the only non-test diff.

### Next step

Stage 23 is complete on `features/stage-23_outbox-async-message-queue`. Stage 24 has started
on the same branch; Step 1 (chart library + frontend infrastructure) is done and Step 2
(backend analytics endpoints) is next. Remaining optional Stage 23 work: the Admin UI
“Outbox / черга повідомлень” page, now planned in Stage 25.

## Stage 24 — interactive charts & dashboards

### Step 1 — chart library and frontend infrastructure (2026-12-05, uncommitted)

- `erp-frontend/package.json`: `chart.js@^4.6.2` and `ng2-charts@^10.0.0`. v10 is the newest
  ng2-charts branch whose peer range is `@angular/core >=21`; v11 requires Angular 22.
  `@types/chart.js` is intentionally skipped — it is a deprecated stub, `chart.js` ships its
  own types.
- `src/app/core/utils/chart-colors.ts`: `ChartColors` interface (line/bar/pie palettes plus
  text, muted text, grid, tooltip and pie-border colours for both themes),
  `getChartColors(isDark)`, `chartColorAt(palette, index)` (wraps around) and
  `withAlpha(hex, alpha)` (non-`#rrggbb` input is returned unchanged).
- `src/app/shared/components/ui-chart/` (`ui-chart.ts`/`.html`/`.css`/`.spec.ts`): `UiChart`
  wraps ng2-charts `BaseChartDirective`.
  - inputs `type`, `data`, `options`, `height`, `loading`, `error`, `emptyMessage`, `id`;
  - the theme comes from the `ThemeService.theme()` signal, so toggling the theme recolours
    the chart without a reload (no `classList` sniffing);
  - explicit states: skeleton (`erp-skeleton`), inline error (`erp-alert--error`), empty state
    (`.erp-chart-empty`) and the canvas when data exists;
  - theme-aware default options (axes, grid, legend, tooltip) are deep-merged with caller
    options; palette colours are applied only to datasets that do not set their own, so a
    chart can still override a series colour.
- Bundle strategy: `provideCharts(withDefaultRegisterables())` is provided by the `Dashboard`
  component and `/dashboard` switched from `component:` to `loadComponent` in
  `app.routes.ts`. The `dashboard` chunk is 179 kB raw / 54 kB transfer and the initial bundle
  stays under the 500 kB budget; registering charts in `app.config.ts` pushed it over.
- Tests: `ui-chart.spec.ts` (6) — empty state, custom empty message, skeleton, inline error,
  light/dark palette difference and `withAlpha` hex-only behaviour. Frontend **426/426**
  (420 + 6); `ng build` succeeds with no budget warnings.
- No backend changes in this step.

### Step 2 — backend chart endpoints (2026-12-06, committed as `02b5996`, `d50bf11`, `37698c5`)

- `ERP.Modules.Analytics/DTOs/SalesDynamicsDto.cs` (`period`, `ordersCount`, `revenue`) and
  `OrdersByWarehouseDto.cs` (`warehouseId`, `warehouseName`, `orderCount`, `revenue`).
- `Queries/AnalyticsPeriod.cs` (internal): `MonthStart`, `Resolve(from, to)` and `EnsureUtc`.
  Defaults to the current UTC month, widens a bare `to` date (midnight) to the end of that
  day so `to=today` does not drop today's orders, and throws a Ukrainian
  `InvalidOperationException` when `to < from` (mapped to HTTP 400).
- `Queries/GetSalesDynamicsQuery.cs`: groups `OrderReadModels` by UTC year/month/day (or
  year/month), counts orders and sums `TotalAmount` in SQL, formats the bucket label
  (`yyyy-MM-dd` / `yyyy-MM`) in memory; `groupBy` accepts `day` (default) and `month`
  case-insensitively, anything else is a 400.
- `Queries/GetOrdersByWarehouseQuery.cs`: groups by `WarehouseId`/`WarehouseName`, counts
  orders, sums revenue, orders by count descending then name; warehouses without orders
  never appear.
- Both queries exclude `Cancelled` orders (they produce no revenue; same rule as the KPI
  summary) and use `AsNoTracking`.
- `AnalyticsController`: `GET /api/analytics/sales-dynamics?from=&to=&groupBy=` and
  `GET /api/analytics/orders-by-warehouse?from=&to=`; the class-level `[Authorize]` applies.
- `TopItemDto` / `top-items` deliberately not implemented: Stage 22 shipped no
  `OrderLineReadModel`, and the plan allows skipping that optional step.
- Tests: `AnalyticsSalesDynamicsTests` (6) and `AnalyticsOrdersByWarehouseTests` (5) — day/
  month buckets, default grouping, whole-day `to`, empty window 1970, invalid `groupBy` and
  reversed range → 400, anonymous → 401, cancelled orders excluded, warehouse ordering.
  Backend **284/284** (273 + 11).

### Next step

Stage 24 Step 3: frontend models and `AnalyticsService` methods for the two new endpoints.

### Step 3 — dashboard models and service methods (2026-12-06, committed as `44a5787`, `8f3e7ab`)

- `features/dashboard/models/dashboard.models.ts`: `SalesDynamicsPoint` (`period`,
  `ordersCount`, `revenue`; `period` is `yyyy-MM-dd` or `yyyy-MM`), `OrdersByWarehouse`
  (`warehouseId`, `warehouseName`, `orderCount`, `revenue`) and `ChartPeriod`
  (`day` | `month` | `all`). `TopItem` omitted — no matching endpoint. `all` is a UI range
  value and never reaches `groupBy`.
- `features/dashboard/services/analytics.ts`: `getSalesDynamics(from?, to?, groupBy?)` and
  `getOrdersByWarehouse(from?, to?)` through `ApiService`, with ISO-string bounds; the
  `groupBy` parameter is typed `'day' | 'month'` so `all` cannot leak to the API, and empty
  values are dropped by `ApiService` (the backend then defaults to the current UTC month).
- Tests: `analytics.spec.ts` +3 — sales dynamics sends `from`/`to`/`groupBy`, drops empty
  parameters, and orders-by-warehouse sends only the date bounds. Frontend **429/429**
  (426 + 3); `ng build` succeeds.
- `formatNumber` does not exist in this repo; counts use `formatQuantity` and money uses
  `formatMoney`/`formatCurrency`. Wiring those into chart labels/tooltips belongs to Step 4.

### Next step

Stage 24 Step 4: `SalesDynamicsChart` and `OrdersByWarehouseChart` components on the
dashboard (period/window selector, skeleton/empty/error states per chart).

### Step 4 — chart components on the dashboard (2026-12-06, committed as `f4ffdca`, `3576137`, `e6f22da`)

- `features/dashboard/components/sales-dynamics-chart/` (`ts`/`html`/`css`/`spec`): a
  presentational line chart of `revenue`; the tooltip adds `formatMoney(revenue)` plus
  `formatQuantity(ordersCount)`. A `select-sales-grouping` emits `groupingChange`
  (`day`/`month`) and the dashboard reloads. Bucket labels are formatted in UTC
  (`dd.MM` for day buckets, `MMM yyyy` for month buckets) so they never shift a day west
  of Greenwich.
- `features/dashboard/components/orders-by-warehouse-chart/`: doughnut (`cutout: 55%`,
  legend at the bottom) of `orderCount` per warehouse; the tooltip shows the count and the
  revenue.
- `Dashboard`: new signals for both datasets plus per-chart loading/error flags, loaded by
  `loadCharts()` from `ngOnInit` with `salesGrouping` defaulting to `month`. A new
  `select-dashboard-range` offers current month / 3 / 6 (default) / 12 months and computes
  an inclusive UTC window from the first day of the earliest month to now; a single-month
  range defaults the grouping to `day`, longer ranges to `month`. Each chart loads
  independently, so a failing endpoint leaves the other chart and the KPI cards intact.
- `dashboard.html`: range selector under the KPI cards, then both charts in
  `grid grid-cols-1 md:grid-cols-2 gap-6`, each inside `erp-card`.
- Chart.js typing note: `ChartOptions<'line'>`/`ChartOptions<'doughnut'>` are not assignable
  to the wrapper's `ChartOptions` (per-type narrowing), so the components type their
  computed options with the shared `ChartOptions` shape.
- Tests: `sales-dynamics-chart.spec.ts` (7), `orders-by-warehouse-chart.spec.ts` (6) and
  five new dashboard tests (default window, range switch, grouping reload isolation,
  independent failure, both empty states). Frontend **447/447** (429 + 18); `ng build`
  succeeds, `dashboard` chunk 232.7 kB raw / 68.1 kB transfer with no budget warning.

### Step 5 — dark theme, adaptive height and docs (2026-12-06, uncommitted)

- Adaptive height in `shared/components/ui-chart`: the `height` input now travels as the CSS
  custom property `--erp-chart-height` (`[style.--erp-chart-height]`) instead of an inline
  `height`, so the stylesheet can cap it. `.erp-chart` reads `var(--erp-chart-height, 320px)`,
  and `@media (max-width: 640px)` uses `min(var(--erp-chart-height), 240px)` — a smaller
  caller height is preserved and the media query is not defeated by inline styles.
- Theme switching already flows through `ThemeService.theme()` → `UiChart`'s computed
  `isDark`/`colors`/`chartData`/`chartOptions`, so `setTheme`/`toggle` recolours every chart
  without a reload; the palettes (lines/bars/pie, axis/legend/tooltip colours, grid, segment
  borders) live in `core/utils/chart-colors.ts`.
- Tests: `ui-chart.spec.ts` +2 — the height is exposed as the custom property, and flipping
  `ThemeService` to dark changes `isDark`, `colors().grid` and `chartOptions().color`.
  Frontend **449/449** (447 + 2); `ng build` clean.
- Docs: `README.md` now lists Stage 24 (chart endpoints, Chart.js/ng2-charts, lazy dashboard
  chunk, theme-aware `UiChart`, range selector, mobile height cap, 284/447 baseline) and
  `ERP.API/ERP.API.http` gained `sales-dynamics`/`orders-by-warehouse` examples; the plan
  records the Stage 22 read-model / Stage 23 delivery dependency and no new business rules.
- Manual browser E2E (dashboard loads both charts, theme toggle, range switch, mobile width)
  is still pending — it needs the API and `npm start` running.

### Step 6 — routing and navigation (2026-12-06, uncommitted)

- No code change: `/dashboard` already redirects from `''`, stays lazy under `authGuard` inside
  `AppLayout`, and `#nav-dashboard` keeps `routerLinkActive="bg-slate-800 text-white"`.
- Deliberately did not add an `/analytics` route — the plan keeps both charts on the main page.
- Manual browser E2E passed 2026-12-06 (API on :7001 + `npm start` on :4200): dashboard loads
  the KPI cards and both charts, the theme toggle recolours them, the day/month and range
  switches reload data (current month shows the empty states), and a 375px viewport keeps the
  single-column layout with the 240px chart cap. API-level check beforehand returned one
  `2026-11` month bucket (3 orders / 28 854 ₴) and `Main Warehouse` (3 / 28 854 ₴).
- Unrelated dev-data note: some seeded `core."Users"` names are stored as `????` (Cyrillic was
  sent in a non-UTF-8 request when those accounts were created), so old `CreatedBy` snapshots
  show question marks; the local rows were corrected by hand and it is not a Stage 24 defect.

### Next step

Stage 24 is complete and ready for a PR into `master` (backend 284/284, frontend 449/449,
manual E2E passed).

## Stage 22 — CQRS read models

### Completed

**Step 1 — read-side skeleton of `ERP.Modules.Analytics`** (2026-11-29, committed)

- Packages added to `ERP.Modules.Analytics.csproj`: `Microsoft.EntityFrameworkCore.Design`
  10.0.12 (`PrivateAssets=all`), `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3,
  `MediatR` 14.2.0; project references stay `ERP.Core`, `ERP.Modules.Inventory`,
  `ERP.Modules.Sales`.
- `AssemblyMarker` added and the Analytics assembly registered in
  `ConfigureMediatR()` (`ERP.API/Extensions/MediatRExtension.cs`).
- **Step 2 folded in** — the six read models and their Fluent configurations ship with
  this step because `AnalyticsDbContext`/the migration cannot compile without them:
  - `ItemReadModel` (`ItemId` PK, `Code`/`Name`, `BasePrice numeric(14,2)`, `UpdatedAt`),
    indexes `Code`, `Name`.
  - `WarehouseReadModel` (`WarehouseId` PK, `Name`, `Location`, `UpdatedAt`), index `Name`.
  - `StockLevelReadModel` (`Id` identity PK, `WarehouseId`, `ItemId`, denormalized
    `WarehouseName`/`ItemCode`/`ItemName`, `Quantity`, `UpdatedAt`), unique
    `(WarehouseId, ItemId)` + indexes `Quantity`, `WarehouseId`, `ItemName`.
  - `StockMovementReadModel` (`MovementId` PK = source movement id, `Type` stored as
    string, `Quantity`, `CreatedBy`, `CreatedAt`, item/warehouse snapshots,
    `TargetWarehouseId?`, `Reference?`, `ProjectedAt`), indexes `CreatedAt`, `Type`,
    `SourceWarehouseId`, `TargetWarehouseId`.
  - `OrderReadModel` (`OrderId` PK, `UserId`, `CustomerId?`, customer snapshot,
    `Status` as string, `WarehouseId`, `WarehouseName`, `TotalAmount numeric(14,2)`,
    `ItemsCount`, `CreatedAt`, `UpdatedAt`), indexes `(Status, CreatedAt)`, `CreatedAt`,
    `CustomerId`.
  - `ProjectionCheckpoint` (`Name` PK, `LastSourceId?`, `LastSourceAt?`,
    `LastSuccessAt?`, `LastError?`, `IsInitialized`, `UpdatedAt`); `ProjectionNames`
    constants (`Items`/`Warehouses`/`StockLevels`/`StockMovements`/`Orders`) and seeded
    rows with `IsInitialized = false`.
  - All dates are `timestamp with time zone`; no cross-schema FKs.
- `Data/AnalyticsDbContext.cs` on schema `analytics` with the six DbSets,
  `HasDefaultSchema("analytics")`, `ApplyConfigurationsFromAssembly`.
- `Options/AnalyticsOptions.cs` (`ProjectionMode`, `QueueCapacity`,
  `MovementPollSeconds`, `RebuildBatchSize`, `AutoBackfill`) bound from the new
  `Analytics` section in `ERP.API/appsettings.json` (`Background`, 10000, 30, 500,
  false).
- `AnalyticsDbContext` registered in `DbContextExtension` with the shared connection
  string; `ConfigureAnalytics()` now binds `AnalyticsOptions` and keeps the existing
  scoped `IAnalyticsService` (the read-join implementation still serves the dashboard
  until Step 5). Queue/projector/rebuild/reconcile/status and the two hosted workers are
  deliberately deferred to Steps 4 and 6, where those types exist.
- `TestFixture`: `AnalyticsDbContext` migrated **last** (source schemas already exist);
  settings `Analytics:ProjectionMode=Inline`, `Analytics:MovementPollSeconds=0`,
  `Analytics:AutoBackfill=false`.
- Migration `20261129092940_InitialAnalyticsReadModels` generated and applied to the dev
  DB. Verified directly: `analytics` schema has the six tables, five
  `ProjectionCheckpoints` rows all `IsInitialized=false`, and the migration row is in
  `public."__EFMigrationsHistory"`.
- Verification: `dotnet build ModuloERP.slnx` clean; `dotnet test ERP.IntegrationTests`
  → **222/222**; `npx ng test --watch=false` → 52 files / **416 tests**; `npx ng build`
  clean. No frontend code changed in this step.

### Modified files (Stage 22, step 1)

- `ERP.Modules.Analytics/ERP.Modules.Analytics.csproj` (packages)
- `ERP.Modules.Analytics/AssemblyMarker.cs`, `ProjectionNames.cs`, new
- `ERP.Modules.Analytics/Options/AnalyticsOptions.cs`, new
- `ERP.Modules.Analytics/Entities/{ItemReadModel,WarehouseReadModel,StockLevelReadModel,StockMovementReadModel,OrderReadModel,ProjectionCheckpoint}.cs`, new
- `ERP.Modules.Analytics/Data/Configurations/*.cs` (six configurations), new
- `ERP.Modules.Analytics/Data/AnalyticsDbContext.cs`, new
- `ERP.Modules.Analytics/Data/Migrations/*InitialAnalyticsReadModels*` (+ snapshot), new
- `ERP.API/Extensions/{DbContextExtension,MediatRExtension,AnalyticsExtension}.cs`
- `ERP.API/appsettings.json` (`Analytics` section)
- `ERP.IntegrationTests/TestFixture.cs` (Analytics migration + inline settings)
- `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md`

**Step 3 — write-side invalidation events** (2026-11-29, committed)

- New Core notifications:
  - `ItemChangedEvent` (+ `ItemChangeType.Created/Updated`) — id, code, name,
    base price, change type, `OccurredAt`.
  - `WarehouseChangedEvent` (+ `WarehouseChangeType.Created/Updated/Deleted`) — id,
    name, location, change type, `OccurredAt`.
  - `StockLevelChangedEvent` — only `WarehouseId`/`ItemId`/`OccurredAt`; projectors
    re-read the source row, so a replay cannot resurrect an old quantity.
- `CatalogService` now injects `IMediator` + `ILogger<CatalogService>` and publishes
  `ItemChangedEvent(Created)` after `SaveChangesAsync`.
- `InventoryService` now injects `IMediator` + `ILogger<InventoryService>`:
  - warehouse create/update/delete publish `WarehouseChangedEvent` with the matching
    `ChangeType` (delete carries the pre-delete snapshot);
  - `AdjustStockAsync` publishes one `StockLevelChangedEvent` after `SaveChangesAsync`;
  - `TransferStockAsync` publishes both legs only **after** `CommitAsync`, so a
    rolled-back transfer invalidates nothing.
- Every publish goes through a small helper that catches and logs. This is required
  because `AuditNotificationPublisher` rethrows handler failures; a projection problem
  must never turn a committed write into a 500. The same rule applies to the Analytics
  handlers added in Steps 5–6.
- Order/purchase events are **not** duplicated: Analytics will consume the existing
  post-commit `OrderCommittedEvent`, `OrderStatusChangedCommittedEvent`,
  `OrderCancelledCommittedEvent` and `PurchaseOrderReceivedEvent`.
- Added the `ERP.Core/CQRS/IQuery<out TResponse> : IRequest<TResponse>` marker for the
  read-side queries introduced in Step 5.
- No migration. Verification: `dotnet build ModuloERP.slnx` clean;
  `dotnet test ERP.IntegrationTests` → **222/222**. No new tests in this step because
  the events have no consumers until Steps 4–5; those steps assert the end-to-end
  projection behavior.

### Modified files (Stage 22, step 3)

- `ERP.Core/Events/{ItemChangedEvent,WarehouseChangedEvent,StockLevelChangedEvent}.cs`, new
- `ERP.Core/CQRS/IQuery.cs`, new
- `ERP.Core/Services/CatalogService.cs` (mediator/logger, post-commit publish)
- `ERP.Modules.Inventory/Services/InventoryService.cs` (mediator/logger, warehouse/stock events)
- `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md`

**Step 4 — projection queue + job types + ReadModelProjector + ReadModelProjectionWorker + StockMovementProjectionWorker (checkboxes 1–5)**
(2026-11-29; committed as `eba7d6d` (queue), `3bbee0e` (job types), `494ba26`
(`ReadModelProjector`), `94783ad` (`ReadModelProjectionWorker`), `edf11bc`
(`StockMovementProjectionWorker`) — the commit titles are shifted one position relative
to their content (e.g. `3bbee0e` carries the queue title), but the user approved them
as-is)

- `Projections/ReadModelJob.cs` — abstract record with an abstract
  `ProjectionName` (identifies which checkpoint owns the job, so the queue can mark
  the right projection as degraded).
- `Projections/IReadModelQueue.cs` — `bool TryEnqueue(ReadModelJob job)` and
  `int PendingCount`.
- `Projections/ReadModelQueue.cs` — singleton over a bounded
  `Channel<ReadModelJob>`: capacity from `Analytics:QueueCapacity` (non-positive
  fails fast at startup), `FullMode = BoundedChannelFullMode.DropWrite`,
  `SingleReader = true`. `TryEnqueue` never blocks; when the queue is full it logs
  a warning, marks the projection as degraded, and returns `false`. `PendingCount`
  reads `Reader.Count`.
- Degraded marking: fire-and-forget `MarkDegradedAsync` runs in a fresh scope
  (`IServiceScopeFactory` → scoped `AnalyticsDbContext`) and sets
  `ProjectionCheckpoint.LastError` + `UpdatedAt`; failures are logged, never thrown.
- Registered in `AnalyticsExtension` as `AddSingleton<IReadModelQueue, ReadModelQueue>`;
  the stale "Steps 4 and 6" comment was updated.
- `Projections/ReadModelJobs.cs` (committed as `f3493cc`) — the five concrete job
  types from the spec (`ProjectItemJob`, `ProjectWarehouseJob`, `ProjectStockLevelJob`,
  `ProjectOrderJob`, `ProjectMovementsJob`); each implements `ProjectionName` with
  the matching `ProjectionNames.*` constant so a dropped job marks the right
  checkpoint as degraded.
- **Environment note (important for future Channels usage):** this .NET 10.0.12
  installation ships a non-standard `System.Threading.Channels` — the enum is
  `BoundedChannelFullMode` (`Wait`/`DropNewest`/`DropOldest`/`DropWrite`; there is no
  `ChannelFullMode`), and `Channel<T>` exposes only `Reader`/`Writer` properties
  (`Writer.TryWrite(item)`, `Reader.Count`); the standard `Channel<T>.TryWrite`/`Count`
  do not exist. The runtime assembly matches the reference pack, so the custom API
  works at runtime.
**ReadModelProjector (checkbox 3, spec lines 133–139)** — committed as `9fe83e8`.

- `Projections/IReadModelProjector.cs` (new) — interface with the five project
  methods; `Projections/ReadModelProjector.cs` (new) — scoped implementation,
  injects `CoreDbContext`, `InventoryDbContext`, `SalesDbContext`,
  `AnalyticsDbContext`, `IOptions<AnalyticsOptions>`,
  `ILogger<ReadModelProjector>` (same pattern as `AnalyticsService`):
  - `ProjectItemAsync(itemId, deleted = false)` — upserts `ItemReadModel`, refreshes
    `ItemCode`/`ItemName` on affected `StockLevelReadModels`; when deleted, removes
    the item read row.
  - `ProjectWarehouseAsync(warehouseId, deleted = false)` — upserts/deletes
    `WarehouseReadModel`; on delete also removes that warehouse's
    `StockLevelReadModels` (movements are left untouched).
  - `ProjectStockLevelAsync(warehouseId, itemId)` — reads the absolute
    `inventory.Stocks` value; missing source row → delete read row; otherwise upsert
    by `(WarehouseId, ItemId)` pulling current `ItemCode`/`ItemName`/`WarehouseName`.
  - `ProjectOrderAsync(orderId)` — upserts `OrderReadModel` (`CustomerName`/`Phone`
    from the Stage 21 snapshots with `—` fallback, `ItemsCount`, `WarehouseName` from
    the warehouse read model), then refreshes stock levels for the order's
    warehouse/items. Orders without a warehouse project with placeholder warehouse
    `NoWarehouseId` (0) and `—` name, and skip the stock-level refresh.
  - `ProjectPendingMovementsAsync()` — reads checkpoint `LastSourceId`, batches
    `StockMovements` with `Id > LastSourceId` (`Analytics:RebuildBatchSize`, default
    500), upserts `StockMovementReadModels` by `MovementId`, and advances the
    checkpoint to the max processed `Id` in the same transaction.
- All source reads use `AsNoTracking`; upserts are EF find-by-key + update (no raw
  SQL / `ON CONFLICT` — no precedent in the codebase); deletions use the
  `ExecuteDeleteAsync(query)` extension (this trimmed EF Core build has no
  `RemoveAll` or `ExecuteDeleteAsync(predicate)`).
- Registered in `AnalyticsExtension` as `AddScoped<IReadModelProjector, ReadModelProjector>()`.
- Out of scope (per the spec): `StockMovementProjectionWorker` and the event handlers.
- Verification: `dotnet build ModuloERP.slnx` clean (0 warnings, 0 errors);
  `dotnet test ERP.IntegrationTests` → **222/222**. Note: the test fixture runs
  `Analytics:ProjectionMode=Inline`, so the queue/projector paths are not exercised
  by the existing tests — registration is verified via host startup. No frontend code
  changed.
- `detect-changes --scope all` → low risk, 1 symbol (`AnalyticsExtension`),
  0 affected processes.

**ReadModelProjectionWorker (checkbox 4, spec lines 140–143)** — committed as `94783ad`.

- `ERP.API/BackgroundServices/ReadModelProjectionWorker.cs` (new) — `BackgroundService`
  (same location/pattern as `ReorderBackgroundService`); drains `IReadModelQueue` and
  runs every job in its own DI scope via the scoped `IReadModelProjector`.
- Up to 3 attempts with a growing backoff (`BaseBackoff * attempt`: 1s, 2s); on the
  final failure it logs and records `ProjectionCheckpoint.LastError` in a fire-and-forget
  scope (same pattern as the queue's degraded mark — never throws), then continues
  with the next job.
- `Analytics:ProjectionMode=Inline` → logs and returns immediately (events project
  directly); registered unconditionally so the mode can be switched without code
  changes.
- `IReadModelQueue`/`ReadModelQueue` gained `ValueTask<ReadModelJob> ReadAsync(CancellationToken)`
  — the trimmed BCL has no implicit `ValueTask<T>` → `Task<T>` conversion (CS0029), so
  the interface returns `ValueTask<T>` directly; the channel reader exposes
  `ReadAsync` natively.
- Registered in `AnalyticsExtension` with `AddHostedService<ReadModelProjectionWorker>()`.
- Verification: `dotnet build ModuloERP.slnx` clean (3 pre-existing warnings in
  unrelated test files); `dotnet test ERP.IntegrationTests` → **222/222**. The fixture
  runs `ProjectionMode=Inline`, so the worker path is verified by host startup only.
  No frontend code changed.
- `detect-changes --scope all` → low risk, 3 files / 5 symbols, 0 affected processes.

**StockMovementProjectionWorker (checkbox 5, spec lines 144–146)** — committed as
`edf11bc`.

**Step 4 — event handlers (checkboxes 6–7, spec lines 147–156)** — implemented, uncommitted.

- Seven handlers in `ERP.Modules.Analytics/EventHandlers/`, all with primary-constructor
  injection of `IReadModelProjector` (scoped), `IReadModelQueue` (singleton),
  `IOptions<AnalyticsOptions>`, `ILogger<T>`; each wraps the projection in `try/catch`
  that logs and swallows so a projection failure never becomes an HTTP 500. `Inline` mode
  (`options.Value.IsInline`) awaits the projector directly; `Background` uses
  `TryEnqueue`.
  - `ItemChangedEventHandler` → `ProjectItemJob` (`ItemChangedEvent`).
  - `WarehouseChangedEventHandler` → `ProjectWarehouseJob` (`WarehouseChangedEvent`).
  - `StockLevelChangedEventHandler` → `ProjectStockLevelJob` + `ProjectMovementsJob`
    (`StockLevelChangedEvent`).
  - `OrderCommittedEventHandler` → `ProjectOrderJob` + `ProjectMovementsJob`
    (`OrderCommittedEvent`).
  - `OrderStatusChangedCommittedEventHandler` → `ProjectOrderJob`; `ProjectMovementsJob`
    only when `NewStatus == OrderStatus.Cancelled.ToString()`
    (`OrderStatusChangedCommittedEvent`).
  - `OrderCancelledCommittedEventHandler` → `ProjectOrderJob` + `ProjectMovementsJob`
    (idempotent with the status handler — `ProjectOrderAsync` is an upsert and the
    movements drain is checkpoint-based) (`OrderCancelledCommittedEvent`).
  - `PurchaseOrderReceivedEventHandler` → one `ProjectStockLevelJob` per line +
    `ProjectMovementsJob` (`PurchaseOrderReceivedEvent`).
- Spec line 156 (movements projection after commit) is satisfied by existing write paths:
  `InventoryService` publishes `StockLevelChangedEvent` only after
  `SaveChangesAsync`/`CommitAsync`, and the Sales/Purchasing committed events are published
  post-commit — no write-side change needed.
- `ReadModelProjectionTests` (`ERP.IntegrationTests/ReadModelProjectionTests.cs`, new) —
  8 tests covering the spec's test plan (line 227): item/warehouse create →
  `ItemReadModels`/`WarehouseReadModels`; adjust → stock level + inbound movement;
  transfer → both stock levels + transfer movement; order create →
  `OrderReadModels` (`Pending`, total, customer) + stock level; cancel → `Cancelled`
  status + stock restored + inbound movement; purchase receipt → stock level + inbound
  movement with `Reference = "PO-{id}"`; warehouse rename → names updated per the snapshot
  policy (stock-level names refreshed, movement names kept).
- Verification: `dotnet build ERP.API` clean (0 warnings, 0 errors);
  `dotnet test ERP.IntegrationTests` → **230/230** (222 existing + 8 new).
  `detect-changes --scope all` (with the new files staged) → low risk, 8 files, 0
  affected processes. No frontend code changed.

**Step 4 review (2026-11-30) — fixes applied before the commit**

- **Queue overflow was undetectable (real bug, fixed).** `BoundedChannelFullMode.DropWrite`
  drops the item but `TryWrite` still returns `true` (verified in a scratch console app
  against this runtime), so `TryEnqueue` never returned `false`, the "queue full" warning
  never fired, and no projection was ever marked degraded. Switched to `FullMode = Wait`
  + `TryWrite`: still non-blocking, but an honest `false` when the queue is full. Spec
  line 122 updated with the reason.
- **Movement drain race (fixed).** The queue worker (`ProjectMovementsJob`) and the
  safety-net sweep both call `ProjectPendingMovementsAsync`; with two scopes they could
  read the same `ProjectionCheckpoints["StockMovements"].LastSourceId` and race on the
  `StockMovementReadModels.MovementId` primary key. New `MovementProjectionGate`
  (singleton `SemaphoreSlim`) serializes the drain; registered in `AnalyticsExtension`.
- Projector: a missing checkpoint row is now saved immediately instead of being created
  lazily inside a batch; the drain logs the projected batch at `Debug`.
- `ReadModelQueueTests` (new, 3 tests) pins the overflow contract, FIFO order and the
  non-positive-capacity guard. It needs no database and is not in the `integration`
  collection.
- Comment fixes: the earlier "non-standard `PeriodicTimer`" note was wrong (the standard
  .NET name *is* `WaitForNextTickAsync`) and the queue XML doc no longer claims `DropWrite`.
- Verification: `dotnet build ModuloERP.slnx` clean; `dotnet test ERP.IntegrationTests`
  → **233/233** (230 + 3 queue tests).

- `ERP.API/BackgroundServices/StockMovementProjectionWorker.cs` (new) — `BackgroundService`
  (same location/pattern as `ReorderBackgroundService`); a `PeriodicTimer` fires every
  `Analytics:MovementPollSeconds` (safety net for missed events) and each tick drains
  pending stock movements via `IReadModelProjector.ProjectPendingMovementsAsync()` in
  its own DI scope through the scoped projector.
- `MovementPollSeconds <= 0` → logs "disabled" and returns immediately (the
  integration-test configuration); registered unconditionally so the interval can be
  flipped without code changes. It runs in both projection modes: in Inline mode the
  events project directly and this sweep only covers the missed movements.
- A failed sweep logs a warning and is retried on the next tick (no retry loop);
  `OperationCanceledException` during shutdown is swallowed so the host stops cleanly.
- **`PeriodicTimer` note:** `WaitForNextTickAsync(CancellationToken)` is the standard
  .NET API (returns `ValueTask<bool>`, `false` only when the timer is stopped);
  cancellation surfaces as `OperationCanceledException`. An earlier STATE entry claiming
  a non-standard BCL name was wrong — corrected 2026-11-30.
- Registered in `AnalyticsExtension` with `AddHostedService<StockMovementProjectionWorker>()`.
- Verification: `dotnet build ERP.API` clean (0 warnings, 0 errors);
  `dotnet test ERP.IntegrationTests` → **222/222** (the fixture runs
  `Analytics:MovementPollSeconds=0`, so the worker logs "disabled" and the test host
  verifies registration via startup only). No frontend code changed.

**Step 5 — MediatR read queries and controller switch-over** (2026-11-30, committed as
`a9b3039` (queries + DTO + plan), `fa4b792` (controller switch-over + retired services),
`ba42c9c` (query tests + `AnalyticsSummaryTests` + STATE))

- `Queries/GetDashboardSummaryQuery.cs` — `ItemsCount`/`WarehousesCount`/`ActiveOrdersThisMonth`
  from `ItemReadModels`/`WarehouseReadModels`/`OrderReadModels`; `monthStart` is built as
  `DateTimeKind.Utc` (Npgsql rejects Unspecified against `timestamptz`).
- `Queries/GetLowStockQuery.cs` — `StockLevelReadModels` filtered by threshold (default 5),
  ordered by `Quantity` then read-row `Id`; names come from the denormalized snapshot.
- `Queries/GetStockLevelsQuery.cs` — 404 gate on `WarehouseReadModels` (`KeyNotFoundException`
  → middleware 404), then the warehouse's `StockLevelReadModels` ordered by `Id` mapped to
  the existing `StockDto`. `StockDto.Id` is now the read-row id (opaque: the Angular
  `StockRow` only uses `itemId`/names/quantity).
- `Queries/GetStockMovementsQuery.cs` — reuses `StockMovementQuery` as the filter model
  (same query-string contract), filters warehouse on either leg, type, from/to (with a
  local `EnsureUtc`), clamps paging to 1..100, newest first by `CreatedAt`/`MovementId`;
  `StockMovementDto.Id` maps to the source `MovementId`.
- `Queries/GetReadModelStatusQuery.cs` + `DTOs/ReadModelStatusDto.cs` — counts, checkpoint
  flags/timestamps, `LastError`, `IsHealthy` and movement lag (max source movement id
  minus checkpoint — the only query that reads a source context, by design).
- `AnalyticsController` → `IMediator` (`GetDashboardSummaryQuery`, `GetLowStockQuery`);
  `StocksController` GETs → `GetStockLevelsQuery`/`GetStockMovementsQuery`, POSTs unchanged;
  new `ReadModelsController` (`api/analytics/read-models`, `[Authorize(Roles="Admin")]`)
  exposes `GET /status`. Rebuild/reconcile commands stay in Step 6.
- Deleted `Services/IAnalyticsService.cs`, `Services/AnalyticsService.cs`, their DI
  registration and the Inventory read methods `IInventoryService.GetStocksByWarehouseAsync`/
  `GetMovementsAsync` (+ the now-unused `EnsureUtc`); `InventoryService._coreDb` stays for
  the adjust/transfer responses.
- Tests: `ReadModelQueryTests` (5 tests: projected stock rows + names, 404 for an unknown
  warehouse, movement id mapping + type filter, paging + date filters incl. bare local
  bounds, status 401/403/200 with all five projections); `AnalyticsSummaryTests` now seeds
  source rows and projects them through `IReadModelProjector` before asserting deltas.
- Verification: `dotnet build ModuloERP.slnx` clean; `dotnet test ERP.IntegrationTests`
  → **238/238** (233 + 5 new). No frontend code changed (frontend switch-over is Step 7).
- GitNexus: `detect-changes --scope all` → low risk, 0 affected processes (after the index
  refresh the detector again over-matched shared symbol names; real surface is the four
  switched endpoints, all covered by tests).
- Step 5 is now fully checked: its last open checkbox (rebuild/reconcile commands via
  MediatR `IRequest`) was delivered with Step 6, as `ICommand<T>` commands over the new
  `ERP.Core/CQRS/ICommand.cs` marker.

### Committed slices (Stage 22, steps 4–5) and uncommitted Step 6

- Committed as `eba7d6d`: `ERP.Modules.Analytics/Projections/{ReadModelJob,IReadModelQueue,ReadModelQueue}.cs` (new),
  `ERP.API/Extensions/AnalyticsExtension.cs` (singleton registration, comment)
- Committed as `3bbee0e`: `ERP.Modules.Analytics/Projections/ReadModelJobs.cs` (new),
  `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (job-types checkbox)
- Committed as `494ba26`: `ERP.Modules.Analytics/Projections/{IReadModelProjector,ReadModelProjector}.cs` (new),
  `ERP.API/Extensions/AnalyticsExtension.cs` (scoped registration),
  `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (ReadModelProjector checkbox)
- Committed as `94783ad`: `ERP.API/BackgroundServices/ReadModelProjectionWorker.cs` (new),
  `ERP.Modules.Analytics/Projections/{IReadModelQueue,ReadModelQueue}.cs` (`ReadAsync` for the worker),
  `ERP.API/Extensions/AnalyticsExtension.cs` (`AddHostedService<ReadModelProjectionWorker>`),
  `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (worker checkbox)
- Committed as `a9b3039`: `ERP.Modules.Analytics/Queries/{GetDashboardSummaryQuery,GetLowStockQuery,
  GetStockLevelsQuery,GetStockMovementsQuery,GetReadModelStatusQuery}.cs` (new),
  `ERP.Modules.Analytics/DTOs/ReadModelStatusDto.cs` (new), spec
- Committed as `fa4b792`: `ERP.API/Controllers/{AnalyticsController,StocksController,ReadModelsController}.cs`,
  `ERP.Modules.Inventory/Services/{IInventoryService,InventoryService}.cs` (read methods removed),
  `ERP.API/Extensions/AnalyticsExtension.cs` (`IAnalyticsService` registration removed),
  `ERP.Modules.Analytics/Services/{IAnalyticsService,AnalyticsService}.cs` (deleted)
- Committed as `ba42c9c`: `ERP.IntegrationTests/{ReadModelQueryTests,AnalyticsSummaryTests}.cs`,
  `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (Step 5 checkboxes)

**Step 6 — backfill, rebuild, reconciliation and status** (2026-12-01/02, committed as
`0b5e9cf` (rebuild service), `44d5174` (reconcile/status/operations), `dd22132` (tests))

- `Core/Exceptions/OperationInProgressException.cs` (new) + an `ExceptionHandlingMiddleware`
  arm → **409** ("Operation in progress."). A second concurrent rebuild is a retryable
  client conflict, not a 500.
- `Projections/ReadModelRebuildGate.cs` (new) — singleton `SemaphoreSlim(1,1)` with
  `TryEnter()`/`Exit()`/`Dispose()`. A **scoped** semaphore cannot serialize requests
  arriving in different DI scopes (each gets its own instance), so the spec's "scoped +
  `SemaphoreSlim`" wording was implemented as a singleton gate; the rebuild endpoint
  refuses a concurrent run with 409 instead of queueing behind a slow full rebuild.
- `Projections/IReadModelProjector.cs` + `ReadModelProjector` extended:
  - `ProjectMovementAsync(int)` — single-row journal repair (absent source → delete read
    row), takes the movement gate because it may insert a `MovementId` the worker is
    about to insert;
  - `ProjectPendingMovementsAsync(CancellationToken)` — same drain, now cancellable;
  - `RebuildMovementsAsync(CancellationToken)` — delete all movement read rows, reset the
    `StockMovements` checkpoint, then drain the whole journal **while holding the gate
    once** (a gated drain called from inside a gated rebuild would deadlock);
  - the movement upsert body was factored into `UpsertMovementsAsync(...)` so the drain,
    the single-row repair and the rebuild share it; `GetOrCreateCheckpointAsync` likewise.
- `Services/ReadModelRebuildService.cs` (new, `IReadModelRebuildService`) — `RebuildAllAsync`
  / `RebuildAsync(names)`; canonical order items → warehouses → stock levels → movements
  → orders (stock levels read the projected item/warehouse names, orders the projected
  warehouse name); case-insensitive names, unknown name → `InvalidOperationException`
  (400) **before** the gate is taken, empty/null list → all; per projection it marks
  `IsInitialized=false` up front (honest status during a crash), deletes, refills in
  `Analytics:RebuildBatchSize` pages, then sets `IsInitialized=true`,
  `LastSuccessAt=UtcNow`, `LastError=null`; on failure it records `LastError` and rethrows.
  Movements are delegated to `RebuildMovementsAsync`; items/warehouses/stock levels/orders
  are rebuilt inline from `CoreDbContext`/`InventoryDbContext`/`SalesDbContext` read-only.
- `Services/ReadModelReconciliationService.cs` (new, `IReadModelReconciliationService`) —
  per projection compares source vs read counts, sums (item base price, stock quantity,
  movement quantity, order total) and key/value drift; repairs missing/stale keys through
  `ProjectItemAsync`/`ProjectWarehouseAsync`/`ProjectStockLevelAsync`/`ProjectMovementAsync`/
  `ProjectOrderAsync`; read rows whose source vanished are deleted (movements are
  append-only, so a vanished movement is just deleted); sources are never written. The
  movement check first drains pending movements. Errors are collected (max 25) per
  projection and never abort the other projections; returns
  `ReadModelReconciliationDto` (`CheckedAt`, totals + per-projection `SourceCount`,
  `ReadModelCount`, `SourceSum`, `ReadModelSum`, `Missing`, `Repaired`, `MaxSourceId`,
  `MaxReadModelId`, `Error`).
  - Deliberately does **not** refresh stock-level names after a warehouse rename:
    `ProjectWarehouseAsync` does not touch stock-level snapshots, and
    `RenameWarehouse_UpdatesReadModelKeepingSnapshots` pins the old snapshot. Reconcile
    therefore compares warehouse read rows only, never stock-level `WarehouseName`.
  - A repaired order/stock level refreshes its own row only; `ItemsCount` is compared
    against the current `sales.OrderItems` group count.
- `Services/ReadModelStatusService.cs` (new, scoped) — the Step 5 status logic moved out of
  `GetReadModelStatusQueryHandler`, which now just delegates. It is the only read service
  that touches a source context (`inventory.StockMovements` max id for the lag).
- `Core/CQRS/ICommand.cs` (new) — `ICommand<out TResponse> : IRequest<TResponse>`,
  mirroring the Step 5 `IQuery<TResponse>`, so the CQRS boundary is explicit
  (`LoggingBehavior` still logs every `Send`). This closes the one Step 5 checkbox that
  was left open because the commands only shipped with Step 6.
- `Commands/RebuildReadModelsCommand.cs` / `ReconcileReadModelsCommand.cs` (new) —
  `ICommand<T>` records (write-side, never `IQuery`). They are JSON-serializable for
  `LoggingBehavior`.
- `ReadModelsController` — `POST /rebuild` with
  `[FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]` (`null`/empty body = all
  projections) and `POST /reconcile`; class-level `[Authorize(Roles = "Admin")]` already
  covers both.
- `DTOs/ReadModelRebuildDto.cs`, `DTOs/ReadModelReconciliationDto.cs`,
  `DTOs/RebuildReadModelsRequest.cs` (new).
- `BackgroundServices/AnalyticsBackfillHostedService.cs` (new) — registered
  unconditionally, waits 20 s, exits unless `Analytics:AutoBackfill=true`, then rebuilds
  everything if any checkpoint is `IsInitialized=false`; failures are logged and never
  stop the host. `TestFixture` keeps `AutoBackfill=false`.
- `AnalyticsExtension` — registers `ReadModelRebuildGate` (singleton),
  `ReadModelStatusService`, `IReadModelRebuildService`, `IReadModelReconciliationService`
  (scoped) and `AnalyticsBackfillHostedService`.
- Tests (5 new suites + a shared helper, 14 tests): `ReadModelTestSupport` (HTTP/DB
  helpers, `ResetAnalyticsAsync` simulating a fresh migration), `ReadModelRebuildTests`
  (full rebuild restores every projection and the checkpoints, twice is idempotent,
  selective rebuild touches only the requested projection, unknown name → 400),
  `ReadModelReconciliationTests` (deleted + tampered rows repaired without touching
  sources; a consistent read side reports zero repairs and equal sums),
  `ReadModelStatusTests` (counts mirror sources, `lag == 0` after rebuild, a recorded
  `LastError` makes the projection unhealthy but keeps its rows), `ReadModelIdempotencyTests`
  (replayed `StockLevelChangedEvent`, repeated `ProjectStockLevelAsync`/`ProjectPendingMovementsAsync`
  do not duplicate rows or move the checkpoint), `ReadModelAuthTests` (401 anonymous, 403
  Manager/WarehouseWorker, Admin 200 on all three, WarehouseWorker still reads
  stocks/movements).
- Verification: `dotnet build ModuloERP.slnx` clean (0 errors; the only warning is the
  pre-existing `QuickItemReceiveTests.cs:55` CS8602); `dotnet test ERP.IntegrationTests`
  → **252/252** (238 + 14).
- Dev-DB backfill (plan line 201): the one-off
  `POST /api/analytics/read-models/rebuild` (Admin) was executed against the dev database
  on 2026-12-02, so the read endpoints serve populated data.
- `README.md` migration order (plan line 204): the migration list now ends with
  `AnalyticsDbContext` and the verify paragraph names the `analytics` tables instead of
  claiming the module has no context; `TestFixture` already migrates Analytics last. The
  broader README/`.http` rewrite remains the documentation step.

### Modified files (Stage 22, step 6)

- Committed as `0b5e9cf`: `ERP.Core/CQRS/ICommand.cs`, `ERP.Core/Exceptions/OperationInProgressException.cs`,
  `ERP.API/Middleware/ExceptionHandlingMiddleware.cs`, `ERP.Modules.Analytics/Projections/ReadModelRebuildGate.cs`,
  `ERP.Modules.Analytics/Projections/{IReadModelProjector,ReadModelProjector}.cs`,
  `ERP.Modules.Analytics/DTOs/ReadModelRebuildDto.cs`,
  `ERP.Modules.Analytics/Commands/RebuildReadModelsCommand.cs`,
  `ERP.Modules.Analytics/Services/ReadModelRebuildService.cs`, `ERP.API/Extensions/AnalyticsExtension.cs`
- Committed as `44d5174`: `ERP.Modules.Analytics/DTOs/{ReadModelReconciliationDto,RebuildReadModelsRequest}.cs`,
  `ERP.Modules.Analytics/Services/{ReadModelReconciliationService,ReadModelStatusService}.cs`,
  `ERP.Modules.Analytics/Commands/ReconcileReadModelsCommand.cs`,
  `ERP.Modules.Analytics/Queries/GetReadModelStatusQuery.cs`,
  `ERP.API/Controllers/ReadModelsController.cs`,
  `ERP.API/BackgroundServices/AnalyticsBackfillHostedService.cs`, `ERP.API/Extensions/AnalyticsExtension.cs`
- Committed as `dd22132`: `ERP.IntegrationTests/{ReadModelTestSupport,ReadModelRebuildTests,
  ReadModelReconciliationTests,ReadModelStatusTests,ReadModelIdempotencyTests,ReadModelAuthTests}.cs`,
  `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (Step 6 checkboxes)
- Each slice was built in isolation (`git stash` of the later slices) and the final tree
  passed the full suite. The new `ICommand.cs` was added in `0b5e9cf` to close the one
  Step 5 checkbox.

### Step 7 — frontend switch-over (2026-12-02, committed as `dee2201`)

- `StockManagement.save()` passes the adjust/transfer POST response to
  `onSaved(row)` and upserts it into the local `stocks` signal instead of calling
  `loadStocks()`. Existing rows keep their read-model `id`; a newly created stock row is
  appended. Transfer updates only the source row (the target warehouse is not on screen).
- Failure paths leave the row untouched and keep the inline error; the ceiling validator
  and `availableHint()` read the updated signal immediately.
- No contract changes: `dashboard.models.ts`, `inventory.models.ts`, dashboard/list URLs
  and `/api/orders` stay as they were. `WarehouseList` needed no change (its accordion
  cache holds stock rows; the warehouse title comes from the reloaded list).
- `stock-management.spec.ts` gained four cases: adjust updates in place, adjust appends a
  new row, transfer updates the source row, and a failed operation leaves the row alone —
  each asserting no extra `getStocks` call.
- `ARCHITECTURE.md` refreshed for Stage 22: seven schemas, the Analytics read models and
  projection pipeline, the new read flow, 409 for `OperationInProgressException`,
  rebuild/reconcile/status and the Analytics migration order.

### Verification (Stage 22, step 7)

- `npx ng test --watch=false --include .../stock-management.spec.ts` → 18/18.
- Full frontend suite → 419/420. The single failure was the pre-existing
  `discount-list.spec.ts > loads and renders` (CRM), reproduced with the Step 7 changes
  stashed. Root cause found during Step 8: the fixture's `validFrom`/`validTo` were real
  dates that expired on 2026-12-01, so the "active" rule rendered "Завершено". The
  fixture is now pinned to 2020-01-01…2099-12-31 (and the prefill assertion updated);
  full suite is **420/420**.
- `npx ng build` → succeeded (`dist/erp-frontend`).
- Backend untouched in this step.

### Modified files (Stage 22, step 7)

- `erp-frontend/src/app/features/inventory/pages/stock-management/stock-management.ts`
- `erp-frontend/src/app/features/inventory/pages/stock-management/stock-management.spec.ts`
- `ARCHITECTURE.md`
- `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md` (Step 7 checkboxes)

### Step 8 — documentation and final verification (2026-12-02, complete)

**Documentation**

- `README.md` rewritten for Stage 22:
  - status line now covers Stages 1–22; repo map treats `ERP.Modules.Analytics` as a real
    context (`AnalyticsDbContext`, projections, rebuild/reconcile/status) instead of a
    read-only helper, and lists the three new Core events + `ReadModelsController`;
  - the schema table gained the `analytics` row (all six tables and their purpose);
  - a new **CQRS read models** section documents the write/read boundary, the projection
    events (incl. `StockLevelChangedEvent` carrying only the key), `ProjectionMode`
    (`Background` production / `Inline` tests), `AutoBackfill`, eventual consistency and
    the local `StockManagement` upsert, the Admin operations and the snapshot policy;
  - API reference rows for summary/low-stock/status/rebuild/reconcile and the moved stock
    GETs; migration order + one-off backfill; configuration notes; gotchas; docs/roadmap
    (Stage 23 = Outbox, no guaranteed delivery in Stage 22).
- `ERP.API.http` gained a Stage 22 section with `GET /api/analytics/summary`,
  `/low-stock`, `/api/stocks/{id}`, `/api/stocks/movements`,
  `GET /api/analytics/read-models/status`, `POST /rebuild` (all + selected) and
  `POST /reconcile`, with the eventual-consistency and Admin-token notes.
- `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md`: Step 8, the frontend test-plan items
  and every readiness criterion are now ticked with the actual results; the item-rename
  bullet was corrected (only warehouse rename is reachable through the API).

**Test fix (needed for a green baseline)**

- `discount-list.spec.ts` used `validFrom`/`validTo` values that expired on 2026-12-01,
  so the "active" rule started rendering "Завершено". Pinned the fixture to
  2020-01-01…2099-12-31 and updated the prefill assertion. Spec 12/12; full suite
  420/420.

**Manual E2E (2026-12-02, running API + dev PostgreSQL, Admin token)**

- Status: all five projections initialized/healthy; read-model counts equal the source
  counts (items, warehouses, stock levels, movements, orders).
- Created warehouse + item → projections updated. Adjust 10 → stock level 10 + Inbound
  movement. Transfer 4 → source 6 / target 4 + Transfer movement.
- Created a CRM customer and an order (qty 2) → `OrderReadModels` + active count updated,
  stock 6 → 4, `Outbound` movement present; cancelled → `Cancelled`, stock back to 6,
  `Inbound` movement present.
- Purchase order → order → receive → stock 6 → 11, `Inbound` movement with
  `Reference = PO-{id}`.
- Warehouse rename → `WarehouseReadModels` updated; stock-level and movement snapshots
  keep the old name (historical rows not rewritten).
- Full rebuild: 5 projections, counts unchanged (no duplication), all healthy; reconcile:
  source = read = 43, missing = 0, repaired = 0; summary matches the source.
- Restart: stopped/restarted the API → status still 5/5 initialized/healthy. Deleted one
  movement read row → `POST /rebuild` restored it (19/19); deleted one stock-level row →
  `POST /reconcile` reported missing = 1 / repaired = 1 and restored it; final parity
  6/6, 5/5, 7/7, 19/19, 6/6.
- UI: Stage 22 changed only `stock-management.ts` + its spec (no HTML/SCSS/CSS), so the
  Stage 21 dark-mode/responsive table styles are unchanged; `ng test`/`ng build` green.

**Verification**

- `dotnet test ERP.IntegrationTests` → **252/252**.
- `npx ng test --watch=false` → 52 files / **420/420**.
- `npx ng build` → succeeded (`dist/erp-frontend`).
- E2E scripts lived in the temp directory only; no test-only files were added to the repo.

### Modified files (Stage 22, step 8)

- `README.md`
- `ERP.API/ERP.API.http`
- `erp-frontend/src/app/features/crm/pages/discount-list/discount-list.spec.ts` (date-pinned fixture)
- `Docs/STATE.md`, `Docs/Stages/Stage 22_CQRS-Read-Models-Plan.md`

### Next step (after Stage 22)

1. Stage 23 — Transactional Outbox (guaranteed delivery, then a later move of
   `/api/orders` to a read model with read-your-writes).
2. No Stage 22 follow-ups are open; the dev DB already holds the analytics migration and
   a completed rebuild.

## Stage 21 — CRM / customers / loyalty (complete, including manual E2E)

### Completed (Stage 21)

**Step 1 — backend module skeleton** (2026-11-20, committed)

- New `ERP.Modules.CRM` (net10.0) referenced from `ModuloERP.slnx` and `ERP.API`;
  packages mirror Purchasing (EF Core Design 10.0.12, Npgsql 10.0.3, MediatR 14.2.0,
  FluentValidation 12.1.1). Project references Core and Sales (read-only).
- `CrmDbContext` on schema `crm` + `crm."CustomerCodeSeq"` sequence; `Customers.Code`
  defaults to `'CUS-' || lpad(nextval('crm."CustomerCodeSeq"')::text, 6, '0')`.
- Entities written at their **full final shape** in one `InitialCrm` migration (unlike
  the Stage 20 "minimal, then extend" style): `Customer`, `CustomerInteraction`,
  `CustomerOrder`, `LoyaltyAccount`, `LoyaltyTransaction`, `DiscountRule`; enums
  `CustomerStatus`, `InteractionType`, `LoyaltyTier`, `LoyaltyTransactionType`,
  `DiscountType`, `RfmSegment`.
- `CustomerOrder.Status` reuses `ERP.Modules.Sales.Entities.OrderStatus` (stored as a
  string) so the values can never drift from Sales.
- `LoyaltyAccount` concurrency: `entity.Property<uint>("xmin").IsRowVersion()`.
  Npgsql 9+ **removed** `UseXminAsConcurrencyToken`; the row-version mapping is skipped
  by the migration SQL generator, so no real column is created and the entity needs no
  CLR version property.
- Core contracts/events: `ICustomerDirectory` + `OrderCustomerQuote` (contract only —
  the implementation is registered in Step 4), new `OrderStatusChangedCommittedEvent`,
  and `OrderCommittedEvent` extended with `CustomerId`/name/phone/subtotal/discount/points.
- Wiring: `CrmExtension` (options + validator scan), `DbContextExtension`, `Program.cs`,
  `ConfigureMediatR`, `appsettings.json` `Crm` section, and `TestFixture` (CRM migrates
  **before** Sales; `Crm:SegmentRefreshEnabled=false`).
- Migration `20261120142153_InitialCrm` generated and applied to the dev database.
- Verification: `dotnet build ModuloERP.slnx` clean; `dotnet test ERP.IntegrationTests`
  → 140/140; `detect-changes --scope all` → low risk, 0 affected processes.

**Step 2 — customer base + interaction history** (2026-11-21, committed)

- `CustomerService`/`ICustomerService`: create (customer + `LoyaltyAccount(Bronze, 0)`
  in one `SaveChanges`), update, status change, paged search (ILike on name/code/email
  plus equality on the normalized phone), filters `status`/`tier`/`rfmSegment`, sort
  `name|ltv|lastOrder|created`, customer card with metrics + loyalty, append-only
  interaction timeline (newest first, author from `User.Identity.Name`), loyalty ledger read.
- `PhoneNormalizer` (`0XX…` / `+380…` / `380…` / 9-digit → `+380XXXXXXXXX`);
  `SaveCustomerValidator`, `UpdateCustomerStatusValidator`, `CreateInteractionValidator`
  (future `OccurredAt` rejected with a 5-minute clock-skew allowance).
- `CustomersController` at `api/crm/customers` — reads open to every authenticated user
  (the Sales picker needs them), writes `Admin,Manager`; 8 routes. `quote`,
  `points/adjust`, `recalculate-metrics` and `reconcile` stay deferred to Steps 4–5.
- `DuplicateResourceException` in Core + a middleware arm → **409**; a Postgres `23505`
  from the unique phone/email indexes is translated to the same 409 (race backstop).
- Fixed `Customer.Code`: now `= null!` so EF omits the column and the
  `crm."CustomerCodeSeq"` default applies (a `string.Empty` initializer made EF write
  `''`, which broke the unique index on the second customer).
- DTOs: one `SaveCustomerDto` for POST/PUT (like `SaveSupplierDto`), plus
  `CustomerListDto`, `CustomerDetailsDto`, `CustomerQuery`, `UpdateCustomerStatusDto`,
  `CreateInteractionDto`, `InteractionDto`, `LoyaltyLedgerDto`, `PagedResult<T>`.
  `RfmSegment` serializes as a stable string key; the other enums stay numeric.
- Tests: `CrmCustomerTests` (10) + `CrmInteractionTests` (4); suite 154/154;
  `has-pending-model-changes` clean (no migration needed).

**Step 3 — Sales `CustomerInfo` → `CustomerId` + data migration** (2026-11-22)

- `sales."Orders"` now stores a customer **reference + snapshot**: `CustomerId?`
  (nullable only for legacy rows), `CustomerName` (≤200), `CustomerPhone` (≤32),
  `Subtotal`/`DiscountPercent`/`DiscountAmount`/`PointsRedeemed`/`PointsDiscountAmount`/
  `TotalAmount` (all `numeric(10,2)`). The `jsonb` `CustomerInfo` column is gone.
  `OrderConfiguration` adds indexes on `CustomerId` and `CreatedAt`.
- `CreateOrderDto` is now `{ warehouseId, customerId, redeemPoints, items[] }`;
  `RedeemPoints` defaults to 0 and is validated `>= 0`, `CustomerId` is required.
  `OrderDetailsDto` exposes the snapshot + amount breakdown instead of `CustomerInfo`.
- `ISalesService.GetOrdersAsync(int? customerId = null)` and
  `GET /api/orders?customerId=` filter for the customer card (additive; paging/status
  filters unchanged).
- `SalesService.CreateOrderAsync` computes `Subtotal` from the grouped lines, then calls
  `ICustomerDirectory.GetForOrderAsync(customerId, subtotal, redeemPoints)` and persists
  the returned quote verbatim — Sales never prices a customer itself.
  `OrderStatusChangedCommittedEvent` is published after commit for CRM (failures logged,
  never surfaced as 500).
- **Minimal `CustomerDirectory`** (`ERP.Modules.CRM/Services/CustomerDirectory.cs`,
  registered in `CrmExtension`): resolves the customer (404 → `KeyNotFoundException`),
  rejects `Blocked`/`Inactive` (400 → `InvalidOperationException`) and returns the plain
  subtotal with tier only. Discounts and real redemption are Step 4 work — the class body
  is the replacement target, the Sales contract does not change again.
- Migration `20261122083632_ReplaceCustomerInfoWithCrm` (hand-written backfill): adds the
  columns, reads `CustomerInfo` keys `name`/`Name`, `phone`/`Phone` case-insensitively,
  normalizes phones, reuses an existing CRM customer by normalized phone then lower(name)
  (so **Down → Up is idempotent**), creates `Клієнт #<orderId>` for empty payloads, inserts
  `crm."Customers"`/`"CustomerOrders"`/`"LoyaltyAccounts"` + one `Backfill`
  `LoyaltyTransaction` per earning customer, sets `Subtotal = TotalAmount` with zero
  discounts/points, then **drops `CustomerInfo`**. `Down` re-adds the column and restores
  `{"name":…,"phone":…}` from the snapshots without touching CRM data.
- `InvoiceService`/`OrderCommittedEventHandler` (Finance) now read `CustomerName` and
  `Subtotal` from the event/snapshot; `CustomerInfo` jsonb is still written on the invoice
  for backward compatibility with the invoice DTO.
- Migration order is a hard dependency: **CRM before Sales**. `TestFixture` migrates CRM
  first; README/AGENTS.md lists were reordered to match.
- Tests: new `CrmSalesOrderTests` (6 — snapshot persistence, inactive/blocked rejection,
  unknown customer 404, `customerId` filter, no `customerInfo` in the response) and
  `TestFixture.CreateCustomerAsync` helper; the 5 existing order/stock test classes moved
  to `customerId`. New `SalesAuthTests` (3) closes the missing Sales auth coverage and
  pins the documented policy: anonymous 401 on list/detail/create/status, a
  `WarehouseWorker` may read **any** order (the list is company-wide by design, Stage 10)
  but gets 403 on `PATCH /status` without the order moving, and a Manager may transition
  Pending → Paid. Suite **163/163**; `has-pending-model-changes --context SalesDbContext`
  clean; dev DB migrated and the legacy order backfilled (`CUS-000001`, phone normalized).
- The Angular sales UI is intentionally out of sync until Step 9 (`order-create` still
  posts `customerInfo`, `order-list` still parses it); no compatibility shim was added.
- **Read policy (decided, documented, tested):** order reads stay company-wide — the
  controller is `[Authorize]` only, so any authenticated user can list and read any order
  by id. That is not an IDOR regression because `GET /api/orders` already returns every
  order; the single-item route adds no reach. `SalesAuthTests` now pins it, so changing the
  policy later is a deliberate edit. `GET /api/orders` is still **unpaged** and README's
  "paged + status filter" wording is stale — tracked as a follow-up, not Step 3 work.

**Step 4 — LTV tiers, discount resolution, points ledger and quote** (2026-11-24)

- **No migration.** All six CRM entities/indexes came from `InitialCrm`;
  `has-pending-model-changes --context CrmDbContext` is clean.
- `Options/LoyaltyTierCatalog`: Bronze 0/0 %, Silver 10 000/3 %, Gold 50 000/5 %,
  Platinum 150 000/7 % with `Resolve(ltv)` and `BaseDiscountPercent`/`UkrainianName`.
  Kept in code (product rule, not deployment config); the UI reads it through the API.
- `DiscountService.ResolveAsync(customer, subtotal)`: base tier percentage vs the single
  best active rule. Filters run in SQL (`IsActive`, `ValidFrom`/`ValidTo` window,
  `AppliesToTier`, `AppliesToSegment` against the **stored** `RfmSegment`, `MinOrderAmount`);
  `Percent` → `round(subtotal × Value/100, 2)`, `Fixed` → `Value`. Winner by largest
  amount, then higher `Priority`, then newer `Id`; capped at `subtotal`. A rule that
  **ties** the tier base wins (explicit campaign, name is snapshotted). Fixed amounts are
  converted back to a share for `DiscountPercent`.
- `LoyaltyMath`: `EarnedPoints(total, PointsPerHundred) = floor(total/100) × PointsPerHundred`
  (used by Step 5, defined once) and `MaxRedeemable(balance, subtotal, discount, maxPercent)`
  = `min(balance, floor(subtotal × maxPercent/100), floor(subtotal − discount))`. 1 point = 1 UAH.
- `LoyaltyService.AdjustAsync(customerId, points, reason, actor)`: signed `Points` (negative =
  debit, reason mandatory), one ledger row + balance in one `SaveChanges`, retried up to 3×
  on the `xmin` concurrency token by reloading and re-applying the delta. A debit below zero
  throws `InvalidOperationException` → 400. Creates a Bronze/0 account only if one is missing.
- **`CustomerDirectory` is now the real quote and stays strictly read-only**: missing
  `LoyaltyAccount` falls back to Bronze/0 with **no write**; rejects `Blocked`/`Inactive`
  (400) and unknown ids (404); clamps `redeemPoints` to `MaxRedeemable` and returns the
  applied count + `MaxRedeemablePoints`. Because the quote writes nothing, the Sales
  transaction never touches the CRM context; point *reservation* moves to the Step 5
  post-commit `OrderCommitted` handler (idempotent via `(OrderId, Type)`), which redeems the
  available balance and logs any shortfall under concurrency.
- `OrderCustomerQuote` gained `MaxRedeemablePoints` (trailing optional param) so the Sales
  quote and the CRM preview share one shape.
- Endpoints: `POST /api/crm/customers/{id}/quote` (authenticated, read-only),
  `POST /api/crm/customers/{id}/points/adjust` (Admin),
  `GET/POST/PUT/DELETE /api/crm/discount-rules` (Admin,Manager read / Admin write;
  delete is a soft `IsActive=false`), `GET /api/crm/loyalty/tiers` (authenticated).
  `DiscountRuleDto.AppliesToSegment` keeps the per-property string-enum converter;
  `LoyaltyTier`/`DiscountType` stay numeric.
- Tests: `CrmDiscountTests` (15), `CrmLoyaltyTests` (7), `CrmDiscountRuleTests` (8);
  suite **193/193**. Rules are scoped to non-Bronze tiers and the rule table is cleared
  per test so the shared container cannot leak state between classes.
- `TestFixture.SeedLoyaltyAsync(customerId, tier, pointsBalance, segment)` seeds the
  account/RFM that Step 5 metrics would normally assign.
- Step 4 deliberately leaves event handlers, `CustomerOrder` projection, LTV/RFM
  recalculation, tier *assignment*, background refresh and reconcile to Step 5.

**Step 5 — order-driven loyalty, metrics and RFM** (2026-11-24)

- **No migration.** Everything Step 5 writes was already in `InitialCrm`;
  `has-pending-model-changes --context CrmDbContext` is clean.
- `Services/RfmCalculator` (pure, no DI): R ≤30 d = 5, ≤60 = 4, ≤90 = 3, ≤180 = 2, else 1;
  F ≥10 = 5, ≥5 = 4, ≥3 = 3, ≥2 = 2, else 1; M ≥100 000 = 5, ≥50 000 = 4, ≥20 000 = 3,
  ≥5 000 = 2, else 1. Segments are evaluated in priority order so a broad bucket cannot
  steal a narrower one: New (0 revenue orders) → Champions (R,F,M ≥ 4) → Loyal (R,F ≥ 3) →
  Potential (R ≥ 4) → AtRisk (R ≤ 2, F ≥ 3) → Lost (R ≤ 2, F ≤ 2) → Regular. A customer
  without revenue stores `111`/`New`. Thresholds are product rules, so they are constants,
  not `CrmOptions`.
- `ICustomerMetricsService`/`CustomerMetricsService`: reads the `CustomerOrders`
  projection (never Sales), then in one `SaveChanges` writes `OrdersCount`/`TotalSpent`
  (Paid+Shipped), `PipelineAmount` (Pending), `FirstOrderAt`/`LastOrderAt` (min/max
  `RevenueAt`), `RfmScore`/`RfmSegment`, and `LoyaltyAccount.Tier` from LTV. Cancelled
  orders are excluded entirely, so cancelling can downgrade the tier. Creates a missing
  `LoyaltyAccount` (Bronze/0) rather than failing. `RecalculateAllAsync` pages 200 ids at a
  time and clears the tracker between batches. `xmin` conflicts retry up to 3× (reload +
  recompute); a concurrent duplicate account insert is caught on `23505` and retried.
- `ICustomerOrderProjection`/`CustomerOrderProjection.EnsureAsync`: the shared entry point
  for both handlers. Creates a `Pending` row when `OrderId` is absent and returns the
  existing row untouched otherwise, which is what makes replayed/out-of-order events safe.
- `LoyaltyService` gained the order-driven ledger ops on top of Step 4's `AdjustAsync`:
  `RedeemForOrderAsync` (clamped to the current balance, 0 writes nothing so a later replay
  can retry), `RestoreRedeemForOrderAsync`, `EarnForOrderAsync`
  (`floor(total/100) × PointsPerHundred`), `ReverseEarnForOrderAsync` (clamped to the
  balance). All are idempotent on the filtered unique `(OrderId, Type)` index; a concurrent
  duplicate is detected on `23505` and the winner's amount returned. Counters
  (`TotalEarned`/`TotalRedeemed`) move with the balance in the same save.
- `OrderCommittedEventHandler`: ignores `CustomerId = null`; opens one CRM transaction,
  ensures the projection, reserves the points (skipped when the projection is already
  `Cancelled`, so a late commit cannot debit a cancelled checkout), persists the *applied*
  `PointsRedeemed` (the quote's number can be clamped further by the real balance), then
  recalculates metrics. `catch` logs and swallows everything except cancellation — a
  post-commit CRM failure never becomes a 500 for Sales.
- `OrderStatusChangedCommittedEventHandler`: same `EnsureAsync` (covers a status event
  arriving before the committed one); transitions are applied against the projection's
  stored status, not the event's `OldStatus`. `→ Paid/Shipped` stamps `RevenueAt` once and
  earns only when the previous status was `Pending` (Paid → Shipped is status-only);
  `→ Cancelled` stamps `CancelledAt`, restores the reserved points, then reverses the
  awarded ones (restore first so the undo never has to clamp), and recalculates.
  Replays are no-ops. `OrderCancelledCommittedEvent` is deliberately **not** handled by CRM
  (Finance owns it; handling both would double-reverse).
- `CrmMetricsBackgroundService` (`ERP.API/BackgroundServices`, same shape as
  `ReorderBackgroundService`): registered unconditionally, exits unless
  `Crm:SegmentRefreshEnabled=true`, first run after 30 s, then every
  `Crm:SegmentRefreshHours` (default 24, floored at 1 min). Covers recency ageing with no
  orders at all. `TestFixture` keeps the flag off.
- Endpoints (all Admin): `POST /api/crm/customers/recalculate-metrics` →
  `{ customersUpdated }`, `POST /api/crm/customers/{id}/recalculate-metrics` → 204/404,
  `POST /api/crm/customers/reconcile`.
- `ICustomerReconciliationService`/`CustomerReconciliationService`: pages
  `sales."Orders"` where `CustomerId != null` (read-only on Sales), creates/updates the
  projection (amount, status, `OrderedAt`, first `RevenueAt`/`CancelledAt`), then
  recalculates metrics for every touched customer. Missing CRM customers and
  ledger-vs-`PointsRedeemed` differences are reported in `messages` (max 25, count in
  `discrepancies`) — the ledger is **never** rewritten; a discrepancy is fixed by a manual
  `points/adjust`.
- Design notes: the paid amount is the projection's `TotalAmount` (payable after points,
  not `Subtotal`); a points redemption lowers `PipelineAmount`/LTV by the discounted
  amount, which is what the customer actually pays.
- Tests: `CrmOrderLoyaltyTests` (8 — reserve on create, earn once, Paid → Shipped does not
  double, cancel-pending restores, cancel-paid restores+reverses, replayed commit is
  idempotent, tier upgrade, status event without commit), `CrmMetricsTests` (12 — pipeline
  vs LTV, dates, cancelled ignored, RFM thresholds/segments theory, tier theory,
  recalculate-all/single, 403 for Manager), `CrmReconciliationTests` (3 — missing projection
  repaired, ledger untouched + discrepancy reported, Manager 403). Suite **218/218**.
- One-time ops step done (2026-11-24): `POST /api/crm/customers/recalculate-metrics` was
  run once on the dev DB, so legacy customers now have real RFM segments and tiers.

### Modified files (step 5)

- `ERP.Modules.CRM/Services/{RfmCalculator,CustomerMetricsService,ICustomerMetricsService}.cs`, new
- `ERP.Modules.CRM/Services/{CustomerOrderProjection,ICustomerOrderProjection}.cs`, new
- `ERP.Modules.CRM/Services/{CustomerReconciliationService,ICustomerReconciliationService}.cs`, new
- `ERP.Modules.CRM/EventHandlers/{OrderCommittedEventHandler,OrderStatusChangedCommittedEventHandler}.cs`, new
- `ERP.Modules.CRM/Services/{ILoyaltyService,LoyaltyService}.cs` (order-driven ledger ops)
- `ERP.Modules.CRM/DTOs/ReconcileResultDto.cs`, new
- `ERP.API/BackgroundServices/CrmMetricsBackgroundService.cs`, new
- `ERP.API/Extensions/CrmExtension.cs` (projection/metrics/reconcile + hosted service)
- `ERP.API/Controllers/CustomersController.cs` (recalculate-metrics ×2, reconcile)
- `ERP.IntegrationTests/TestFixture.cs` (`SeedCustomerOrderAsync`, `SeedSalesOrderAsync`)
- `ERP.IntegrationTests/{CrmOrderLoyaltyTests,CrmMetricsTests,CrmReconciliationTests}.cs`, new
- `README.md`, `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

**Step 6 — frontend models, service, routing and navigation** (2026-11-25, uncommitted)

- `features/crm/models/crm.models.ts`: `Customer`, `CustomerDetails`, `CustomerQuery`,
  `CustomerInteraction`, `LoyaltyAccount`, `LoyaltyLedger`/`LoyaltyTransaction`,
  `DiscountRule`, `CustomerQuote`, `LoyaltyTierInfo`, adjustment/reconcile results and
  request payloads — camelCase, `// Mirrors <Dto>` comments. Numeric enums
  (`CustomerStatus`, `LoyaltyTier`, `InteractionType`, `DiscountType`,
  `LoyaltyTransactionType`); `RfmSegment` is the string union of the stable backend keys
  (`New`/`Champions`/…), with `RFM_SEGMENTS` in backend order for filter dropdowns.
- `features/crm/utils/crm-labels.ts`: Ukrainian labels, icons and badge variants for every
  CRM enum (status/tier/RFM/interaction/discount/ledger type) plus option arrays, so no
  page hard-codes the vocabulary.
- `features/crm/services/crm.ts` (`CrmService`, `inject(ApiService)`): customers
  (list/card/create/update/status), interactions, loyalty ledger + tier catalog, points
  adjust, quote, discount rules (list/create/update/deactivate), recalculate-metrics
  (all/single) and reconcile. `getLoyaltyTiers()` lets the UI read tier thresholds and
  discounts from the backend instead of duplicating them.
- `features/crm/crm.routes.ts` (`CRM_ROUTES`): `''` → `CustomerList`, `discounts` →
  `DiscountList`, `:id` → `CustomerDetails`, with Ukrainian titles; `discounts` is
  declared before `:id`. `app.routes.ts` lazy-loads it as `crm`.
- Three page shells at their final paths (`OnPush`, page/heading ids, «Розділ у
  розробці»); Steps 7–8 replace the bodies.
- Sidebar: `nav-crm` (`👥 Клієнти`) after «Продажі»; `nav-crm-discounts` (`🎫 Знижки`)
  only for `role === 'Admin'`. The API is the real guard (same precedent as
  Purchasing/Finance).
- `CustomerPicker` (`features/crm/components/customer-picker`): binds a
  `FormControl<number | null>`, debounced (250 ms) search over `GET /crm/customers`,
  loads the card on select, shows status/tier/base tier discount/points/LTV, emits
  `customerSelected`, supports clear, and offers Admin/Manager quick-create with the
  phone mask; a `409` renders «Клієнт з таким телефоном або email уже існує.». The id
  prefix is an input so Sales can mount it as `order-customer-*` in Step 9.
- Specs: `crm-labels.spec.ts` (6), `services/crm.spec.ts` (12 — URLs/verbs/bodies/
  filters), `crm.routes.spec.ts` (2), `customer-picker.spec.ts` (8 — tier catalog,
  debounced search, select/emit, preselected id, clear, role-gated quick-create, 409,
  create+select).
- Verification: `npx ng build` clean with the `crm` lazy chunk; `npx ng test
  --watch=false` → 48 files / **351 tests** (was 44/323).

### Modified files (step 6)

- `erp-frontend/src/app/features/crm/models/crm.models.ts`, new
- `erp-frontend/src/app/features/crm/utils/{crm-labels.ts,crm-labels.spec.ts}`, new
- `erp-frontend/src/app/features/crm/services/{crm.ts,crm.spec.ts}`, new
- `erp-frontend/src/app/features/crm/{crm.routes.ts,crm.routes.spec.ts}`, new
- `erp-frontend/src/app/features/crm/pages/{customer-list,customer-details,discount-list}/*`, new shells
- `erp-frontend/src/app/features/crm/components/customer-picker/*`, new (+ spec)
- `erp-frontend/src/app/app.routes.ts` (lazy `crm`)
- `erp-frontend/src/app/layout/sidebar/{sidebar.ts,sidebar.html}` (`isAdmin`, two nav links)
- `README.md`, `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

**Step 7 — frontend customer list and card** (2026-11-25, uncommitted)

- `components/customer-form-modal` (new, shared by both pages): create/edit dialog for
  name, phone (mask), email, address, notes. Validation mirrors `SaveCustomerValidator`
  (name ≤200, phone `validateUkrainianPhone` ≤32, email ≤200, address ≤500, notes ≤1000);
  text controls are trimmed **before** validation so pasted padding does not fail. It
  re-seeds from the `customer` input on every `isOpen` false→true, so a cancelled edit
  cannot leak into the next open. `null` = create, a loaded card = edit (the list row
  lacks address/notes, so the list fetches the card first). A `409` renders the backend
  ProblemDetails `detail` (duplicate phone/email) and keeps the dialog open.
- `CustomerList` (replaces the shell): server-side search (`query`) plus status/tier/RFM
  filters, sortable «Ім'я»/«LTV»/«Останнє замовлення» headers (click flips the direction),
  20/page paging with an «N–M з total» label, and the metrics table (code, name, phone via
  `formatPhone`, tier/RFM badges, orders, LTV via `formatMoney`, last order, status).
  Rows link to `/crm/:id`; edit fetches `getCustomer(id)` then opens the shared modal.
  «Додати клієнта» and the row edit button are hidden for non-Admin/Manager (the API stays
  the real guard).
- `CustomerDetails` (replaces the shell): KPI header (LTV, orders, points balance, tier +
  tier discount from `getLoyaltyTiers`, RFM segment + score, first/last order, pipeline),
  contact/notes cards, and an Admin/Manager «Дії» block (status buttons with a confirmation
  modal — Blocked uses the danger variant — and Admin-only «Скоригувати бали» /
  «Перерахувати метрики»). The interactions timeline is newest-first with an add modal
  (type/subject/notes/optional `datetime-local`, future dates rejected client-side); the
  order-history table reads `GET /api/orders?customerId=` via the new
  `SalesService.getCustomerOrders`; the loyalty ledger signs each row from the transaction
  type. Editing updates the card in place.
- `crm-labels.ts` gained `loyaltyTransactionSignedPoints` (Earn/RestoreRedeem/Backfill
  credit, Redeem/ReverseEarn debit, Adjust keeps its own sign) and
  `loyaltyTransactionBadgeClass`, so the ledger never re-derives the direction in a page.
- `shared/utils/format.ts`: `formatDateTime` (`dd.MM.yyyy, HH:mm` in the browser's local
  zone; `—` for empty, junk passes through) for the CRM timestamps, with 2 specs.
- Sales-side support kept deliberately additive so `OrderDetails`/`order-list` stay
  untouched until Step 9: new `CustomerOrderRow` (the `OrderDetailsDto` totals/loyalty
  subset) and `SalesService.getCustomerOrders(customerId)`.
- Specs: `customer-form-modal.spec.ts` (7 — create prefill, edit prefill with a masked
  phone, invalid blocked, POST/PUT bodies, 409 stays open, reopen resets),
  `customer-list.spec.ts` (9 — render, empty/error, all filters + search, server sort
  toggle, paging, role gating, edit prefetch, reload after save),
  `customer-details.spec.ts` (12 — header, timeline/orders, signed ledger, empty states,
  404, role gating, status confirm, points adjust + reloads, zero-point rejection,
  interaction prepend, recalculate), `crm-labels.spec.ts` (+2), `sales.spec.ts` (+1),
  `format.spec.ts` (+2).
- Verification: `npx ng build` clean (`crm` lazy chunk); `npx ng test --watch=false` →
  51 files / **383 tests** (was 48/351); no backend change, so the integration suite is
  unchanged at 218.

### Modified files (step 7)

- `erp-frontend/src/app/features/crm/components/customer-form-modal/*`, new (+ spec)
- `erp-frontend/src/app/features/crm/pages/customer-list/*` (ts/html rewritten, + spec)
- `erp-frontend/src/app/features/crm/pages/customer-details/*` (ts/html rewritten, + spec)
- `erp-frontend/src/app/features/crm/utils/{crm-labels.ts,crm-labels.spec.ts}` (ledger helpers)
- `erp-frontend/src/app/features/sales/models/sales.models.ts` (`CustomerOrderRow`)
- `erp-frontend/src/app/features/sales/services/{sales.ts,sales.spec.ts}` (`getCustomerOrders`)
- `erp-frontend/src/app/shared/utils/{format.ts,format.spec.ts}` (`formatDateTime`)
- `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

**Step 8 — frontend discount rules** (2026-11-26, uncommitted)

- `DiscountList` (replaces the shell at `/crm/discounts`): the endpoint returns every rule
  ordered by priority desc then id desc, so the page is an unpaged table (name, type, value,
  tier, segment, min amount, period, priority, state, actions). Create/edit use the shared
  `UiModal` + `UiInput` pattern; deactivate asks for confirmation and calls `DELETE` (a soft
  `IsActive=false`); reactivation is a direct `PUT` with the row's own values and
  `isActive: true` (DELETE is idempotent, so it cannot be reused to turn a rule back on).
- One combined «Стан» column instead of a raw «Активне» checkbox value:
  `discountRuleState(rule)` folds `isActive` with the validity window into
  `active`/`scheduled`/`expired`/`inactive`, because the backend only filters the window at
  quote time. Labels/badges live in `crm-labels.ts` (`discountRuleStateLabel`,
  `discountRuleStateBadgeClass`).
- Form validation mirrors `SaveDiscountRuleValidator`: name required ≤200, value > 0,
  value ≤100 when `Percent`, min amount ≥0, priority ≥0, `validTo ≥ validFrom`. The two
  cross-field rules are **group** validators (`percentOver100`, `validToBeforeFrom`) whose
  messages render immediately — Save is disabled on `form.invalid`, so a touched-only
  message would be unreachable. Name is trimmed before validation.
- `ValidFrom`/`ValidTo` are `DateTime?` (timestamptz), not `DateOnly`. `type="date"` values
  are sent as the local start of the chosen day for `ValidFrom` and as `23:59:59.999` local
  for `ValidTo`, so the end day is inclusive; stored timestamps are read back through their
  local date parts so the input round-trips.
- Manager read-only: the route has no guard (same precedent as Step 6), the page renders the
  table with an amber «Керувати правилами знижок може лише адміністратор.» banner and hides
  create/edit/deactivate/reactivate. The API remains the real guard.
- `CustomerDetails` gained a «Знижки» card (Admin/Manager only): the tier base percentage
  from `getLoyaltyTiers` plus the candidate rules filtered client-side by `isActive`, window,
  tier and segment (mirrors `DiscountService.ResolveAsync`). The subtotal threshold is shown
  as a column instead of filtered, and the card notes that the final discount is chosen at
  checkout. Warehouse workers skip the rules request entirely (no 403 noise).
- `shared/utils/format.ts`: `formatDate` (`dd.MM.yyyy` from a timestamp, local day; `—` for
  empty) for the rule period — `formatDateOnly` only accepts `yyyy-MM-dd`.
- Specs: `discount-list.spec.ts` (13 — render, empty/error, Manager read-only, create body
  with trimmed name + start/end-of-day ISO, edit prefill, percent >100 blocked, fixed >100
  allowed, reversed window blocked, deactivate, reactivate), `crm-labels.spec.ts` (+4),
  `customer-details.spec.ts` (+1 discounts card, worker request check), `format.spec.ts` (+2).
- Verification: `npx ng build` clean (`crm` lazy chunk); `npx ng test --watch=false` →
  52 files / **402 tests** (was 51/383); no backend change, so the integration suite stays
  at 218.

### Modified files (step 8)

- `erp-frontend/src/app/features/crm/pages/discount-list/*` (ts/html rewritten, + spec)
- `erp-frontend/src/app/features/crm/pages/customer-details/*` (discounts card, + spec)
- `erp-frontend/src/app/features/crm/utils/{crm-labels.ts,crm-labels.spec.ts}` (rule helpers)
- `erp-frontend/src/app/shared/utils/{format.ts,format.spec.ts}` (`formatDate`)
- `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

**Step 9 — frontend Sales ↔ CRM integration** (2026-11-27, uncommitted)

- `sales.models.ts`: `OrderDetails` now carries the CRM snapshot (`customerId?`,
  `customerName`, `customerPhone`) plus `subtotal`/`discountPercent`/`discountAmount`/
  `pointsRedeemed`/`pointsDiscountAmount`/`totalAmount`; `customerInfo` is gone.
  `CreateOrderRequest` is `{ customerId, redeemPoints, items, warehouseId }`.
  `CustomerOrderRow` (the Step 7 stop-gap) is removed; the customer card reads the real
  `OrderDetails[]`.
- `SalesService.getOrders(customerId?)` replaces `getCustomerOrders` — `OrderList` calls it
  bare, `CustomerDetails` passes the customer id.
- `OrderCreate` was rewritten around CRM pricing:
  - `customerId` is a required control bound to `CustomerPicker` (mounted as
    `order-customer-*`), so lookup, tier/base discount/points/LTV and Admin/Manager
    quick-create all come from the picker; the page only keeps the selected card to gate
    submit.
  - `redeemPoints` (min 0) is truncated to whole points before sending; a quote hint shows
    `maxRedeemablePoints` and the input is clamped to it after each response.
  - One `valueChanges` pipeline recomputes the catalog subtotal and pushes a debounced
    (300 ms) `switchMap` quote — `POST /crm/customers/{id}/quote` with
    `{ subtotal, redeemPoints }`. Switching customer resets the points to 0 and drops the
    stale quote; `clearSelection` uses `emitEvent:false`, so `onCustomerSelected(null)`
    resets the same state.
  - The «Розрахунок» card renders tier, subtotal, discount (+rule name/percent), redeemed
    points and the amount payable; the footer mirrors `totalAmount` (falls back to the
    catalog subtotal while no quote exists).
  - Save is blocked unless the selected customer is `Active` (amber banner otherwise) and
    posts only ids/quantities/points — the backend re-quotes authoritatively. `409` keeps
    the stock message; other failures use `readErrorMessage`.
- `OrderList` dropped `parseCustomer`: the «Клієнт» column shows the snapshot name +
  `formatPhone(customerPhone)`; the expanded row adds `Проміжна сума`, discount, redeemed
  points and `До сплати`. Legacy rows (`customerId === null`) render `—` and a
  «замовлення без привʼязки до CRM» note instead of breaking.
- Specs: `order-create.spec.ts` (21 — quote body/subtotal, points clamp, blocked-quote
  message, customer-change reset, picker-clear reset, breakdown render, inactive warning,
  save body, unpicked-row drop, no-customer/inactive blocks, backend save error),
  `order-list.spec.ts` (+4 — snapshot name/phone, legacy placeholders, expanded
  breakdown, legacy note), `sales.spec.ts` (customerId filter, no query when bare),
  `customer-details.spec.ts` migrated to `OrderDetails`.
- Note: the project's Vitest setup does **not** load `zone.js/testing`, so the quote tests
  wait on real timers (400 ms) instead of `fakeAsync`/`tick`.
- Verification: `npx ng build` clean; `npx ng test --watch=false` → 52 files / **416
  tests** (was 52/402); no backend change, integration suite stays at 218.

### Modified files (step 9)

- `erp-frontend/src/app/features/sales/models/sales.models.ts` (`OrderDetails`, `CreateOrderRequest`, `CustomerOrderRow` removed)
- `erp-frontend/src/app/features/sales/services/{sales.ts,sales.spec.ts}` (`getOrders(customerId?)`)
- `erp-frontend/src/app/features/sales/pages/order-create/*` (ts/html rewritten, spec rewritten)
- `erp-frontend/src/app/features/sales/pages/order-list/*` (ts/html snapshot + breakdown, spec updated)
- `erp-frontend/src/app/features/crm/pages/customer-details/*` (`OrderDetails`/`getOrders`, spec migrated)
- `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

**Step 10 — roles, docs and final verification** (2026-11-27, uncommitted)

- The access matrix already matched the plan, so no controller changes were needed:
  `CustomersController`/`LoyaltyController` are class-level `[Authorize]` (reads open to
  the Sales picker), customer writes/interactions are `Admin,Manager`,
  `DiscountRulesController` is `Admin,Manager` with `Admin`-only writes, and
  points/recalculate/reconcile are `Admin`.
- New `ERP.IntegrationTests/CrmAuthTests.cs` (4 tests) pins the matrix:
  - anonymous 401 on 13 CRM routes (reads, writes, quote, rules, maintenance);
  - `WarehouseWorker` reads customers/card/interactions/loyalty/quote/tiers but gets 403
    on every customer write, interaction, points/metrics/reconcile and discount rule;
  - `Manager` creates a customer and reads rules, but 403 on rule writes and every
    Admin-only maintenance action;
  - `Admin` creates/deactivates a rule, adjusts points, recalculates one/all and
    reconciles (the rule is Platinum-scoped and deactivated immediately so it cannot
    leak into the Bronze order tests on the shared container).
- `README.md` refreshed for Stage 21: status line, 222/416 test counts, `ConfigureCrm`,
  `DuplicateResourceException` → 409, CRM controller entry, the `crm` schema row and
  `sales."Orders"` snapshot columns, the Stage 21 table row, migration order
  (CRM → Sales), CRM event flow (`OrderCommittedEvent`,
  `OrderStatusChangedCommittedEvent`, quote clamping, background segment refresh), a
  CRM smoke flow and "Stages 1–21 implemented".
- `ERP.API/ERP.API.http`: new CRM section — create/search/card, interaction, live quote,
  ledger, tier catalog, points adjust, discount rules, order with
  `customerId`/`redeemPoints`, `GET /orders?customerId=`, recalculate/reconcile.
- Dark theme/mobile audit (static): every CRM/Sales table sits in `erp-table-wrap`
  (horizontal scroll), modals are `w-full` inside a `p-4` backdrop with `max-w-lg`
  defaults, grids use `sm:`/`lg:` breakpoints, and every badge/label comes from
  `erp-badge--*`/tokens (no raw palettes outside the documented shims).
- Verification: `dotnet test ERP.IntegrationTests` → **222/222**;
  `npx ng test --watch=false` → 52 files / **416 tests**; `npx ng build` clean with the
  `crm-routes` lazy chunk (71.46 kB raw).
- Manual UI E2E: passed (2026-11-28) against the live frontend — create customer →
  order from the picker → pay/ship (LTV/RFM/tier/points update) → cancel a paid order
  (LTV/points/tier roll back, history kept) → discount rule + tier discount + point
  redemption match the quote → interaction/status change blocks new orders → legacy
  orders still read after the migration. The same paths are covered by the HTTP
  integration tests.
- Readiness criteria (plan) ticked: the dev DB was checked directly —
  `public."__EFMigrationsHistory"` contains `20261120142153_InitialCrm` before
  `20261122083632_ReplaceCustomerInfoWithCrm`, `sales."Orders"` has no `CustomerInfo`
  column, and all 4 existing orders carry `CustomerId` with NOT NULL
  `CustomerName`/`CustomerPhone` snapshots.

### Modified files (step 10)

- `ERP.IntegrationTests/CrmAuthTests.cs`, new
- `ERP.API/ERP.API.http` (CRM examples)
- `README.md` (Stage 21 status, schema/events/config, test counts)
- `Docs/STATE.md`, `Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`

### Next step (Stage 21)

Stage 21 is complete: all ten steps, the 401/403 matrix, documentation and the manual UI
E2E are done. The stage can be closed; next is planning Stage 22. No known backend or
frontend gaps.

## Stage 20 — purchasing / suppliers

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

**Step 2 — suppliers, terms and price lists** (2026-11-17, committed as `0369b0b`)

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

**Step 3 — purchase orders** (2026-11-17, committed as `d8135c6`)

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
  status transitions with timestamps. `receive` was status-only in Step 3.
- Validators `CreatePurchaseOrderValidator` (+ item validator); `PurchaseOrdersController`
  at `api/purchasing/orders` (7 routes, Admin/Manager only).
- `PurchasingExtension` registers `IPurchaseOrderService`.
- Migration `20261117133422_AddPurchaseOrderDetails` generated and applied to the dev DB.
- `ERP.IntegrationTests/PurchaseOrderTests.cs`: 15 tests.
- Verification: `dotnet build` clean; full suite `Passed! 112/112`;
  `detect-changes --scope all` → medium risk, 3 affected flows — all new
  (`CreateOrder → PurchaseOrder(Item)`, `UpdateOrder → PurchaseOrderItem`), no
  pre-existing flow touched.

**Step 4 — receiving + Inventory integration** (2026-11-17, committed as `3496cfd`)

- `ERP.Core/Events/PurchaseOrderReceivedEvent.cs` (immutable, items carry
  `ItemId`/`Quantity`/`UnitCost`/`Currency`).
- `PurchaseOrderService`: injects `IMediator` + `ILogger`; `ReceiveOrderAsync(id,
  receivedBy)` commits `Received`/`ReceivedAt` **first**, then publishes the event in
  `try/catch` (a failing Inventory handler is logged, not returned; repeat receive is a
  no-op without republishing). New `RepostAsync(id, actor)` for `Received` orders only
  (else 400).
- `PurchaseOrdersController`: `receive` passes the JWT actor; new
  `POST /{id}/repost` with method-level `[Authorize(Roles = "Admin")]`.
- Inventory `EventHandlers/PurchaseOrderReceivedEventHandler.cs`: document-level
  idempotency on `Reference = "PO-{id}"`, `Stock` upsert by `(WarehouseId, ItemId)`,
  `Inbound` movements (`SourceWarehouseId`, `TargetWarehouseId = null`), one
  `SaveChanges`. Discovered automatically (Inventory assembly already registered).
- `StockMovementDto` + `InventoryService.GetMovementsAsync` expose `Reference`, so the
  journal shows `PO-…`.
- `TestFixture.LoginAsAdminAsync()` added for the Admin-only repost test.
- No migration: `Reference` + unique index `(Reference, ItemId)` came from Step 1.
- `ERP.IntegrationTests/PurchaseReceiptTests.cs`: 9 tests.
- Verification: `dotnet build` clean; full suite `Passed! 121/121`;
  `detect-changes --scope all` → high risk, 12 affected flows — all new/changed
  (`ReceiveOrder`/`RepostOrder`, `GetMovements`); `AdjustStock`/`TransferStock`
  untouched.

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

### Modified files (step 4)

- `ERP.Core/Events/PurchaseOrderReceivedEvent.cs`, new
- `ERP.Modules.Inventory/EventHandlers/PurchaseOrderReceivedEventHandler.cs`, new
- `ERP.Modules.Inventory/DTOs/StockMovementDto.cs` (+ `Reference`)
- `ERP.Modules.Inventory/Services/InventoryService.cs` (map `Reference`)
- `ERP.Modules.Purchasing/Services/{IPurchaseOrderService,PurchaseOrderService}.cs`
  (mediator/logger, receive actor, repost)
- `ERP.API/Controllers/PurchaseOrdersController.cs` (actor + `/repost`)
- `ERP.IntegrationTests/TestFixture.cs` (`LoginAsAdminAsync`)
- `ERP.IntegrationTests/PurchaseReceiptTests.cs`, new
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 5 — reorder points and automatic drafts** (2026-11-17, committed as `8d04aa7`)

- No migration: `ReorderRules` (all columns + unique `(WarehouseId, ItemId)`) came from
  Step 1's `InitialPurchasing`.
- DTOs: `ReorderRuleDto`, `ReorderRuleQuery` (active/warehouseId/supplierId, no paging),
  `SaveReorderRuleDto` (includes `IsActive` so PUT can reactivate), `ReorderSuggestionDto`,
  `ReorderGenerationResultDto`, `ReorderGeneratedOrderDto`, `ReorderSkippedItemDto`.
- `IReorderService`/`ReorderService`: rule CRUD with soft deactivate; suggestions evaluate
  every active rule in four batch queries (stock, catalog, supplier, active price) plus one
  open-order query. Check order: sufficient stock → no price → open order → suggested.
  Reasons are strings (`Достатньо на складі`, `Немає прайсу`, `Вже є відкрите замовлення`).
  `suggested = max(Target − current, MinOrderQuantity)`, only when `current <= MinQuantity`.
- `GenerateDraftsAsync(actor)`: groups candidates by `(SupplierId, WarehouseId)`, builds
  `CreatePurchaseOrderDto` with explicit `UnitCost`, one Purchasing transaction; reports
  only triggered-but-skipped rules (healthy rules are not noise).
- `PurchaseOrderService.CreateOrderAsync(dto, actor, PurchaseOrderSource source)`: source
  is now a parameter (controller passes `Manual`); the method joins an ambient transaction
  instead of starting a nested one, so a reorder run is all-or-nothing.
- Controllers: `ReorderRulesController` (`api/purchasing/reorder-rules`, GET/POST/PUT/DELETE)
  and `ReorderController` (`api/purchasing/reorder`: `suggestions`, `generate`).
- `SaveReorderRuleValidator`: ids > 0, `MinQuantity >= 0`, `TargetQuantity > MinQuantity`.
- `ERP.API/BackgroundServices/ReorderBackgroundService.cs`: registered unconditionally in
  `PurchasingExtension`, exits immediately unless `Purchasing:AutoReorderEnabled=true`;
  first run after 30 s, then `Purchasing:ReorderIntervalHours` (default 24, min 1 min);
  scope + `IReorderService`, actor `auto-reorder`, `try/catch` + log.
- `ERP.IntegrationTests/ReorderTests.cs`: 16 tests.
- Verification: `dotnet build` clean; full suite `Passed! 137/137`;
  `detect-changes --scope all` → high risk, 9 affected flows — `Generate` (new) and
  `CreateOrder` (source/transaction); all `CreateOrder` tests still pass.

### Modified files (step 5)

- `ERP.Modules.Purchasing/DTOs/{ReorderRuleDto,ReorderRuleQuery,SaveReorderRuleDto,ReorderSuggestionDto,ReorderGenerationResultDto,ReorderGeneratedOrderDto,ReorderSkippedItemDto}.cs`, new
- `ERP.Modules.Purchasing/Services/{IReorderService,ReorderService}.cs`, new
- `ERP.Modules.Purchasing/Validators/SaveReorderRuleValidator.cs`, new
- `ERP.Modules.Purchasing/Services/{IPurchaseOrderService,PurchaseOrderService}.cs`
  (source parameter, ambient transaction)
- `ERP.API/Controllers/{ReorderRulesController,ReorderController}.cs`, new
- `ERP.API/Controllers/PurchaseOrdersController.cs` (passes `PurchaseOrderSource.Manual`)
- `ERP.API/BackgroundServices/ReorderBackgroundService.cs`, new
- `ERP.API/Extensions/PurchasingExtension.cs` (register service + hosted service)
- `ERP.IntegrationTests/ReorderTests.cs`, new
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 6 — frontend models, service, routing and navigation** (2026-11-18, uncommitted)

- `features/purchasing/models/purchasing.models.ts`: `PurchaseOrderStatus` (0 Draft … 3
  Cancelled) and `PurchaseOrderSource` (0 Manual, 1 AutoReorder) as numeric enums, a
  generic `PagedResult<T>`, supplier/price-list models, order models, reorder models —
  each with a `// Mirrors <Dto>` comment, camelCase, `DateOnly` as `yyyy-MM-dd` strings.
- `features/purchasing/services/purchasing.ts` (`PurchasingService`, `inject(ApiService)`):
  suppliers (list/detail/create/update/deactivate), price list (read/upsert/delete),
  orders (list/detail/create/update/`order`/`cancel`/`receive`/`repost`), reorder rules
  (list/create/update/deactivate), `getReorderSuggestions`, `generateReorderDrafts`.
  Status transitions POST a `null` body.
- `features/purchasing/purchasing.routes.ts` (`PURCHASING_ROUTES`): `''` → `orders`
  redirect, `orders/create`, `orders`, `suppliers`, `suppliers/:id`, `reorder` with
  Ukrainian titles; `app.routes.ts` lazy-loads it as `purchasing`.
- Sidebar: `nav-purchasing` (`🚚 Закупівлі`) right after «Продажі», wrapped in
  `@if (isAdminOrManager())` — same precedent as Finance, the API is the real guard.
- Five page shells (`PurchaseOrderList`, `PurchaseOrderCreate`, `SupplierList`,
  `SupplierDetails`, `ReorderRules`) at their final paths — `OnPush`, page/heading ids,
  «Розділ у розробці»; Steps 7–9 replace the bodies. They exist now so the lazy route
  compiles.
- `shared/utils/format.ts`: `formatQuantity` (`Intl.NumberFormat('uk-UA')`, max 3
  decimals, no padding); `formatCurrency` already existed from Stage 19.
- Specs: `services/purchasing.spec.ts` (18 cases — URLs, verbs, bodies, query params,
  `false`/`0` kept, empty filters dropped), `purchasing.routes.spec.ts` (3 cases).
- Also fixed a stale Stage 19 spec: `sales/pages/order-list/order-list.spec.ts` lacked
  `paymentStatus`, which broke the whole `ng test` build (unrelated to this step).
- Verification: `npm ci` (node_modules was missing `@angular/cdk`), `npx ng build` clean
  with the `purchasing-routes` lazy chunk, `npx ng test --watch=false` → 39 files /
  230 tests passed.

### Modified files (step 6)

- `erp-frontend/src/app/features/purchasing/models/purchasing.models.ts`, new
- `erp-frontend/src/app/features/purchasing/services/purchasing.ts` (+ `.spec.ts`), new
- `erp-frontend/src/app/features/purchasing/purchasing.routes.ts` (+ `.spec.ts`), new
- `erp-frontend/src/app/features/purchasing/pages/{purchase-order-list,purchase-order-create,supplier-list,supplier-details,reorder-rules}/`, new shells
- `erp-frontend/src/app/app.routes.ts` (lazy `purchasing`)
- `erp-frontend/src/app/layout/sidebar/sidebar.html` (`nav-purchasing`)
- `erp-frontend/src/app/shared/utils/format.ts` + `format.spec.ts` (`formatQuantity`)
- `erp-frontend/src/app/features/sales/pages/order-list/order-list.spec.ts` (`paymentStatus`)
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 7 — frontend suppliers and price lists** (2026-11-18, uncommitted)

- `SupplierList` (replaces the shell): search (`query`), 3-state status filter
  (`all`/`active`/`inactive` → `active: null|true|false`), paging (20/page, «N–M з total»),
  create/edit modal, deactivate confirmation. The table is hand-rolled: `UiTable` projects
  the actions `ng-content` once, so per-row links/badges/icon buttons would repeat.
- Edit fetches `getSupplier(id)` first — address/notes/terms are not in the list row.
  Text fields are trimmed **before** validation, so a pasted `" new@example.com "` passes
  the email pattern instead of failing on the padding.
- Validators mirror `SaveSupplierValidator` exactly (Code ≤32, Name ≤200, contact ≤200,
  email regex, phone `^[0-9+\-()\s]{5,50}$`, address ≤300, terms ≥0, delivery ≤200,
  min order ≥0, currency ∈ UAH/USD/EUR/PLN, lead time ≥0, notes ≤1000). Phone uses the
  backend pattern, not the Ukrainian mobile mask (suppliers publish landlines).
- `SupplierDetails` (replaces the shell): read-only terms card, status badge, back link,
  price-list table showing active **and** retired rows (the API returns both) with a
  badge; add/edit modal with a catalog search + picker that excludes already-priced
  items; delete confirmation. Inactive supplier → amber banner, add/edit/delete disabled.
- Upsert sends only `{unitCost, minOrderQuantity, leadTimeDays}`; currency is inherited
  and shown as a hint. Rows are keyed by `itemId`.
- `readErrorMessage(err, fallback)` moved into `core/utils/http-error.ts` (was copied
  into four pages) and used by both new pages; the old copies are untouched.
- Specs: `supplier-list.spec.ts` (14), `supplier-details.spec.ts` (13),
  `http-error.spec.ts` (+4). Verification: `npx ng build` clean;
  `npx ng test --watch=false` → 41 files / 261 tests passed.

### Modified files (step 7)

- `erp-frontend/src/app/features/purchasing/pages/supplier-list/supplier-list.{ts,html,css}` (+ `.spec.ts`)
- `erp-frontend/src/app/features/purchasing/pages/supplier-details/supplier-details.{ts,html,css}` (+ `.spec.ts`)
- `erp-frontend/src/app/core/utils/http-error.ts` (+ `readErrorMessage`, `.spec.ts` extended)
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 8 — frontend purchase orders and receiving** (2026-11-18, uncommitted)

- `PurchaseOrderList` (replaces the shell): filters (status incl. `Draft = 0`, supplier,
  warehouse, period), 20/page paging, expandable rows that fetch `getOrder(id)` once and
  cache the lines, status badges (Draft slate, Ordered blue, Received green, Cancelled red),
  an «авто» badge for `AutoReorder` drafts, and the action matrix from the backend's
  `AllowedTransitions`: Draft → edit/order/cancel, Ordered → receive/cancel,
  Received → repost (Admin only), Cancelled → none.
- «Склад» maps `warehouseId` → name via `InventoryService.getWarehouses()` (the DTO has no
  `WarehouseName`); unknown ids render `#id`. Sorting is client-side over the loaded page
  (`sortRows`), since `PurchaseOrderQuery` has no sort parameters.
- Receiving goes through a confirmation modal (lines, warehouse, Inbound warning). It stays
  open on failure with the backend message and a working retry button. Repost is a direct
  action + toast — the handler is idempotent (`Reference = "PO-{id}"`).
- `PurchaseOrderCreate` (new + `orders/:id/edit`): supplier/warehouse/expected date/notes
  plus a `FormArray` of lines. One search box narrows every row's item options; each row
  excludes items already picked elsewhere. Picking an item autofills `unitCost` from the
  supplier's **active** price row (empty → the form blocks until a manual price is entered,
  so the backend never has to guess). Manual override and live line/subtotal recalculation.
- Supplier change resets the lines (prices belong to the supplier). `MinOrderQuantity` is
  an amber hint, not a validator (the backend doesn't enforce it). A non-Draft order is
  locked behind an amber banner with the form disabled; a deactivated supplier blocks saving
  with its own banner (the backend's `GetActiveSupplierAsync` would reject it).
- Added `formatDateOnly` to `shared/utils/format.ts` (anchors `DateOnly` to local midnight,
  no UTC day shift) with 3 specs.
- Specs: `purchase-order-list.spec.ts` (19), `purchase-order-create.spec.ts` (17),
  `purchasing.routes.spec.ts` (+1 route, +1 ordering assertion), `format.spec.ts` (+3).
  Verification: `npx ng build` clean; `npx ng test --watch=false` → 43 files / 301 tests.

### Modified files (step 8)

- `erp-frontend/src/app/features/purchasing/pages/purchase-order-list/purchase-order-list.{ts,html}` (+ `.spec.ts`)
- `erp-frontend/src/app/features/purchasing/pages/purchase-order-create/purchase-order-create.{ts,html}` (+ `.spec.ts`)
- `erp-frontend/src/app/features/purchasing/purchasing.routes.ts` (+ `.spec.ts`)
- `erp-frontend/src/app/shared/utils/format.ts` (+ `formatDateOnly`, `.spec.ts` extended)
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 9 — frontend reorder rules and auto-reorder** (2026-11-18, uncommitted)

- `ReorderRules` (replaces the shell at `/purchasing/reorder`) has three sections: «Правила»,
  «Пропозиції» and a «Результат генерації» panel that appears after a run.
- The rules endpoint returns a plain array (unpaged), so status/warehouse/supplier filters go
  to the backend and the text search (`itemCode`, `itemName`, `supplierName`, `warehouseName`)
  narrows the already-loaded array without another request.
- Deactivate goes through a confirmation modal (`DELETE`); reactivate is a direct `PUT` with
  the row's own values and `isActive: true` — there is nothing to edit.
- `Target > Min` is a **group** validator (`targetAboveMin`), not a control validator: a
  control error would fall through to `UiInput`'s generic «Некоректне значення» text. The
  message renders as soon as the rule breaks, because the same error disables Save (a
  touched-only message would be unreachable).
- The supplier select lists inactive suppliers disabled and flagged «(неактивний)», except
  the currently selected one (the backend rejects inactive suppliers with 400 and its message
  is shown inline). The item search never hides the current selection.
- Generate is behind a confirmation modal (it creates real drafts) and is disabled when no
  suggestion has `canGenerate`. On success the result panel lists created drafts (linking to
  the orders list) and skipped items with reasons, and the suggestions reload — pairs with a
  new open order immediately flip to «Вже є відкрите замовлення».
- The optional Analytics `low-stock` cross-reference was deliberately skipped: the
  suggestions panel already gives the per-rule view and generation uses per-rule thresholds.
- Specs: `reorder-rules.spec.ts` (19). Verification: `npx ng build` clean;
  `npx ng test --watch=false` → 44 files / 320 tests.

### Modified files (step 9)

- `erp-frontend/src/app/features/purchasing/pages/reorder-rules/reorder-rules.{ts,html}` (+ `.spec.ts`)
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

**Step 10 — roles, documentation and final verification** (2026-11-19)

- `ERP.IntegrationTests/PurchasingAuthTests.cs` (3 tests) closes the two real gaps: `POST
  /orders/{id}/repost` had no auth test (it is Admin-only, and the Manager test now pins the
  403), and there was no positive Manager test for purchasing at all. Anonymous 401 covers
  suppliers, orders, reorder-rules, suggestions, generate, receive and repost; the Worker 403
  test builds a real `Ordered` order first so the refusal is provably the role gate.
- `README.md` brought up to Stages 1–20: status paragraph, 140/320 test counts, architecture
  tree (`ERP.Modules.Finance`/`Purchasing`, new controllers, events, extensions), `purchasing`
  schema row, `StockMovement.Reference`, stage table rows 19–20, 26 purchasing endpoints in the
  API Reference, migrations verify line, DI list, and a purchasing event-flow note. The
  "Adding a new module" guide was rewritten from Finance to Stage 21 CRM because Finance is
  already implemented (AGENTS.md flagged this as stale).
- `ERP.API/ERP.API.http` gained a full purchasing walkthrough: supplier → price → draft →
  order → receive → repost → rule → suggestions → generate, with the 403/401 note.
- Dark theme: `styles.css` now overrides the colored status badges (`bg-*-100`/`text-*-800` for
  green/amber/blue/red/indigo/purple), amber warning banners, the green success banner and
  action links. This was an app-wide gap (sales, movements, profile, purchasing) — the Stage 20
  pages only made it visible.
- Verification: `dotnet test ERP.IntegrationTests` → 140/140; `npx ng test --watch=false` →
  44 files / 320 tests; `npx ng build` clean with the `purchasing-routes` lazy chunk.
- The manual browser E2E was **not** performed in this session; its scenario is covered by
  `PurchaseReceiptTests` and `ReorderTests`.

### Modified files (step 10)

- `ERP.IntegrationTests/PurchasingAuthTests.cs` (new)
- `erp-frontend/src/styles.css`
- `README.md`, `ERP.API/ERP.API.http`
- `Docs/Stages/Stage 20_Purchasing-Suppliers-Plan.md`, `Docs/STATE.md`

## Frontend styling refactor (2026-11-19)

App-wide move of the shared visual language out of templates and into
`erp-frontend/src/styles.css`. Every module now uses semantic `erp-*` classes; inline
Tailwind is limited to layout (`flex`, `gap-3`, `w-56`), per-instance overrides and the
deliberate dark-chrome sidebar. Documented in `erp-frontend/AGENTS.md`.

### `styles.css` layer model

1. **Design tokens** — CSS custom properties on `:root`, re-declared under `.dark`
   (surfaces, borders, text, links/actions, field errors, alert and badge palettes).
   Every colour is a `var(--erp-*)`; components never `@apply bg-white`, so the theme
   flip is automatic.
2. **`@layer components`** — the `erp-*` semantic layer: page/card/section shells,
   tables (`erp-table`/`erp-th`/`erp-td`/`erp-subtable`/`erp-subth`/`erp-subtd`),
   form controls (`erp-field`, `erp-label`, `erp-field-error`, `erp-checkbox`),
   buttons (`erp-btn--{primary,secondary,danger,success}`), badges
   (`erp-badge--{success,warning,info,danger,neutral,accent,purple}`), links, modals,
   menus, pagination, toasts, app shell and header.
3. **Dark shims** — a 7-rule unlayered `.dark` block for the few raw utilities that
   must keep per-instance meaning: `bg-red-50` (depleted-stock row), `bg-slate-100`
   (read-only field), `text-slate-800/900` (inline emphasis) and the signed movement
   amount colours `text-green-700`/`text-red-700`/`text-blue-600|700`.
   The previous ~190-line legacy `.dark` override block was deleted.

Utilities beat components, so `erp-card w-96`, `erp-td--right`, `bg-red-50`,
`text-2xl` and `w-36` still override the class defaults. `erp-tr` sets only the hover
background, which is what keeps `UiTable.rowClass` utilities working.

### Commits

| # | Hash | Scope |
|---|---|---|
| 1 | `89f4d4d` | tokens + full `erp-*` component layer in `styles.css` (no template changes) |
| 2 | `868e973` | shared components: `ui-button`, `ui-table`, `ui-modal`, `ui-input`, `ui-toasts`, `auth-card` |
| 3 | `558d72c` | catalog, dashboard, movements |
| 4 | `85c6627` | inventory (stock management, warehouses) + sales (orders) |
| 5 | `1046acf` | profile + auth (login, register) |
| 6 | `d07c322` | finance (invoices, rates, summary, transactions) + badge maps |
| 7 | `0eaa7fc` | purchasing (suppliers, purchase orders, reorder rules) |
| 8 | `c80c43c` | app shell + header, `themeOptionClass()` rewritten |
| 9 | — | legacy `.dark` prune, `erp-frontend/AGENTS.md` rewrite, this entry |

### Notes (styling refactor)

- Spec class assertions were updated alongside the templates: `ui-button.spec.ts`,
  `movement-list.spec.ts`, `order-list.spec.ts`, `user-profile.spec.ts`.
  Deliberately preserved assertions: `w-36`, `bg-red-50`, `max-w-[400px]`,
  `space-y-4`, `[&_button]:w-full`.
- The sidebar stays permanent dark chrome (`bg-slate-900`/`border-slate-700`/
  `text-slate-400`) and does not flip with the theme.
- The `StockMovement.reference` field and the «Постачальник» column landed in the same
  working tree and were bundled into commit 3.
- Verification after every commit: `npx ng build` clean, `npx ng test --watch=false`
  → 44 files / 320 tests. CSS bundle 42 927 → 42 138 bytes after the prune.
- No manual light/dark/mobile browser pass was done.

### Next step

Stage 20 and the styling refactor are complete. Next is **Stage 21 — CRM / customers /
loyalty** (`Docs/Stages/Stage 21_CRM-Customers-Loyalty-Plan.md`). Follow the same module
recipe the README developer guide now describes (own `crm` schema, `CrmDbContext`,
`CrmExtension`, `AssemblyMarker`, `OrderCommittedEvent` hook for loyalty accrual) and
build the UI directly on the `erp-*` classes documented in `erp-frontend/AGENTS.md`.

### Notes

- Docker Desktop must be running for `dotnet ef database update` and integration tests.
- All six DbContexts (Core, Inventory, Sales, Finance, Purchasing, CRM) are migrated manually; the
  test container migrates itself.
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
- Receipt idempotency lives in two places: the handler's document-level check on
  `Reference = "PO-{id}"` and the filtered unique index `(Reference, ItemId)` as the
  concurrency backstop. `receive` on an already-Received order is a no-op and does **not**
  republish; `repost` is the explicit repair path (Admin only).
- Dark theming now flows through the design tokens in `styles.css`: only the `:root` /
  `.dark` variable blocks change, and components carry no `.dark:` variants. A short
  unlayered `.dark` shim block remains for the handful of intentional raw utilities
  (`bg-red-50`, `bg-slate-100`, the signed movement amount colours). New surfaces,
  text, borders and badges should use `erp-*` classes instead of adding more shims.
- `purchasing` joins `finance` in the README schema table and the migrations list; the dev
  database needs all five `dotnet ef database update` calls (the test container self-migrates).

## Scratch: interview-prep guide (2026-12-08)

- Wrote `temp/interview-prep/01…05` (Ukrainian, 249–250 lines each) from the real codebase:
  architecture/modularity, transactions & concurrency, outbox/event-driven, CQRS/DB design,
  testing/security/pitch. `temp/` is now ignored via `/temp/` in `.gitignore`.
- Not committed; nothing in the product code changed. Next step if wanted: review the five
  files for factual drift after the next stage lands.
